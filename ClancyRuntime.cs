using System.Diagnostics;
using System.IO.Compression;

namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    // Clancy's classic translation runner accepts the shared run/--execute contract.
    // The separate native setup and elevated driver profile tool are never run here.
    const string ClancyRunner = @"bin\clancy.exe";
    static readonly string[] ClancySizes = ["3840x2160","2560x1440","1920x1080","1664x936","1600x900","1280x720",
        "5120x2160","3840x1600","3440x1440","2560x1080","5120x1440","3840x1080"];

    // Clancy 3.1.6 ships no third-party DLLs. All fourteen SHA-256 pins in its
    // apps/clancy-launcher/src/deps.rs for these SDKs match the verified 1.4.0 bundle.
    static readonly string[] ClancyDependencies = [
        @"D3D12\D3D12Core.dll", @"D3D12\d3d12SDKLayers.dll", @"D3D12\LICENSE-Microsoft-Agility-SDK.txt",
        @"fsr\amd_fidelityfx_loader_dx12.dll", @"fsr\amd_fidelityfx_upscaler_dx12.dll",
        @"fsr\amd_fidelityfx_framegeneration_dx12.dll", @"fsr\LICENSE-AMD-FSR-SDK.md", @"fsr\THIRD-PARTY-NOTICE-AMD-FSR-SDK.md",
        @"dlss\nvngx_dlss.dll", @"dlss\nvngx_dlssg.dll", @"dlss\nvngx_dlssd.dll", @"dlss\LICENSE-NVIDIA-RTX-SDKs.txt",
        @"streamline\sl.interposer.dll", @"streamline\sl.common.dll", @"streamline\sl.dlss_g.dll",
        @"streamline\sl.pcl.dll", @"streamline\sl.reflex.dll", @"streamline\LICENSE-Streamline-MIT.txt",
        @"streamline\LICENSE-NVIDIA-Reflex-SDK.txt", @"streamline\LICENSE-NVIDIA-RTX-SDKs.txt",
        @"sdl\SDL3.dll", @"sdl\LICENSE-SDL.txt"
    ];

    static string[] ClancyFiles() => [ClancyRunner, "VERSION", .. ClancyDependencies.Select(f => Path.Combine("bin", f))];

    static async Task InstallClancy(string stage, CancellationToken ct)
    {
        var shaders = Path.Combine(stage, @"bin\shader-replace");
        if (!HasBytes(Path.Combine(stage, ClancyRunner)) || !Directory.Exists(shaders) ||
            !Directory.EnumerateFiles(shaders, "*.dxil").Any(HasBytes))
            throw new InvalidDataException("Clancy 发布包缺少经典引擎或着色器。");

        await using var buffer = await OpenNvidiaBundle(stage, ct).ConfigureAwait(false);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen:true);
        foreach (var relative in ClancyDependencies)
        {
            ct.ThrowIfCancellationRequested();
            var entry = archive.GetEntry("Larp/bin/" + relative.Replace('\\', '/'))
                ?? throw new InvalidDataException("内置运行库缺少 " + relative);
            var destination = LocalFiles.Inside(stage, @"bin\" + relative);
            LocalFiles.NoLinks(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            // If a new release starts shipping its own SDKs, don't silently mix versions.
            await using var input = entry.Open();
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
            await input.CopyToAsync(output, ct).ConfigureAwait(false);
        }
    }

    void ConfigureClancy(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card)
    {
        int budget = start.ArgumentList.IndexOf("--stream-budget");
        if (budget >= 0 && (!int.TryParse(start.ArgumentList[budget + 1], out int mb) || mb is < 2000 or > 16000))
            throw new InvalidDataException("Clancy 的流送预算请选择默认值或 2000 至 16000 MiB。");
        string bin = Path.GetDirectoryName(Executable(build))!;
        start.WorkingDirectory = BuildPath(build);
        var env = start.Environment;
        foreach (var key in env.Keys.Where(k => k.StartsWith("CLANCY_", StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("DARNER_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(key);

        // Preserve LARP_* for the launcher's logging and CommunityDlssg.PrepareForLaunch.
        env["LARP_LOG"] = "warn,clancy::mods=info,clancy_gpu::pipeline::make=info,clancy_gpu::host=info,clancy_gpu::slfg=info,clancy_gpu::dlss=info,clancy_hle::modules::gameinput::mouse=info";
        // Clancy follows the last input device only when both controls and prompts
        // are auto. Direct mouse look is independent of the prompt selection.
        env["LARP_CONTROLS"] = input == "mnk" && env["LARP_PROMPTS"] == "auto" ? "auto" : input;
        env["LARP_DISPLAY_MODE"] = "borderless";
        env["LARP_DS_TRIGGERS"] = "1";
        env["LARP_TRAINER"] = "1";
        env["LARP_SHADER_REPLACE"] = Path.Combine(bin, "shader-replace");
        env["LARP_FSR_PATH"] = Path.Combine(bin, "fsr");
        env["LARP_CONTROLS_INI"] = VodkaBindings.PathFor(this, false);
        env.Remove("LARP_MNK_BINDINGS");
        if (input != "pad") env["LARP_MOUSE_CAMERA"] = "direct";
        if (card.Platform == GpuPlatform.Nvidia)
        {
            env["LARP_DLSS_PATH"] = Path.Combine(bin, "dlss");
            env["LARP_STREAMLINE_DIR"] = Path.Combine(bin, "streamline");
            if (env.ContainsKey("LARP_MFG_UNLOCKER"))
            {
                if (!Hardware.SupportsCommunityDlssFg(card.Name))
                    throw new InvalidDataException("Clancy 社区插帧仅供 RTX 20、30 系使用。");
                var folder = CommunityDlssg.Folder(Root);
                env["LARP_MFG_UNLOCKER"] = "1";
                env["LARP_MFG_UNLOCKER_DLL"] = Path.Combine(folder, "winmm.dll");
                env["LARP_STREAMLINE_DIR"] = Path.Combine(folder, "streamline");
                env["LARP_FG_BACKEND"] = "streamline";
            }
            else
            {
                // Override any old F10 unlocker preference, including Clancy's built-in one.
                env["LARP_MFG_UNLOCKER"] = "0";
                env["LARP_FG_BACKEND"] = "ngx";
            }
        }
        foreach (var (key, value) in env.Where(p => p.Key.StartsWith("LARP_", StringComparison.Ordinal)).ToArray())
            env["CLANCY_" + key[5..]] = value;
    }
}
