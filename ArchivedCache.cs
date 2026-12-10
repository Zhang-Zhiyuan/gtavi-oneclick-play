using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace LarpManager;

internal readonly record struct CacheFileId(uint Volume, ulong Index, long Length, ulong LastWrite);

internal sealed class CacheReport(bool collect)
{
    internal Dictionary<string,CacheFileId>? Selection { get; } = collect ? new(StringComparer.OrdinalIgnoreCase) : null;
    internal int Count { get; set; }
    internal long Bytes { get; set; }
    internal bool Interrupted { get; set; }
    internal string Size => Bytes >= 1L << 30 ? $"{Bytes / (double)(1L << 30):0.00} GiB" :
        Bytes >= 1L << 20 ? $"{Bytes / (double)(1L << 20):0.0} MiB" : $"{Bytes:N0} 字节";
    internal string CleanedText => (Interrupted ? "清理已停止。" : "") + $"已清理 {Count:N0} 个旧缓存文件，共 {Size}。";
}

// Follow only LARP's known Windows cache layout inside an archived cache.
// Keep the cache root, unknown entries and all rollback metadata in place.
internal sealed class ArchivedCache(string root, CacheReport result, bool deleting, CacheReport? preview, CancellationToken token)
{
    readonly Stopwatch sinceProcessCheck = Stopwatch.StartNew();
    static readonly Regex WindowsBlobs = new(@"\Ablobs-windows-v1-[a-f0-9]{64}-[a-f0-9]{16}-(?:plain|pix)\z",
        RegexOptions.CultureInvariant);
    enum Format { Shader, Blob, PipelineList, ShaderList, Manifest }

    internal void Visit(string archive)
    {
        InDirectory(archive, dir =>
        {
            InDirectory(Path.Combine(dir, "shaders"), shader => Buckets(shader, 62, Format.Shader));
            InDirectory(Path.Combine(dir, "pipelines"), pipes =>
            {
                Inspect(Path.Combine(pipes, "created-pipelines.bin"), Format.PipelineList);
                Inspect(Path.Combine(pipes, "created-shaders.bin"), Format.ShaderList);
                foreach (string blob in Directory.EnumerateDirectories(pipes))
                {
                    if (!WindowsBlobs.IsMatch(Path.GetFileName(blob))) continue;
                    InDirectory(blob, folder =>
                    {
                        Inspect(Path.Combine(folder, "warm-manifest-v1.bin"), Format.Manifest);
                        Buckets(folder, 30, Format.Blob);
                    });
                }
            });
            InDirectory(Path.Combine(dir, "dstorage"), StoragePair);
        });
    }

    void Buckets(string dir, int nameLength, Format format)
    {
        foreach (string path in Directory.EnumerateDirectories(dir))
        {
            token.ThrowIfCancellationRequested();
            if (!HexName(path, 2)) continue;
            InDirectory(path, bucket =>
            {
                foreach (string file in Directory.EnumerateFiles(bucket))
                {
                    token.ThrowIfCancellationRequested();
                    if (HexName(file, nameLength)) Inspect(file, format);
                }
            });
        }
    }
    static bool HexName(string path, int length)
    {
        var name = Path.GetFileName(path.AsSpan());
        return name.Length == length && name.IndexOfAnyExcept("0123456789abcdef") < 0;
    }

    static bool Recognized(Format format, ReadOnlySpan<byte> head, long length)
    {
        if (format == Format.Shader)
        {
            if (head.Length < 16 || !head.StartsWith("VSH1"u8) || !head[12..].StartsWith("DXBC"u8)) return false;
            uint bytecode = BinaryPrimitives.ReadUInt32LittleEndian(head[8..]);
            return BinaryPrimitives.ReadUInt32LittleEndian(head[4..]) < 8 && bytecode >= 32 && bytecode <= length - 12;
        }
        return format switch
        {
            Format.Blob => head.Length >= 32 && head.StartsWith("VICBLOB1"u8) && length > 32 &&
                BinaryPrimitives.ReadUInt64LittleEndian(head[8..]) == (ulong)(length - 32),
            Format.PipelineList => head.StartsWith("VICPSOS1"u8),
            Format.ShaderList => head.StartsWith("VICPSHD1"u8),
            Format.Manifest => head.Length >= 40 && head.StartsWith("VICMAN01"u8),
            _ => false
        };
    }

