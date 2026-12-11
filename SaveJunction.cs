using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LarpManager;

internal static class SaveJunction
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, uint length,
        nint output, uint capacity, out uint written, nint overlapped);

    // A directory junction works across local volumes without Developer Mode or elevation.
    internal static void Create(string path, string target)
    {
        string canonical = Path.GetFullPath(target);
        if (canonical.StartsWith(@"\\", StringComparison.Ordinal)) throw new IOException("共享存档目标需要使用本机磁盘。");
        byte[] print = Encoding.Unicode.GetBytes(canonical), substitute = Encoding.Unicode.GetBytes(@"\??\" + canonical);
        byte[] buffer = new byte[20 + print.Length + substitute.Length];
        if (buffer.Length > 16384) throw new IOException("共享存档路径太长。");
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, 0xA0000003); // IO_REPARSE_TAG_MOUNT_POINT
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), (ushort)(buffer.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(10), (ushort)substitute.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(12), (ushort)(substitute.Length + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(14), (ushort)print.Length);
        substitute.CopyTo(buffer, 16);
        print.CopyTo(buffer, 18 + substitute.Length);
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
