using System.Diagnostics;
using System.IO.Compression;

namespace LarpManager;

// These projects use the same run/--execute contract as VODKA, but publish
// self-contained ZIPs. Never run an installer or a script from a portable ZIP.
internal sealed partial class VodkaRuntime
{
    internal string Engine { get; }
    internal static bool UsesVodkaKeys(string? engine) => engine is "vodka" or "continued" or "reborn" or "anachronic";
    internal bool UsesControlsIni => !UsesVodkaKeys(Engine);
    internal static bool IsPortable(string? engine) => engine is "lmb" or "tequila" or "emu" or "clancy" or "anachronic";
    internal static bool IsLocalOnly(string engine) => engine is "tequila" or "emu";
    internal static bool IsAlternate(string? engine) => UsesVodkaKeys(engine) || IsPortable(engine);
    internal static bool IsWorker(string arg) => arg.StartsWith("--run-", StringComparison.Ordinal) && IsAlternate(arg[6..]);
    internal static bool SupportsLazy(string engine) => engine is "vodka" or "continued" or "reborn" or "lmb";
    internal bool Portable => IsPortable(Engine);
    internal static string NameFor(string engine) => engine switch
    {
        "lmb" => "LMB", "tequila" => "TEQUILA", "emu" => "EMU-XBOX", "vodka" => "VODKA",
        "continued" => "Vodka Continued", "anachronic" => "Anachronic", "clancy" => "Clancy",
        "reborn" => "Vodka Reborn",
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    internal string Name => NameFor(Engine);
    internal static string Source(string engine) => engine switch
    {
        "lmb" => "larp-more-better/larp-more-better",
        "tequila" => "neon-agi/tequila",
        "emu" => "neon-agi/emu-xbox",
        "vodka" => GitHubReleases.Vodka,
        "continued" => GitHubReleases.Continued,
        "reborn" => GitHubReleases.Reborn,
        "anachronic" => GitHubReleases.Anachronic,
        "clancy" => "ka1qux/clancy-larp",
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    internal static string Project(string engine) => engine == "vodka" ? Repository :
        (GitHubReleases.IsHub(Source(engine)) ? GitHubReleases.Hub : "https://github.com") + "/" + Source(engine);
    internal static string Package(string engine, string tag) => engine switch
    {
        "lmb" => $"LarpMoreBetter-{tag.TrimStart('v')}.zip",
        "tequila" => $"TEQUILA-{tag}-portable-windows-x64.zip",
        "emu" => $"EMU-XBOX-{tag}-portable-windows-x64.zip",
        "vodka" => AssetName,
        "continued" => "vodka-continued-win64.zip",
        "reborn" => "vodka-reborn-win64.zip",
        "anachronic" => $"Anachronic-{tag.TrimStart('v')}.zip",
        "clancy" => $"Clancy-{tag.TrimStart('v')}.zip",
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };

    // Manual repair of the last portable LMB only. Never choose this for
    // automatic installs or fall back to a network download of this version.
    internal static readonly GitHubAsset LmbPortable = new("v0.8.1", false, new(2026,12,21,8,28,33,TimeSpan.Zero),
        Package("lmb", "v0.8.1"), 0, 227701264, "4366518eda1362ad040477a591da75699098dbb70355e000490974cc29d7c724", "");

    // Fallback release metadata only. The extra packages are optional
    // downloads, not hundreds of megabytes added to every launcher update.
    internal static GitHubAsset? Baseline(string engine) => engine switch
    {
        "lmb" => new("v0.9.1", false, new(2026,12,26,16,25,13,TimeSpan.Zero), Package(engine, "v0.9.1"), 947392578, 243012536,
            "a44db6623a56bd8c9e6d87cfacc866fbc35ff859baed8e57d44129235f164867", ""),
        "tequila" => new("v3.2.1", false, new(2026,12,23,10,6,40,TimeSpan.Zero), Package(engine, "v3.2.1"), 0, 194142342,
            "9fe0a770c5ac0e96ae6939fab71ce5835578d27124476d298adb841cc861b76d", ""),
        "emu" => new("v0.0.4", false, new(2026,12,26,17,2,43,TimeSpan.Zero), Package(engine, "v0.0.4"), 0, 194712764,
            "e9c5f95f8b0acb81819ae8c64afc4bd76f580efa097ba7e42ba3bf3b3a7ba98a", ""),
        "continued" => new("v1.1.5", false, new(2026,12,30,16,30,55,TimeSpan.Zero), Package(engine, "v1.1.5"), 27995, 39556599,
            "4326affaeb2796c209f64518490b2c024860bda5dbb43def6421dcdac7e570be", ""),
        "reborn" => new("v1.1.0", false, new(2026,12,29,20,46,23,TimeSpan.Zero), Package(engine, "v1.1.0"), 967397994, 41244186,
            "37c38517c590bbff6939aca9703a5964d4cdc1cce5210b56feaa8373b0c9206d", ""),
        "anachronic" => new("v1.0.4", false, new(2026,12,30,0,54,44,TimeSpan.Zero), Package(engine, "v1.0.4"), 27268, 17996430,
            "084456e0c9d00a44196cb4b2c7ab7bc10154c56f3968f08528cf07c594ba1bd1", ""),
        "clancy" => new("v3.1.14", false, new(2026,12,30,21,56,23,TimeSpan.Zero), Package(engine, "v3.1.14"), 974295661, 51080329,
            "478b3aa74a3de2b69c93e275e373158f0116f5aa56e42e6dcabdc3d56430c63f", ""),
        "vodka" => Releases.BundledVodka,
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    // LMB 0.9 moved to a separate native setup and no longer ships bin/larp.exe.
    // The former TEQUILA repository has an unrelated tag sequence and binary layout.
    internal static bool NativeSetup(string engine, string tag) => engine == "lmb" && ReleaseInfo.CompareVersions(tag, "v0.9.0") >= 0;

    // UI hint only. Continued and Reborn use version-independent filenames.
    // The installation worker checks the bytes before preferring this over a download.
    internal static string? AdjacentArchive(string engine, GitHubAsset? offer, string? folder = null)
    {
        if (engine == "vodka" || !IsAlternate(engine) || offer == null || !ValidTag(offer.Tag) || offer.Name != Package(engine, offer.Tag)) return null;
        string path = Path.Combine(folder ?? AppContext.BaseDirectory, "optional", offer.Name);
        return File.Exists(path) ? path : null;
    }

    internal static bool MatchesArchive(string path, GitHubAsset offer) =>
        new FileInfo(path) is { Exists:true } file && file.Length == offer.Bytes &&
        string.Equals(LocalFiles.Hash(path), offer.Sha256, StringComparison.OrdinalIgnoreCase);

    internal static GitHubAsset? Offer(string engine, GitHubAsset? online)
    {
        if (engine == "vodka") return PreferredOffer(online);
        var pin = Baseline(engine)!;
        if (online == null) return pin;
        int order = ReleaseInfo.CompareVersions(online.Tag, pin.Tag);
        if (order < 0) return pin;
        if (online.Preview || !ValidTag(online.Tag) || online.Name != Package(engine, online.Tag) ||
            !GitHubReleases.ValidHash(online.Sha256) || online.Bytes <= 0 || online.Bytes > GitHubReleases.MaxAsset ||
            order == 0 && (online.Tag != pin.Tag || online.Bytes != pin.Bytes || !pin.Sha256.Equals(online.Sha256, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"{NameFor(engine)} 完整包与发布记录不匹配。");
        if (IsLocalOnly(engine)) return pin;
        return online;
    }
    static string RunnerFor(string engine) => engine switch
    {
        "lmb" or "anachronic" => @"bin\larp.exe", "tequila" => @"runner\bin\tequila.exe",
        "emu" => @"runner\bin\emu-xbox.exe", "clancy" => ClancyRunner,
        "continued" => "vodka-continued.exe", "reborn" => "vodka-reborn.exe", "vodka" => "vodka.exe",
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    string Runner => RunnerFor(Engine);
    internal string Executable(VodkaBuild build) => Path.Combine(BuildPath(build), NativeSetup(Engine, build.Tag) ? LmbNativeRunner : Runner);
    string[] PortableFiles(VodkaBuild build)
    {
        if (NativeSetup(Engine, build.Tag)) return LmbNativeFiles;
        if (Engine == "clancy") return ClancyFiles();
        if (Engine == "anachronic") return AnachronicFiles;
        string bin = Path.GetDirectoryName(Runner)!;
        return new[] { Runner, Path.Combine(bin, "SDL3.dll"), Path.Combine(bin, @"D3D12\D3D12Core.dll"),
            Path.Combine(bin, @"fsr\amd_fidelityfx_loader_dx12.dll"), Path.Combine(bin, @"fsr\amd_fidelityfx_upscaler_dx12.dll"),
            Path.Combine(bin, @"fsr\amd_fidelityfx_framegeneration_dx12.dll") }
            .Concat(Engine == "lmb" ? new[] { @"bin\streamline\nvngx_dlss.dll", @"bin\streamline\nvngx_dlssg.dll",
                @"bin\streamline\sl.interposer.dll", @"bin\streamline\sl.dlss_g.dll", @"bin\dlss\nvngx_dlssd.dll" }
                : new[] { @"runner\bin\dlss\nvngx_dlss.dll", @"runner\bin\dlss\nvngx_dlssg.dll", @"runner\bin\dlss\nvngx_dlssd.dll" })
            .ToArray();
    }

    // TEQUILA and EMU-XBOX omit NVIDIA's NGX models. Use the verified
    // redistributables already packaged in the NVIDIA LarpCity release.
    static async Task InstallModels(string stage, CancellationToken ct)
    {
        var models = Path.Combine(stage, @"runner\bin\dlss");
        var missing = new[] { "nvngx_dlss.dll", "nvngx_dlssg.dll", "nvngx_dlssd.dll" }
            .Where(model => !File.Exists(Path.Combine(models, model))).ToArray();
        if (missing.Length == 0) return;
        await using var buffer = await OpenNvidiaBundle(stage, ct).ConfigureAwait(false);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen:true);
        Directory.CreateDirectory(models);
        foreach (var model in missing)
        {
            ct.ThrowIfCancellationRequested();
            (archive.GetEntry("Larp/bin/dlss/" + model) ?? throw new InvalidDataException("缺少 " + model))
                .ExtractToFile(Path.Combine(models, model));
        }
    }

    // Verify the complete embedded archive once before returning a seekable stream.
    internal static async Task<FileStream> OpenNvidiaBundle(string stage, CancellationToken ct)
    {
        var pin = Releases.BuiltIn(GpuPlatform.Nvidia);
        if (!Releases.Packaged) throw new InvalidDataException("便携包缺少 NVIDIA 运行库，请使用完整的 Windows 发布版。");
        var buffer = new FileStream(Path.Combine(stage, ".models.zip"), FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 131072, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            await LarpRuntimeBundles.Content.CopyLarp(pin.Asset, pin.Bytes, buffer, ct).ConfigureAwait(false);
            buffer.Position = 0;
            var digest = await System.Security.Cryptography.SHA256.HashDataAsync(buffer, ct).ConfigureAwait(false);
            if (!Convert.ToHexString(digest).Equals(pin.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("内置 NVIDIA 运行库校验失败。");
            buffer.Position = 0;
            return buffer;
        }
        catch
        {
            await buffer.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Keep the canonical settings for the launcher's log. Only the child
    // receives the engine-specific variables.
    void ConfigurePortable(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card)
    {
        if (NativeSetup(Engine, build.Tag)) { ConfigureNativeLmb(start, build, input, card); return; }
        if (Engine == "clancy") { ConfigureClancy(start, build, input, card); return; }
        if (Engine == "anachronic") { ConfigureAnachronic(start, build, input, card); return; }
        var env = start.Environment;
        foreach (var key in env.Keys.Where(k => k.StartsWith("TEQUILA_", StringComparison.OrdinalIgnoreCase) ||
            Engine == "emu" && k.StartsWith("XBOX_", StringComparison.OrdinalIgnoreCase)).ToArray())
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
        if (Engine is "tequila" or "emu")
        {
            // The hardware panel and startup wait read the draw count in the game title.
            string prefix = Engine == "emu" ? "XBOX_" : "TEQUILA_";
            string module = Engine == "emu" ? "xbox" : "tequila";
            env[prefix + "CAPTION_FPS"] = "1";
            foreach (var (key, value) in env.Where(pair => pair.Key.StartsWith("LARP_", StringComparison.Ordinal)).ToArray())
                env[prefix + key[5..]] = key == "LARP_LOG" ? value?.Replace("larp", module) : value;
        }
    }

    internal string BindingsVariable => Engine switch
    {
        "clancy" => "CLANCY_CONTROLS_INI", "lmb" => "LARP_CONTROLS_INI", "tequila" => "TEQUILA_CONTROLS_INI", "emu" => "XBOX_CONTROLS_INI", _ => "LARP_MNK_BINDINGS"
    };

    internal IDisposable? PreparePortable(string root, VodkaBuild build, ProcessStartInfo start)
    {
        if (!Portable || !string.Equals(start.FileName, Executable(build), StringComparison.OrdinalIgnoreCase))
            throw new IOException("启动路径与安装记录不一致。");
        CommunityDlssg.PrepareForLaunch(Root, start);
        return SupportsTrainer(build, Engine) ? StoryTrainer.PreparePortable(root, start) : null;
    }
}
