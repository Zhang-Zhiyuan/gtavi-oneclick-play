using System.Diagnostics;
using System.IO.Compression;

namespace LarpManager;

// These projects use the same run/--execute contract as VODKA, but publish
// self-contained ZIPs. Never run an installer or a script from a portable ZIP.
internal sealed partial class VodkaRuntime
{
    internal string Engine { get; }
    internal bool Portable => Engine is "lmb" or "tequila";
    internal static string NameFor(string engine) => engine switch
    {
        "lmb" => "LMB", "tequila" => "TEQUILA", "vodka" => "VODKA",
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    internal string Name => NameFor(Engine);
    internal static string Source(string engine) => engine switch
    {
        "lmb" => "larp-more-better/larp-more-better",
        "tequila" => "neon-agi/tequila",
        "vodka" => GitHubReleases.Vodka,
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    internal static string Project(string engine) => engine == "vodka" ? Repository : "https://github.com/" + Source(engine);
    internal static string Package(string engine, string tag) => engine switch
    {
        "lmb" => $"LarpMoreBetter-{tag.TrimStart('v')}.zip",
        "tequila" => $"TEQUILA-{tag}-portable-windows-x64.zip",
        "vodka" => AssetName,
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };

    // Fallback release metadata only. The two extra packages are optional
    // downloads, not hundreds of megabytes added to every launcher update.
    internal static GitHubAsset? Baseline(string engine) => engine switch
    {
        "lmb" => new("v0.8.1", false, new(2026,12,21,8,28,33,TimeSpan.Zero), Package(engine, "v0.8.1"), 0, 227701264,
            "4366518eda1362ad040477a591da75699098dbb70355e000490974cc29d7c724", ""),
        "tequila" => new("v3.2.1", false, new(2026,12,23,10,6,40,TimeSpan.Zero), Package(engine, "v3.2.1"), 0, 194142342,
            "9fe0a770c5ac0e96ae6939fab71ce5835578d27124476d298adb841cc861b76d", ""),
        "vodka" => Releases.BundledVodka,
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    internal static GitHubAsset? Offer(string engine, GitHubAsset? online)
    {
        if (engine == "vodka") return PreferredOffer(online);
        var pin = Baseline(engine)!;
        if (online == null || ReleaseInfo.CompareVersions(online.Tag, pin.Tag) < 0) return pin;
        if (online.Preview || !ValidTag(online.Tag) || online.Name != Package(engine, online.Tag) ||
            !GitHubReleases.ValidHash(online.Sha256) || online.Bytes <= 0 || online.Bytes > GitHubReleases.MaxAsset ||
            online.Tag == pin.Tag && (online.Bytes != pin.Bytes || !pin.Sha256.Equals(online.Sha256, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"{NameFor(engine)} 完整包与发布记录不匹配。");
        return online;
    }
    string Runner => Engine switch { "lmb" => @"bin\larp.exe", "tequila" => @"runner\bin\tequila.exe", _ => "vodka.exe" };
    internal string Executable(VodkaBuild build) => Path.Combine(BuildPath(build), Runner);
    string[] PortableFiles()
    {
        string bin = Path.GetDirectoryName(Runner)!;
        return new[] { Runner, Path.Combine(bin, "SDL3.dll"), Path.Combine(bin, @"D3D12\D3D12Core.dll"),
            Path.Combine(bin, @"fsr\amd_fidelityfx_loader_dx12.dll"), Path.Combine(bin, @"fsr\amd_fidelityfx_upscaler_dx12.dll"),
            Path.Combine(bin, @"fsr\amd_fidelityfx_framegeneration_dx12.dll") }
            .Concat(Engine == "lmb" ? new[] { @"bin\streamline\nvngx_dlss.dll", @"bin\streamline\nvngx_dlssg.dll",
                @"bin\streamline\sl.interposer.dll", @"bin\streamline\sl.dlss_g.dll", @"bin\dlss\nvngx_dlssd.dll" }
                : new[] { @"runner\bin\dlss\nvngx_dlss.dll", @"runner\bin\dlss\nvngx_dlssg.dll", @"runner\bin\dlss\nvngx_dlssd.dll" })
            .ToArray();
    }

    // TEQUILA's portable ZIP omits NVIDIA's NGX models. Use the verified
    // redistributables already packaged in the NVIDIA LarpCity release.
    static async Task InstallModels(string stage, CancellationToken ct)
    {
        var models = Path.Combine(stage, @"runner\bin\dlss");
        var missing = new[] { "nvngx_dlss.dll", "nvngx_dlssg.dll", "nvngx_dlssd.dll" }
            .Where(model => !File.Exists(Path.Combine(models, model))).ToArray();
        if (missing.Length == 0) return;
        var pin = Releases.BuiltIn(GpuPlatform.Nvidia);
        if (!Releases.Packaged) throw new InvalidDataException("TEQUILA 缺少 NVIDIA 运行库，请使用完整的 Windows 发布版。");
        await using var buffer = new FileStream(Path.Combine(stage, ".models.zip"), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 131072, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        await LarpRuntimeBundles.Content.CopyLarp(pin.Asset, pin.Bytes, buffer, ct).ConfigureAwait(false);
        buffer.Position = 0;
        var digest = await System.Security.Cryptography.SHA256.HashDataAsync(buffer, ct).ConfigureAwait(false);
        if (!Convert.ToHexString(digest).Equals(pin.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("内置 NVIDIA 运行库校验失败。");
        buffer.Position = 0;
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen:true);
        Directory.CreateDirectory(models);
        foreach (var model in missing)
        {
            ct.ThrowIfCancellationRequested();
            (archive.GetEntry("Larp/bin/dlss/" + model) ?? throw new InvalidDataException("缺少 " + model))
                .ExtractToFile(Path.Combine(models, model));
        }
    }

    // Keep the canonical settings for the launcher's log. Only the child
    // receives a translated TEQUILA_* environment.
    void ConfigurePortable(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card)
    {
        var env = start.Environment;
        foreach (var key in env.Keys.Where(k => k.StartsWith("TEQUILA_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(key);
        string bin = Path.GetDirectoryName(Executable(build))!;
        start.WorkingDirectory = Root;
        env["LARP_CONTROLS"] = input == "mnk" && env["LARP_PROMPTS"] == "auto" ? "auto" : input;
        env["LARP_DISPLAY_MODE"] = "borderless";
        env["LARP_DS_TRIGGERS"] = "1";
        env["LARP_TRAINER"] = "1";
        env["LARP_LOG"] = "warn,larp::mods=info,larp_gpu::pipeline::make=info,larp_gpu::host=info,larp_gpu::slfg=info,larp_gpu::dlss=info,larp_hle::modules::gameinput::mouse=info";
        if (input == "mnk") env["LARP_MOUSE_CAMERA"] = "direct";
        env["LARP_FSR_PATH"] = Path.Combine(bin, "fsr");
        env.Remove("LARP_SHADER_REPLACE");
        env.Remove("LARP_MNK_BINDINGS");
        env.Remove("LARP_STREAMLINE_DIR");
        if (card.Platform == GpuPlatform.Nvidia)
        {
            env["LARP_DLSS_PATH"] = Path.Combine(bin, Engine == "lmb" ? "streamline" : "dlss");
            if (env.ContainsKey("LARP_MFG_UNLOCKER"))
            {
                if (Engine != "lmb" || !Hardware.SupportsCommunityDlssFg(card.Name))
                    throw new InvalidDataException("当前引擎和显卡不支持社区插帧。");
                var folder = CommunityDlssg.Folder(Root);
                env["LARP_MFG_UNLOCKER"] = "1";
                env["LARP_MFG_UNLOCKER_DLL"] = Path.Combine(folder, "winmm.dll");
                env["LARP_STREAMLINE_DIR"] = Path.Combine(folder, "streamline");
                env["LARP_FG_BACKEND"] = "streamline";
            }
            else if (Hardware.NativeDlssLimit(card.Name) > 0)
            {
                env["LARP_MFG_UNLOCKER"] = "0";
                env["LARP_FG_BACKEND"] = "ngx";
                env["LARP_FRAME_GENERATOR"] = "dlss";
            }
        }
        start.ArgumentList.Add("--");
        start.ArgumentList.Add("-skipToIIS");
        if (Engine == "tequila")
        {
            // The hardware panel and startup wait read the draw count in the game title.
            env["TEQUILA_CAPTION_FPS"] = "1";
            foreach (var (key, value) in env.Where(pair => pair.Key.StartsWith("LARP_", StringComparison.Ordinal)).ToArray())
                env["TEQUILA_" + key[5..]] = key == "LARP_LOG" ? value?.Replace("larp", "tequila") : value;
        }
    }

    internal string BindingsVariable => Engine switch
    {
        "lmb" => "LARP_CONTROLS_INI", "tequila" => "TEQUILA_CONTROLS_INI", _ => "LARP_MNK_BINDINGS"
    };

    internal IDisposable? PreparePortable(string root, VodkaBuild build, ProcessStartInfo start)
    {
        if (!Portable || !string.Equals(start.FileName, Executable(build), StringComparison.OrdinalIgnoreCase))
            throw new IOException("启动路径与安装记录不一致。");
        CommunityDlssg.PrepareForLaunch(Root, start);
        return StoryTrainer.PreparePortable(root, start);
    }
}
