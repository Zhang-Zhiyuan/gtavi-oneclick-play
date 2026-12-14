using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LarpManager;

// Inspect and retire the same file handle. Keep each parent pinned to avoid
// following redirected directories while an owned file is being verified.
internal static class PinnedFiles
{
    internal static bool MarkForDeletion(SafeFileHandle file) => SetDeletePending(file, true);

    internal static bool SetDeletePending(SafeFileHandle file, bool pending)
    {
        byte remove = pending ? (byte)1 : (byte)0;
        return SetFileInformationByHandle(file, 4 /* FileDispositionInfo */, ref remove, 1);
    }

    internal static SafeFileHandle? PinDirectory(string path) => Open(path, true, false, out _);
    internal static SafeFileHandle? Open(string path, bool directory, bool delete, out HandleInfo info)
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
    internal struct HandleInfo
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
