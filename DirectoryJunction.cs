using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LarpManager;

internal static class DirectoryJunction
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern bool CreateDirectoryW(string path, nint security);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint length,
        nint output, uint capacity, out uint written, nint overlapped);

    // A directory junction works across local volumes without Developer Mode or elevation.
    static byte[] MountPoint(string target)
    {
        string canonical = Path.GetFullPath(target);
        if (canonical.StartsWith(@"\\", StringComparison.Ordinal)) throw new IOException("目录联接目标需要使用本机磁盘。");
        byte[] print = Encoding.Unicode.GetBytes(canonical), substitute = Encoding.Unicode.GetBytes(@"\??\" + canonical);
        byte[] buffer = new byte[20 + print.Length + substitute.Length];
        if (buffer.Length > 16384) throw new IOException("目录联接路径太长。");
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 0xA0000003); // IO_REPARSE_TAG_MOUNT_POINT
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), (ushort)(buffer.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(10), (ushort)substitute.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(12), (ushort)(substitute.Length + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(14), (ushort)print.Length);
        substitute.CopyTo(buffer, 16);
        print.CopyTo(buffer, 18 + substitute.Length);
        return buffer;
    }

    // Create exclusively. Keep the handle to the junction itself, never to its target.
    // Windows removes only this link on worker exit, even on failed starts and crashes.
    internal static SafeFileHandle Temporary(string path, string target)
    {
        LocalFiles.NoLinks(target);
        LocalFiles.NoLinks(Path.GetDirectoryName(path)!);
        var buffer = MountPoint(target);
        if (!CreateDirectoryW(path, 0))
            throw new IOException("无法创建临时插件目录，已保留原有文件。" + path, new Win32Exception(Marshal.GetLastWin32Error()));
        const uint writeAndDelete = 0x40010000, openJunction = 0x02200000, deleteOnClose = 0x04000000;
        var handle = CreateFileW(path, writeAndDelete, 3, 0, 3, openJunction | deleteOnClose, 0);
        if (handle.IsInvalid || !DeviceIoControl(handle, 0x000900A4, buffer, (uint)buffer.Length, 0, 0, out _, 0))
        {
            var error = new Win32Exception(Marshal.GetLastWin32Error());
            // Only a valid handle has delete-on-close. Undo our exclusive mkdir
            // if opening failed, and leave any links or non-empty folders alone.
            if (handle.IsInvalid)
            {
                try { LocalFiles.NoLinks(path); Directory.Delete(path, false); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            handle.Dispose();
            throw new IOException("无法连接修改器目录。请使用支持目录联接的本地磁盘，或停用修改器。", error);
        }
        return handle;
    }

    internal static void Create(string path, string target)
    {
        var buffer = MountPoint(target);
        Directory.CreateDirectory(path);
        try
        {
            using var handle = CreateFileW(path, 0x40000000, 7, 0, 3, 0x02200000, 0);
            if (handle.IsInvalid || !DeviceIoControl(handle, 0x000900A4, buffer, (uint)buffer.Length, 0, 0, out _, 0))
                throw new IOException("未能建立共享存档连接。请确认 VODKA 位于支持目录联接的本机磁盘。", new Win32Exception(Marshal.GetLastWin32Error()));
        }
        catch { Directory.Delete(path, false); throw; }
    }
}
