using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace LarpManager;

// Kerosene watches lab.run and leaves it in place. A signed comment also makes two
// identical menu clicks distinguishable to its content-based deduplication.
internal sealed class TrainerCommandFile(string trainerFolder) : IDisposable
{
    readonly string root = LocalFiles.BasePath(trainerFolder);
    readonly object gate = new();
    FileStream? lease;
    string KeyPath => Path.Combine(root, "spawn-command.key");
    string Stage => Path.Combine(root, "spawn-command.pending");
    string Mailbox => Path.Combine(root, "mods", "Kerosene", "lab.run");
    static readonly byte[] KeyHeader = "GTAVI spawn key 1\n"u8.ToArray();
    const string Signature = "# GTAVI spawn 1 ";
    const int MaxBytes = 256;
    const uint Read = 0x80000000, Write = 0x40000000, Delete = 0x10000, OpenReparse = 0x00200000;

    internal bool Publish(string command)
    {
        if (!Regex.IsMatch(command, @"\Awfit 0x[0-9A-Fa-f]{8} 0\z", RegexOptions.CultureInvariant))
            throw new InvalidDataException("修改器请求格式无效。");
        lock (gate)
        {
            if (lease != null) return false;
            using var trainer = Pin(root);
            using var mods = Pin(Path.Combine(root, "mods"));
            using var data = Pin(Path.GetDirectoryName(Mailbox)!);
            var owner = OpenKey(create: true);
            if (owner == null) return false;
            try
            {
                var key = ReadKey(owner);
                if (!RemoveOwned(Mailbox, key) || !RemoveOwned(Stage, key)) return false;
                using var stage = Open(Stage, Read | Write | Delete, FileMode.CreateNew, out int error);
                if (stage.IsInvalid) { if (error is 32 or 80 or 183) return false; throw Failure(error); }
                try
                {
                    if (!PlainFile(stage, out var id)) return false;
                    string body = $"# {Guid.NewGuid():N}\n{command}\n";
                    var bytes = Encoding.ASCII.GetBytes(Signature + Sign(id, body, key) + "\n" + body);
                    RandomAccess.Write(stage, bytes, 0);
                    RandomAccess.FlushToDisk(stage);
                    if (!RenameNew(stage, Mailbox)) return false;
                    lease = owner; // Keep other running launchers from collecting this request.
                    return true;
                }
                finally { if (lease == null) MarkForDeletion(stage); }
            }
            finally { if (lease == null) owner.Dispose(); }
        }
    }

    internal void Clear()
    {
        lock (gate)
        {
            var owner = lease;
            lease = null;
            try
            {
                using var trainer = Pin(root);
                using var mods = Pin(Path.Combine(root, "mods"));
                using var data = Pin(Path.GetDirectoryName(Mailbox)!);
                owner ??= OpenKey(create: false);
                if (owner == null) return;
                var key = ReadKey(owner);
                RemoveOwned(Mailbox, key);
                RemoveOwned(Stage, key);
            }
            finally { owner?.Dispose(); }
        }
    }
    public void Dispose() => Clear();

