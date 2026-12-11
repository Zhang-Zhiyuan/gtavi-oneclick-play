using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LarpManager;

internal static class CommunityDlssg
{
    internal const string Provider = "community-dlssg";
    internal const string Version = "0.4.3-bugfix2";
    internal static readonly string[] Modes = ["2x", "3x", "4x", "5x", "6x"];
    internal static string Preference(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "frame-generation.ini");
    internal static string Folder(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "dlssg", Version + "-sl2.14.16");
    internal static bool CompatibleVersion(string? version) => version != null && ReleaseInfo.CompareVersions(version, "v1.1.7") >= 0;

    internal static bool Selected(string root) =>
        IniFile.Read(Preference(root), "").GetValueOrDefault("provider") == Provider;

    internal static string? RuntimeNotice(string line)
    {
        if (!line.Contains("Streamline", StringComparison.Ordinal)) return null;
        if (line.Contains("is not supported here") || line.Contains("larp's own present stays") ||
            line.Contains("DLSS Frame Generation stays off") || line.Contains("swap chain could not be made through the proxy"))
            return "社区插帧未能启用。可检查驱动和 Windows 硬件加速 GPU 计划，或在画面设置中选择 FSR 2×。";
        bool lowered = line.Contains("stepped down generated frames");
        if (!lowered && !line.Contains("DLSS Frame Generation switched")) return null;
        string plain = Regex.Replace(line, @"\x1B\[[0-9;]*m", "");
        if (!Regex.IsMatch(plain, @"\bcode=0\b") || (!lowered && !plain.Contains("on=true"))) return null;
        var mode = Regex.Match(plain, lowered ? @"\bfallback_times=([2-6])\b" : @"\btimes=([2-6])\b");
        if (!mode.Success) return null;
        return (lowered ? "Streamline 已将社区插帧降至 " : "Streamline 已接受社区插帧 ") +
            mode.Groups[1].Value + "×。实际显示帧率可在 F9 面板查看。";
    }

    internal static void ConfigureLaunch(string root, string gpu, ProcessStartInfo start)
    {
        if (!Selected(root)) return;
        var settings = IniFile.Read(Path.Combine(root, LocalFiles.Picture), "picture");
        if (settings.GetValueOrDefault("frame_generator") != "dlss" ||
            settings.GetValueOrDefault("frame_generation", "off") is "default" or "off") return;
        if (!Modes.Contains(settings.GetValueOrDefault("frame_generation")) ||
            settings.GetValueOrDefault("upscaler") is not ("dlss" or "fsr"))
            throw new IOException("社区 DLSS 插帧需要选择有效倍率，并启用 DLSS 或 FSR 超分。");
        if (GraphicsAdapters.Installed(root) != GpuPlatform.Nvidia || !Hardware.SupportsCommunityDlssFg(gpu) ||
            !CompatibleVersion(LocalFiles.BuildVersion(root)))
            throw new IOException("此设置需要 RTX 20 或 30 系和支持 Streamline 的 NVIDIA 版 LARP。请在画面设置中重新选择插帧。");
        string folder = Folder(root);
        start.Environment["LARP_MFG_UNLOCKER"] = "1";
        start.Environment["LARP_MFG_UNLOCKER_DLL"] = Path.Combine(folder, "winmm.dll");
        start.Environment["LARP_STREAMLINE_DIR"] = Path.Combine(folder, "streamline");
        start.Environment["LARP_FG_BACKEND"] = "streamline";
        start.Environment.TryGetValue("RUST_LOG", out var filter);
        start.Environment["LARP_LOG"] = (string.IsNullOrWhiteSpace(filter) ? "info" : filter) +
            ",larp_gpu::slfg=info,larp_gpu::dlss=info";
    }

    // The worker holds the installation lock. No plugin is put on the default DLL search path.
    internal static void PrepareForLaunch(string root, ProcessStartInfo start)
    {
        if (!start.Environment.ContainsKey("LARP_MFG_UNLOCKER_DLL")) return;
        string folder = Folder(root);
        string receipt = Path.Combine(folder, "oneclick-package.txt");
        LocalFiles.NoLinks(receipt);
        if (!File.Exists(receipt))
        {
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new IOException("社区插帧组件目录已被其他文件占用。请移开该目录后重试。\n" + folder);
            LocalFiles.Text(receipt, Version);
        }
        else if (File.ReadAllText(receipt) != Version)
            throw new IOException("社区插帧组件目录的版本标记与启动器不符。\n" + folder);

        using var manifest = typeof(CommunityDlssg).Assembly.GetManifestResourceStream("LarpManager.community-dlssg.xml")!;
        foreach (var part in XDocument.Load(manifest).Descendants("CommunityPart"))
        {
            string file = LocalFiles.Inside(folder, (string)part.Attribute("Include")!);
            string digest = (string)part.Attribute("Expected")!;
            LocalFiles.NoLinks(file);
            if (File.Exists(file) && LocalFiles.Hash(file) == digest) continue;
            using var payload = CommunityDlssgBundle.Payload.Open(digest) ??
                throw new IOException("缺少内置的社区 DLSS 插帧文件，请使用完整的 Windows 发布版。");
            LocalFiles.AtomicWrite(file, output => payload.CopyTo(output));
            if (LocalFiles.Hash(file) != digest) throw new IOException("社区 DLSS 插帧组件校验失败。\n" + file);
        }
        string mode = IniFile.Read(Path.Combine(root, LocalFiles.Picture), "picture")["frame_generation"];
        int generated = Array.IndexOf(Modes, mode) + 1;
        if (generated == 0) throw new IOException("社区 DLSS 插帧倍率无效。");
        string config = $"[General]\nEnabled=1\n[FrameGeneration]\nEngine=DLSS\nMaxGeneratedFrames={generated}\n" +
            "[DLSSG]\nOptimized=1\nMode=Quality\nPreset=A\n[SuperResolution]\nMode=Off\n[RayReconstruction]\nMode=Off\n" +
            "[Runtime]\nMode=Bundled\n[Logging]\nLevel=1\n";
        string ini = Path.Combine(folder, "dlssg_sm86.ini");
        LocalFiles.NoLinks(ini);
        if (!File.Exists(ini) || File.ReadAllText(ini) != config) LocalFiles.Text(ini, config);
    }
}
