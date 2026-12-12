using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace LarpManager;

public sealed class HardwareSensors : IDisposable
{
    readonly List<(string Name, nint Device)> cards = new();
    bool initialized;
    bool memoryV2Available = true;
    readonly RadeonSensors? radeon;

    public HardwareSensors(GpuPlatform? platform=null)
    {
        platform??=GraphicsAdapters.Detect().FirstOrDefault()?.Platform;
        if(platform==GpuPlatform.Amd){radeon=new RadeonSensors();return;}
        if(platform!=GpuPlatform.Nvidia)return;
        try
        {
            if (Nvml.nvmlInit_v2() != 0) return;
            initialized = true;
            if (Nvml.nvmlDeviceGetCount_v2(out uint count) != 0) return;
            for (uint index = 0; index < count; index++)
            {
                if (Nvml.nvmlDeviceGetHandleByIndex_v2(index, out var device) != 0) continue;
                var name = new StringBuilder(128);
                string model = Nvml.nvmlDeviceGetName(device, name, (uint)name.Capacity) == 0
                    ? name.ToString().Replace("NVIDIA ", "", StringComparison.Ordinal) : "NVIDIA";
                cards.Add((count > 1 ? $"GPU {index} · {model}" : model, device));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Dispose();
        }
    }

    public string Read(bool explainMissingCpu = false)
    {
        var lines = new List<string>();
        foreach (var (name, device) in cards)
        {
            string watts = Nvml.nvmlDeviceGetPowerUsage(device, out uint mw) == 0 ? $"{mw / 1000.0:F0} W" : "— W";
            string heat = Nvml.nvmlDeviceGetTemperature(device, 0, out uint temp) == 0 ? $"{temp} °C" : "— °C";
            string load = Nvml.nvmlDeviceGetUtilizationRates(device, out var use) == 0 ? $"{use.Gpu}%" : "—%";
            lines.Add(name);
            lines.Add($"GPU  {watts}   {heat}   {load}");
            if (ReadMemory(device) is { } mem)
                lines.Add($"显存  {mem.Used / 1073741824.0:F1} / {mem.Total / 1073741824.0:F1} GiB");
            else lines.Add("显存  暂无读数");
        }
        radeon?.Read(lines);
        if (lines.Count == 0) lines.Add(radeon==null?"GPU  暂无驱动传感器读数":"AMD Radeon  暂无 ADLX 驱动传感器读数");
        if (CpuWatts() is float cpu) lines.Add($"CPU 功耗  {cpu:F0} W");
        else if (explainMissingCpu) lines.Add("CPU 功耗  暂无传感器读数");
        return string.Join(Environment.NewLine, lines);
    }

    (ulong Total, ulong Used)? ReadMemory(nint device)
    {
        if (memoryV2Available)
        {
            try
            {
                var memory = new Nvml.MemoryV2 { Version = (2u << 24) | (uint)Marshal.SizeOf<Nvml.MemoryV2>() };
                if (Nvml.nvmlDeviceGetMemoryInfo_v2(device, ref memory) == 0 &&
                    memory.Total > 0 && memory.Used <= memory.Total)
                    return (memory.Total, memory.Used);
            }
            catch (EntryPointNotFoundException) { memoryV2Available = false; }
        }
        if (Nvml.nvmlDeviceGetMemoryInfo(device, out var legacy) == 0 && legacy.Total > 0 && legacy.Used <= legacy.Total)
            return (legacy.Total, legacy.Used);
        return null;
    }

    // MSI Afterburner's published MAHM v2 monitoring interface. Opening read-only on
    // each sample also releases the mapping when Afterburner closes or restarts.
    static float? CpuWatts()
    {
        const int dataOffset = 5 * 260;
        const int idOffset = dataOffset + 20;
        try
        {
            using var map = MemoryMappedFile.OpenExisting("MAHMSharedMemory", MemoryMappedFileRights.Read);
            using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            if (view.Capacity < 32 || view.ReadUInt32(0) != 0x4D41484D || view.ReadUInt32(4) >> 16 != 2) return null;
            long header = view.ReadUInt32(8), count = view.ReadUInt32(12), stride = view.ReadUInt32(16);
            long age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - view.ReadUInt32(20);
            if (age is < -5 or > 30 || header < 32 || header > view.Capacity || stride < idOffset + 4
                || count > 4096 || count > (view.Capacity - header) / stride) return null;
            for (long index = 0; index < count; index++)
            {
                long pos = header + index * stride;
                // The source ID identifies CPU power. Confirm the unlocalized unit is watts.
                if (view.ReadUInt32(pos + idOffset) != 0x100 || view.ReadUInt16(pos + 260) != 'W') continue;
                float value = view.ReadSingle(pos + dataOffset);
                if (float.IsFinite(value) && value >= 0 && value < float.MaxValue) return value;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    public void Dispose()
    {
        radeon?.Dispose();
        cards.Clear();
        if (initialized) { Nvml.nvmlShutdown(); initialized = false; }
    }

    static class Nvml
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Usage { public uint Gpu, Memory; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Memory { public ulong Total, Free, Used; }
        [StructLayout(LayoutKind.Sequential)]
        internal struct MemoryV2 { public uint Version; public ulong Total, Reserved, Free, Used; }

        const string Driver = "nvml.dll";
        [DllImport(Driver)] internal static extern int nvmlInit_v2();
        [DllImport(Driver)] internal static extern int nvmlShutdown();
        [DllImport(Driver)] internal static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport(Driver)] internal static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);
        [DllImport(Driver, CharSet = CharSet.Ansi, ExactSpelling = true)]
        internal static extern int nvmlDeviceGetName(nint device, [Out] StringBuilder name, uint size);
        [DllImport(Driver)] internal static extern int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);
        [DllImport(Driver)] internal static extern int nvmlDeviceGetTemperature(nint device, uint sensor, out uint degrees);
        [DllImport(Driver)] internal static extern int nvmlDeviceGetUtilizationRates(nint device, out Usage usage);
        [DllImport(Driver)] internal static extern int nvmlDeviceGetMemoryInfo(nint device, out Memory memory);
        [DllImport(Driver)] internal static extern int nvmlDeviceGetMemoryInfo_v2(nint device, ref MemoryV2 memory);
    }
}