    static SafeFileHandle Pin(string directory)
    {
        LocalFiles.NoLinks(directory);
        return ArchivedCache.PinDirectory(directory) ?? throw new IOException("无法打开修改器目录：" + directory);
    }
    FileStream? OpenKey(bool create)
    {
        var file = Open(KeyPath, Read | Write, FileMode.Open, out int error);
        bool fresh = false;
        if (file.IsInvalid && error == 2 && create)
        {
            file.Dispose();
            file = Open(KeyPath, Read | Write, FileMode.CreateNew, out error);
            fresh = !file.IsInvalid;
        }
        if (file.IsInvalid)
        {
            file.Dispose();
            if (error is 2 or 32 or 33 or 80 or 183) return null;
            throw Failure(error);
        }
        if (!PlainFile(file, out _)) { file.Dispose(); throw new IOException("无法验证修改器命令标识文件。"); }
        var stream = new FileStream(file, FileAccess.ReadWrite);
        if (!fresh) return stream;
        try
        {
            stream.Write(KeyHeader);
            stream.Write(RandomNumberGenerator.GetBytes(32));
            stream.Flush(true);
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }
    static byte[] ReadKey(FileStream stream)
    {
        if (stream.Length != KeyHeader.Length + 32) throw new IOException("修改器命令标识文件格式无效。");
        stream.Position = 0;
        var header = new byte[KeyHeader.Length];
        stream.ReadExactly(header);
        if (!header.AsSpan().SequenceEqual(KeyHeader)) throw new IOException("修改器命令标识文件格式无效。");
        var key = new byte[32];
        stream.ReadExactly(key);
        return key;
    }

    // Return false for an occupied or edited file. Exclude writers and renames
    // while validating; the delete disposition applies to the exact open file.
    static bool RemoveOwned(string path, byte[] key)
    {
        using var file = Open(path, Read | Delete, FileMode.Open, out int error);
        if (file.IsInvalid) return error == 2;
        if (!PlainFile(file, out var id) || id.SizeHigh != 0 || id.SizeLow > MaxBytes) return false;
        var bytes = new byte[id.SizeLow];
        if (RandomAccess.Read(file, bytes, 0) != bytes.Length || bytes.Any(b => b > 127)) return false;
        string text = Encoding.ASCII.GetString(bytes);
        int end = Signature.Length + 64;
        if (text.Length <= end || !text.StartsWith(Signature, StringComparison.Ordinal) || text[end] != '\n') return false;
        if (!text.AsSpan(Signature.Length, 64).SequenceEqual(Sign(id, text[(end+1)..], key))) return false;
        return MarkForDeletion(file);
    }
    static string Sign(HandleInfo id, string body, byte[] key)
    {
        // Tying the signature to the underlying file also protects a player's
        // replacement copied byte for byte from a former request.
        // NTFS filename tunnelling can restore a previous lab.run's creation time on rename.
        string identity = $"{id.Volume:X8}{id.IndexHigh:X8}{id.IndexLow:X8}";
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(identity + body)));
    }
    static bool PlainFile(SafeFileHandle file, out HandleInfo info) =>
        GetFileInformationByHandle(file, out info) && (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0
        && info.Links == 1 && (info.IndexLow != 0 || info.IndexHigh != 0);

    static SafeFileHandle Open(string path, uint access, FileMode mode, out int error)
    {
        var handle = CreateFileW(path, access, FileShare.None, 0, mode, OpenReparse, 0);
        error = handle.IsInvalid ? Marshal.GetLastWin32Error() : 0;
        return handle;
    }
    static bool RenameNew(SafeFileHandle file, string destination)
    {
        // FILE_RENAME_INFO: null root handle, absolute UTF-16 path and ReplaceIfExists=false.
        byte[] name = Encoding.Unicode.GetBytes(destination);
        int lengthAt = 2 * IntPtr.Size, nameAt = lengthAt + sizeof(uint);
        byte[] buffer = new byte[nameAt + name.Length + 2];
        BitConverter.TryWriteBytes(buffer.AsSpan(lengthAt), name.Length);
        name.CopyTo(buffer, nameAt);
        if (SetFileInformationByHandle(file, 3, buffer, (uint)buffer.Length)) return true;
        int error = Marshal.GetLastWin32Error();
        if (error is 5 or 32 or 80 or 183) return false;
        throw Failure(error);
    }
    static bool MarkForDeletion(SafeFileHandle file) => SetFileInformationByHandle(file, 4, [1], 1);
    static IOException Failure(int code) => new("修改器命令文件操作失败。", new Win32Exception(code));
    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        internal FileAttributes Attributes;
        internal uint CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, nint security, FileMode mode, uint flags, nint template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, byte[] buffer, uint size);
}
