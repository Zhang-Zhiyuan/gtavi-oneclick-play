using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace LarpManager;

public enum GpuPlatform { Nvidia, Amd }
public sealed record GraphicsCard(string Name, GpuPlatform Platform, ulong DedicatedVideoBytes = 0);

internal static class GraphicsAdapters
{
    internal static string Label(this GpuPlatform platform) => platform == GpuPlatform.Amd ? "AMD Radeon" : "NVIDIA";
    internal static GpuPlatform? Installed(string root)
    {
        var path = Path.Combine(root, "BUILD.txt");
        if (!File.Exists(path)) return null;
        return FromBuildHeader(File.ReadLines(path).FirstOrDefault() ?? "");
    }

    internal static GpuPlatform? FromBuildHeader(string header)
    {
        if (header.Contains("Windows NVIDIA", StringComparison.OrdinalIgnoreCase)) return GpuPlatform.Nvidia;
        if (Regex.IsMatch(header, @"\b(?:AMD|Radeon)\b", RegexOptions.IgnoreCase)) return GpuPlatform.Amd;
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    unsafe struct AdapterDesc
    {
        public fixed char Description[128];
        public uint Vendor, Device, Subsystem, Revision;
        public nuint DedicatedVideo, DedicatedSystem, Shared;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }
    [DllImport("dxgi.dll", ExactSpelling = true)]
    static extern int CreateDXGIFactory1(in Guid iid, out nint factory);

    // IDXGIFactory6::EnumAdapterByGpuPreference and IDXGIAdapter1::GetDesc1.
    // Match LARP's high-performance order on hybrid systems and skip software adapters.
    internal static unsafe List<GraphicsCard> Detect()
    {
        var result = new List<GraphicsCard>();
        var factoryId = new Guid("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
        var adapterId = new Guid("29038f61-3839-4626-91fd-086879011a05");
        nint factory;
        try { if (CreateDXGIFactory1(in factoryId, out factory) < 0) return result; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return result; }
        try
        {
            var enumerate = (delegate* unmanaged[Stdcall]<nint, uint, int, Guid*, nint*, int>)(*(nint**)factory)[29];
            for (uint i = 0; i < 64; i++)
            {
                nint adapter = 0;
                if (enumerate(factory, i, 2, &adapterId, &adapter) < 0 || adapter == 0) break;
                try
                {
                    AdapterDesc info = default;
                    var describe = (delegate* unmanaged[Stdcall]<nint, AdapterDesc*, int>)(*(nint**)adapter)[10];
                    if (describe(adapter, &info) < 0 || (info.Flags & 2) != 0) continue;
                    GpuPlatform? platform = info.Vendor switch { 0x1002 => GpuPlatform.Amd, 0x10de => GpuPlatform.Nvidia, _ => null };
                    if (platform.HasValue)
                    {
                        var card = new GraphicsCard(new string(info.Description, 0, 128).TrimEnd('\0'), platform.Value, info.DedicatedVideo);
                        if (!result.Contains(card)) result.Add(card);
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return result;
    }
}