    void Inspect(string path, Format format)
    {
        using var file = OpenFile(path, out var id);
        if (file == null) return;
        Span<byte> head = stackalloc byte[48];
        int read = RandomAccess.Read(file, head, 0);
        if (Recognized(format, head[..read], id.Length)) Complete(path, file, id);
    }
    void StoragePair(string dir)
    {
        string dataPath = Path.Combine(dir, "data.bin"), indexPath = Path.Combine(dir, "index.bin");
        using var data = OpenFile(dataPath, out var dataId);
        using var index = OpenFile(indexPath, out var indexId);
        if (data == null || index == null || indexId.Length < 48 || (indexId.Length - 48) % 72 != 0) return;
        Span<byte> a = stackalloc byte[48], b = stackalloc byte[48];
        if (RandomAccess.Read(data, a, 0) != 48 || RandomAccess.Read(index, b, 0) != 48 ||
            !a.StartsWith("larp dstorage\0\0\0"u8) || !a.SequenceEqual(b)) return;
        // LARP reconstructs the pair when either header is absent. If interrupted
        // between dispositions only the smaller index can be left behind.
        if (Complete(dataPath, data, dataId)) Complete(indexPath, index, indexId);
    }
    bool Complete(string path, SafeFileHandle file, CacheFileId id)
    {
        if (deleting)
        {
            byte remove = 1;
            if (!SetFileInformationByHandle(file, 4 /* FileDispositionInfo */, ref remove, 1)) return false;
        }
        result.Selection?.Add(path, id);
        result.Count++;
        result.Bytes += id.Length;
        return true;
    }

    SafeFileHandle? OpenFile(string path, out CacheFileId id)
    {
        id = default;
        token.ThrowIfCancellationRequested();
        if (deleting && sinceProcessCheck.Elapsed.TotalSeconds >= 2)
        {
            try { LocalFiles.RequireStopped(root); }
            catch (IOException) { result.Interrupted = true; throw new OperationCanceledException(); }
            sinceProcessCheck.Restart();
        }
        if (preview?.Selection is {} approved && !approved.ContainsKey(path)) return null;
        var handle = Open(path, directory: false, deleting, out var info);
        if (handle == null) return null;
        id = new(info.Volume, Join(info.IndexHigh, info.IndexLow), (long)Join(info.SizeHigh, info.SizeLow),
            Join(info.WriteHigh, info.WriteLow));
        if (info.Links == 1 && (preview?.Selection == null || preview.Selection[path] == id)) return handle;
        handle.Dispose();
        return null;
    }
    static ulong Join(uint high, uint low) => ((ulong)high << 32) | low;

    static void InDirectory(string path, Action<string> visit)
    {
        // Pin each parent against renames while resolving its children. Open the
        // final component itself so neither junctions nor file symlinks are followed.
        using var handle = PinDirectory(path);
        if (handle == null) return;
        try { visit(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    internal static SafeFileHandle? PinDirectory(string path) => Open(path, true, false, out _);
    static SafeFileHandle? Open(string path, bool directory, bool delete, out HandleInfo info)
    {
        const uint readAttributes = 0x80, genericRead = 0x80000000, deleteAccess = 0x10000;
        const uint openReparsePoint = 0x00200000, backupSemantics = 0x02000000;
        // The snapshot GUID and the driver's 100-character folder name readily
        // exceed MAX_PATH, even when the installation itself has a short name.
        string native = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path :
            path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
        var handle = CreateFileW(native, directory ? readAttributes : genericRead | (delete ? deleteAccess : 0),
            directory ? FileShare.ReadWrite : FileShare.None, 0, FileMode.Open,
            directory ? openReparsePoint | backupSemantics : openReparsePoint, 0);
        info = default;
        if (!handle.IsInvalid && GetFileInformationByHandle(handle, out info) &&
            !info.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
            info.Attributes.HasFlag(FileAttributes.Directory) == directory &&
            (directory || !info.Attributes.HasFlag(FileAttributes.ReadOnly))) return handle;
        handle.Dispose();
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        internal FileAttributes Attributes;
        internal uint CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, nint security,
        FileMode mode, uint flags, nint template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out HandleInfo info);
    [DllImport("kernel32.dll")]
    static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref byte value, uint size);
}
