using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed record VodkaBuild(string Tag, string Id, string ArchiveHash, bool LegacyFrames)
{
    public string? CacheId { get; init; }
    public VodkaBuild? Rollback { get; init; }
}

internal sealed partial class VodkaRuntime
{
    internal const string Repository = "https://" + GitHubReleases.VodkaHost + "/" + GitHubReleases.Vodka;
    internal const string AssetName = "vodka-win64.zip";
    string Owner => $"GTAVI-OneClick-Play/{Name}/1";
    const string Inventory = ".oneclick-files.json";
    readonly GitHubReleases feed;
    internal string Root { get; }
    internal string Data => Path.Combine(Root, "data");
    internal string Cache => Path.Combine(Root, "cache");
    string ActivePath => Path.Combine(Root, "active.json");
    string OwnerPath => Path.Combine(Root, ".oneclick-" + Engine);
    internal bool Managed
    {
        get
        {
            if (!File.Exists(OwnerPath)) return false;
            LocalFiles.NoLinks(OwnerPath);
            return File.ReadAllText(OwnerPath) == Owner;
        }
    }
    internal VodkaRuntime(string root, GitHubReleases feed, string engine = "vodka")
    {
        _ = NameFor(engine);
        Engine = engine;
        Root = LocalFiles.BasePath(root);
        this.feed = feed;
    }

    // Both portable hosts accept only the sizes listed in their output_size
    // settings. A VODKA resolution or its ultrawide switch can be ignored there.
    static readonly string[] VodkaSizes = ["3840x2400","3840x2160","3440x1440","2560x1600","2560x1440",
        "1920x1200","1920x1080","1680x1050","1664x936","1280x800","1280x720"];
    static readonly string[] LmbSizes = ["5120x2160","3840x2160","5120x1440","3840x1600","3440x1440","2560x1600",
        "2560x1440","2560x1080","1920x1200","1920x1080","1664x936","1280x720"];
    static readonly string[] TequilaSizes = ["3840x2160","5120x1440","3440x1440","3840x1200",
        "2560x1440","1920x1080","1664x936","1280x720"];
    internal static string[] ResolutionsFor(string engine) => engine switch
    {
        "lmb" => LmbSizes, "tequila" or "emu" => TequilaSizes, "vodka" or "continued" or "anachronic" => VodkaSizes,
        "reborn" => RebornSizes, "clancy" => ClancySizes,
        _ => throw new ArgumentOutOfRangeException(nameof(engine))
    };
    internal static bool SupportsResolution(string engine, string? value) =>
        value == "auto" || ((engine is "vodka" or "continued" or "reborn") && value == "ultrawide") || ResolutionsFor(engine).Contains(value);
    // VODKA accepts at most three generated frames per rendered frame.
    internal static readonly string[] DlssModes = ["2x", "3x", "4x"];
    internal static bool ValidTag(string? tag) => tag != null &&
        Regex.IsMatch(tag, @"\Av(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z");
    internal async Task<GitHubAsset> Latest(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (IsLocalOnly(Engine)) throw new InvalidOperationException($"{Name} 原仓库已迁移。已安装的版本仍可使用，重新安装请导入 {Baseline(Engine)!.Name}。");
        if (GitHubReleases.IsHub(Source(Engine)))
        {
            var latest = await feed.HubRelease(Engine, ct).ConfigureAwait(false);
            return Offer(Engine, latest)!;
        }
        if (Engine != "vodka")
        {
            var release = await feed.Find(Source(Engine), false, ValidTag,
                (tag, name) => ValidTag(tag) && name == Package(Engine, tag), ct).ConfigureAwait(false);
            return Offer(Engine, release)!;
        }
        var offer = await feed.Find(GitHubReleases.Vodka, false, ValidTag,
            (tag, name) => ValidTag(tag) && name == AssetName, ct).ConfigureAwait(false);
        CheckBundledArchive(offer);
        return offer;
    }

    static void CheckBundledArchive(GitHubAsset offer)
    {
        if (Releases.BundledVodka is {} pin && ReleaseInfo.CompareVersions(offer.Tag, pin.Tag) == 0 &&
            !Releases.IsBundledVodka(offer))
            throw new InvalidDataException("VODKA 同版本文件与内置包的大小或校验值不一致，已停止更新。");
    }

    internal static GitHubAsset? PreferredOffer(GitHubAsset? online)
    {
        var pin = Releases.BundledVodka;
        if (pin == null) return online;
        if (online == null || ReleaseInfo.CompareVersions(online.Tag, pin.Tag) <= 0) return pin;
        return online;
    }

    internal static bool DifferentArchive(VodkaBuild current, GitHubAsset offer) =>
        ReleaseInfo.CompareVersions(current.Tag, offer.Tag) == 0 &&
        !current.ArchiveHash.Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase);

    internal static GraphicsCard? Card(IReadOnlyList<GraphicsCard> cards) => cards
        .Where(c => c.Platform == GpuPlatform.Nvidia && Regex.IsMatch(c.Name, @"\bGeForce\s+RTX", RegexOptions.IgnoreCase))
        // A mixed RTX system must never enable a community provider on a 40/50 series card.
        .OrderBy(c => Hardware.NativeDlssLimit(c.Name) switch { 2 => 0, > 2 => 1, _ => 2 }).FirstOrDefault()
        ?? cards.FirstOrDefault(IsRadeon);

    // Only offer VODKA's experimental Radeon route for identifiable RDNA 2+
    // families. A generic "AMD Radeon Graphics" string is not enough.
    internal static bool IsRadeon(GraphicsCard card) => card.Platform == GpuPlatform.Amd &&
        Regex.IsMatch(card.Name, @"\bRadeon\s+(?:(?:RX\s*|Pro\s+W)[679]\d{3}|(?:6[68]0|7[468]0|8[189]0)M)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static string? Unsupported(GraphicsCard? card, string engine = "vodka") =>
        engine == "anachronic" && card?.Platform != GpuPlatform.Nvidia ? "Anachronic 仅支持 GeForce RTX，请选择其他引擎。" :
        card == null || (card.Platform == GpuPlatform.Amd ? !IsRadeon(card) : !Hardware.SupportsDlss(card.Name))
            ? "此引擎需要 GeForce RTX 或可识别的 RDNA 2 及更新 Radeon（实验性）。也可选择 LarpCity。" :
        !Environment.Is64BitProcess || !Avx2.IsSupported || !Bmi1.IsSupported || !Bmi2.IsSupported || !Fma.IsSupported || !Lzcnt.IsSupported
            ? "此引擎需要 Windows x64 和支持 x86-64-v3 的处理器。" : null;

    internal static bool SupportsTrainer(VodkaBuild build, string engine = "vodka") =>
        ValidTag(build.Tag) && ReleaseInfo.CompareVersions(build.Tag, engine == "emu" ? "v0.0.4" : "v0.7.1") >= 0;

    // 0.7.7 introduced per-profile digests. Only reuse within a verified
    // family so a future version or a replaced archive gets a clean cache.
    static int? CacheFamily(string tag, string sha256)
    {
        string? expected = tag switch
        {
            "v0.7.2" => "1409b689d96a380bb0b36298226e581eb538212732ccae8a753325f211e23760",
            "v0.7.3" => "6fc2091e7f894448ae57934873c2848472aa63996b9678ff5eb25769fbb61047",
            "v0.7.4" => "68840b0ab0dfd82e68d96279dc5f6e663bf672932fbd152afbe37ad07d847e4b",
            "v0.7.5" => "7470b853d01d175240aa90221274b3f174489d6c28a905cfe10da053b3536607",
            "v0.7.6" => "7424562edf1573cb1d5254295c37c36cba9babbf3b1a753a00c5515a9a706b72",
            "v0.7.7" => "33adef9bf127396137a40876e6ff0eae59da65ca95745c61224234db10961971",
            "v0.8.0" => "a5aff08c3e97dff451f5f7031378986ee25431abc7934e6fcfe13f7d9730c907",
            "v0.8.1" => "e12bd35aa927ef22825e6ae130b85f83de66baf06bf6e869c755f0d3662de040",
            "v0.9.0" => "c748557fd805ee45d5ee331cae6b08790b490f0882333018be9ce4759eaa437e",
            "v0.9.1" => "4d03d6493c246b33a69490f38fe852b56cd525ea1ff137b9d4b28b870410e068",
            "v0.9.2" => "8661734d7297ecf32f295c882f81f193d0ed5b208aa2a840608133d46a92fb3c",
            _ => null
        };
        if (expected == null || !expected.Equals(sha256, StringComparison.OrdinalIgnoreCase)) return null;
        return ReleaseInfo.CompareVersions(tag, "v0.7.7") < 0 ? 1 : 2;
    }

    internal static bool ReusesShaderCache(VodkaBuild? previous, GitHubAsset next) =>
        previous != null && next is { Preview: false, Name: AssetName } &&
        CacheFamily(previous.Tag, previous.ArchiveHash) is {} family && CacheFamily(next.Tag, next.Sha256) == family &&
        ReleaseInfo.CompareVersions(next.Tag, previous.Tag) > 0;

    internal static string FrameMode(string? mode, GraphicsCard card)
    {
        if (card.Platform == GpuPlatform.Amd) return mode == "fsr2" ? mode : "off";
        if (mode is null || (mode != "fsr2" && !DlssModes.Any(m => mode == "native" + m[0] || mode == "community" + m[0]))) return "off";
        int native = Hardware.NativeDlssLimit(card.Name);
        if (native > 0 && (mode.StartsWith("native") || mode.StartsWith("community") || mode == "fsr2"))
            return "native" + Math.Clamp(mode[^1] - '0', 2, Math.Min(native, 4));
        if (mode == "fsr2") return mode;
        if (mode.StartsWith("community", StringComparison.Ordinal) && Hardware.SupportsCommunityDlssFg(card.Name)) return mode;
        return "off";
    }
    // These two engines resolve their own frame generation provider at launch.
    // Their installation, including Anachronic's Get Ready output, is GPU-independent.
    bool ExternalFrameProvider => Engine is "anachronic" or "clancy";
    internal string? FrameIssue(VodkaBuild build, string mode) =>
        !ExternalFrameProvider && !build.LegacyFrames && mode.StartsWith("community", StringComparison.Ordinal)
            ? "缺少社区插帧组件。可改用 FSR 2× 或关闭插帧。" : null;

    internal static bool Overlap(string a, string b)
    {
        string left = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)) + Path.DirectorySeparatorChar;
        string right = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)) + Path.DirectorySeparatorChar;
        return left.StartsWith(right, StringComparison.OrdinalIgnoreCase) || right.StartsWith(left, StringComparison.OrdinalIgnoreCase);
    }
    internal void ValidateLocation(string larp, string game)
    {
        LocalFiles.NoLinks(Root);
        if (new[] { larp, game }.Any(path => !string.IsNullOrWhiteSpace(path) && Overlap(Root, path)))
            throw new IOException($"请选择独立的 {Name} 目录，与游戏本体及 LARP 目录分开放置。");
        if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any() && !Managed)
            throw new IOException($"此目录已有其他文件。请选择空目录或由本启动器部署的 {Name} 目录。");
    }
    internal string BuildPath(VodkaBuild build)
    {
        if (!ValidTag(build.Tag) || !Guid.TryParseExact(build.Id, "N", out _) || !GitHubReleases.ValidHash(build.ArchiveHash))
            throw new InvalidDataException($"{Name} 安装记录异常。");
        return LocalFiles.Inside(Root, "builds/" + build.Id);
    }
    internal VodkaBuild? Installed()
    {
        if (!File.Exists(ActivePath)) return null;
        LocalFiles.NoLinks(ActivePath);
        if (!Managed) throw new IOException($"无法识别 {Name} 安装目录。");
        var build = LocalFiles.Read<VodkaBuild>(ActivePath);
        LocalFiles.NoLinks(BuildPath(build));
        LocalFiles.NoLinks(CacheFor(build));
        return build;
    }
    internal VodkaBuild? ReadInstalled(out bool damaged)
    {
        damaged = false;
        try { return Installed(); }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
        {
            damaged = true;
            return null;
        }
    }
    static string[] CoreFiles(string engine) => engine == "reborn" ?
        [RunnerFor(engine), @"scripts\get-runtimes.ps1", "xinput1_4.dll", "vise_core.dll", "vise.ini", @"plugins\reborn-settings.asi"] :
        [RunnerFor(engine), @"scripts\get-runtimes.ps1"];
    static readonly string[] RuntimeFiles = [@"D3D12\D3D12Core.dll", @"dlss\nvngx_dlss.dll",
        @"fsr\amd_fidelityfx_loader_dx12.dll", @"fsr\amd_fidelityfx_upscaler_dx12.dll", @"fsr\amd_fidelityfx_framegeneration_dx12.dll",
        @"streamline\sl.interposer.dll", @"streamline\sl.common.dll", @"streamline\sl.dlss_g.dll", @"streamline\sl.reflex.dll",
        @"streamline\sl.pcl.dll", @"streamline\nvngx_dlssg.dll", "SDL3.dll"];
    const string LegacyLibrary = @"mfg\MFGUnlocker.dll";
    static readonly string[] RuntimeLicenses = ["sdl3-license.txt", @"D3D12\LICENSE.txt", @"D3D12\LICENSE-CODE.txt",
        @"dlss\LICENSE.txt", @"fsr\LICENSE.md", @"streamline\license.txt", @"streamline\3rd-party-licenses.md",
        @"streamline\nvngx_dlss.license.txt", @"streamline\reflex.license.txt"];
    const string MfgMenu = "RTX40MFG-UI.ini";
    const string MfgLayout = "RTX40MFG-UI-layout.ini";
    static readonly string[] UserSettings = [@"ultrawide\uw-options.ini", MfgMenu, MfgLayout,
        @"MFG-Unlocker\" + MfgMenu, @"MFG-Unlocker\" + MfgLayout, @"bin\" + MfgMenu, @"bin\" + MfgLayout];
    static bool HasBytes(string path)
    {
        LocalFiles.NoLinks(path);
        return new FileInfo(path) is { Exists: true, Length: > 0 };
    }
    string ShaderDirectory => Engine == "clancy" ? @"bin\shader-replace" : "shader-replace";
    static bool HasShaders(string path, string folder)
    {
        string shaders = Path.Combine(path, folder);
        LocalFiles.NoLinks(shaders);
        return Directory.Exists(shaders) && Directory.EnumerateFiles(shaders, "*.dxil").Any(HasBytes);
    }
    static bool HasCore(string path, string engine) =>
        CoreFiles(engine).All(f => HasBytes(Path.Combine(path, f))) && HasShaders(path, "shader-replace");
    internal bool Ready(VodkaBuild? build)
    {
        if (build == null) return false;
        string path = BuildPath(build);
        if (Portable) return PortableFiles(build).All(f => HasBytes(Path.Combine(path, f))) &&
            (Engine != "clancy" || HasShaders(path, ShaderDirectory));
        return HasCore(path, Engine) && RuntimeFiles.All(f => HasBytes(Path.Combine(path, f))) &&
            (!build.LegacyFrames || HasBytes(Path.Combine(path, LegacyLibrary)));
    }
    bool VerifyInstalled(VodkaBuild build, CancellationToken ct)
    {
        if (!Ready(build)) return false;
        string path = BuildPath(build), manifest = Path.Combine(path, Inventory);
        LocalFiles.NoLinks(manifest);
        if (!File.Exists(manifest)) return false;
        try
        {
            var files = new Dictionary<string,string>(LocalFiles.Read<Dictionary<string,string>>(manifest), StringComparer.OrdinalIgnoreCase);
            if (Portable ? !PortableFiles(build).All(files.ContainsKey) :
                !CoreFiles(Engine).Concat(RuntimeFiles).All(files.ContainsKey) || build.LegacyFrames && !files.ContainsKey(LegacyLibrary))
                return false;
            // Keep Legacy usable even when the optional Native payload needs repair.
            if (Engine == "continued" && ReleaseInfo.CompareVersions(build.Tag, "v1.1.4") >= 0 &&
                !ContinuedNativeFiles.All(files.ContainsKey)) return false;
            if ((!Portable || Engine == "clancy") && !files.Keys.Any(f => f.EndsWith(".dxil", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(Path.GetDirectoryName(f), ShaderDirectory, StringComparison.OrdinalIgnoreCase))) return false;
            foreach (var (relative, digest) in files)
            {
                ct.ThrowIfCancellationRequested();
                if (UserSettings.Contains(relative, StringComparer.OrdinalIgnoreCase)) continue;
                string file = LocalFiles.Inside(path, relative);
                LocalFiles.NoLinks(file);
                if (!File.Exists(file) || !string.Equals(LocalFiles.Hash(file), digest, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or ArgumentException) { return false; }
    }
    internal FileStream Lock()
    {
        string path = Path.Combine(Root, ".operation");
        LocalFiles.NoLinks(path);
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException($"另一项 {Name} 操作正在进行。", ex); }
    }
    internal void RequireStopped()
    {
        string[] processes = Engine switch
        {
            "anachronic" => ["Anachronic", "shadermaker", "hustler", "texturepacker", "larp", "vodka"],
            "continued" => ["vodka-continued", "vodka-native", "shadermaker", "hustler", "larp", "packtool"],
            "lmb" => LmbProcesses,
            "reborn" => ["vodka-reborn", "vodka-reborn-launcher"],
            _ => [Path.GetFileNameWithoutExtension(Runner)]
        };
        foreach (var name in processes)
        foreach (var process in Process.GetProcessesByName(name))
        using (process)
        {
            try
            {
                if (LocalFiles.ProcessImagePath(process) is {} file && (Overlap(Path.Combine(Root, "builds"), file) ||
                    Engine == "continued" && (Overlap(Cache, file) || Overlap(CacheHome, file))))
                    throw new IOException($"请先正常退出正在运行的 {Name} 游戏。");
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
        }
    }

    internal static void Extract(string archive, string destination, CancellationToken ct, string engine = "vodka", string? tag = null)
    {
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        if (zip.Entries.Count > 16000) throw new InvalidDataException("发布包文件过多。");
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string relative = entry.FullName.Replace('\\','/');
            if (engine is "lmb" or "anachronic")
            {
                string project = engine == "lmb" ? "LarpMoreBetter" : "Anachronic";
                string prefix = $"{project}-{tag!.TrimStart('v')}/";
                if (!relative.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException($"{project} 压缩包根目录异常。");
                relative = relative[prefix.Length..];
                if (relative.Length == 0) continue;
            }
            string path = LocalFiles.Inside(destination, relative.TrimEnd('/'));
            if (((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("发布包包含链接。");
            if ((total += entry.Length) > 1024L * 1024 * 1024) throw new InvalidDataException("发布包解压后过大。");
            if (relative.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
        if ((engine is "vodka" or "continued" or "reborn") && !HasCore(destination, engine))
            throw new InvalidDataException($"{NameFor(engine)} 发布包缺少引擎、着色器或依赖清单。");
    }

    // Run the verified release's own dependency verifier in an isolated, unprivileged process.
    static async Task Dependencies(string stage, bool legacy, IProgress<WorkProgress> progress, CancellationToken ct)
    {
        string components = legacy ? "'D3D12','DLSS','FSR','SDL3','Streamline','MFG'" : "'D3D12','DLSS','FSR','SDL3','Streamline'";
        string command = "[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false); $ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; " +
            "try { & '.\\scripts\\get-runtimes.ps1' -Destination (Get-Location).Path -Components @(" + components +
            "); exit 0 } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe")) {
            WorkingDirectory = stage, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        start.Environment["PSModulePath"] = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\Modules");
        foreach (string arg in new[] { "-NoLogo","-NoProfile","-NonInteractive","-OutputFormat","Text","-ExecutionPolicy","Bypass","-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(command)) }) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new IOException("无法启动 VODKA 依赖校验。");
        var errors = child.StandardError.ReadToEndAsync();
        var output = Task.Run(async () => {
            while (await child.StandardOutput.ReadLineAsync().ConfigureAwait(false) is {} line)
                if (line.StartsWith("Downloading ") || line.Contains("already verified"))
                    progress.Report(new("VODKA 运行库 · " + line));
        });
        using var cancel = ct.Register(() => { try { if (!child.HasExited) child.Kill(true); } catch (InvalidOperationException) { } });
        await child.WaitForExitAsync().ConfigureAwait(false);
        await output.ConfigureAwait(false);
        string detail = (await errors.ConfigureAwait(false)).Trim();
        ct.ThrowIfCancellationRequested();
        if (child.ExitCode != 0) throw new IOException("VODKA 运行库下载或校验失败。" + detail[..Math.Min(detail.Length, 600)]);
    }

    internal async Task<GitHubAsset?> Install(GitHubAsset? offer, string larp, string game, GraphicsCard card,
        IProgress<WorkProgress> progress, CancellationToken ct, string? localArchive = null, bool autoClean = true,
        string? adjacentArchive = null)
    {
        if (Unsupported(card, Engine) is {} error) throw new IOException(error);
        ct.ThrowIfCancellationRequested();
        if (offer != null && (offer.Preview || !ValidTag(offer.Tag) || offer.Name != Package(Engine, offer.Tag) || !GitHubReleases.ValidHash(offer.Sha256)))
            throw new InvalidDataException($"无效的 {Name} 正式版。");
        if (Engine == "vodka" && offer != null) CheckBundledArchive(offer);
        bool oldLmb = Engine == "lmb" && offer == LmbPortable;
        if (oldLmb && localArchive == null)
            localArchive = adjacentArchive ?? throw new IOException($"请导入原始的 {LmbPortable.Name} 以修复便携版。");
        if (localArchive != null && (offer == null || !MatchesArchive(localArchive, offer)))
            throw new InvalidDataException($"本地 ZIP 与所选 {Name} 官方版本的大小或 SHA-256 不一致。");
        if (Engine != "vodka" && !oldLmb && offer != null && Offer(Engine, offer) != offer) throw new InvalidDataException($"{Name} {offer.Tag} 与当前便携安装方式不兼容。");
        ValidateLocation(larp, game);
        Directory.CreateDirectory(Root);
        if (!File.Exists(OwnerPath)) LocalFiles.Text(OwnerPath, Owner);
        using var guard = Lock();
        RequireStopped();
        var old = ReadInstalled(out _);
        bool legacy = Engine == "lmb" || (Engine == "clancy" || UsesVodkaKeys(Engine)) && Hardware.SupportsCommunityDlssFg(card.Name);
        bool Compatible(VodkaBuild candidate) => ExternalFrameProvider || candidate.LegacyFrames == legacy;
        if (old != null && Compatible(old) && (offer == null || old.Tag == offer.Tag &&
            string.Equals(old.ArchiveHash, offer.Sha256, StringComparison.OrdinalIgnoreCase)))
        {
            progress.Report(new($"正在按安装清单校验 {Name} 本地运行文件…"));
            if (VerifyInstalled(old, ct)) return offer;
        }
        if (offer == null)
        {
            var pin = Baseline(Engine);
            if (IsLocalOnly(Engine)) throw new IOException($"{Name} 原下载已下架。请导入 {pin!.Name} 以部署或修复。");
            if (pin != null && (old == null || ReleaseInfo.CompareVersions(old.Tag, pin.Tag) <= 0 && !DifferentArchive(old, pin)))
                offer = pin;
            else
            {
                progress.Report(new($"正在获取 {Name} 官方稳定版以补齐运行文件…"));
                offer = await Latest(ct).ConfigureAwait(false);
            }
        }
        if (old != null && ReleaseInfo.CompareVersions(old.Tag, offer.Tag) > 0) throw new IOException($"已安装更新的 {Name}。");
        if (old != null && DifferentArchive(old, offer))
            throw new IOException($"{Name} 同版本安装包的校验值发生变化，已保留本机版本。");
        bool upgrading = old != null && old.Tag != offer.Tag;
        void Activate(VodkaBuild next)
        {
            ct.ThrowIfCancellationRequested();
            RequireStopped();
            if (old != null)
            {
                VodkaBindings.PreserveRunnerKeysLocked(this, old);
                foreach (string settings in UserSettings)
                {
                    string source = Path.Combine(BuildPath(old), settings);
                    LocalFiles.NoLinks(source);
                    if (File.Exists(source)) LocalFiles.CopyAtomic(source, Path.Combine(BuildPath(next), settings));
                }
            }
            if (upgrading) MarkCache(old!);
            MarkCache(next);
            ct.ThrowIfCancellationRequested();
            LocalFiles.Save(ActivePath, next);
        }
        void Reactivate(VodkaBuild target)
        {
            Activate(target with { Rollback = old! with { Rollback = null } });
            if (autoClean) CleanAfterActivation(progress, ct);
        }
        // After a rollback, Update may request the exact build already on disk.
        // Its generated files and cache belong to that build, not to a fresh ID.
        VodkaBuild? repairTarget = upgrading ? null : old;
        if (upgrading && old!.Rollback is { Rollback: null } saved && saved.Tag == offer.Tag &&
            !string.Equals(saved.Id, old.Id, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(saved.ArchiveHash, offer.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"{Name} 同版本安装包的校验值发生变化，已保留本机版本。");
            if (Compatible(saved))
            {
                LocalFiles.NoLinks(BuildPath(saved));
                LocalFiles.NoLinks(CacheFor(saved));
                progress.Report(new($"正在核对本机保留的 {Name} {saved.Tag} 运行文件…"));
                if (VerifyInstalled(saved, ct))
                {
                    Reactivate(saved);
                    return offer;
                }
                repairTarget = saved;
            }
        }
        if (localArchive == null && adjacentArchive != null)
        {
            try
            {
                if (MatchesArchive(adjacentArchive, offer)) localArchive = adjacentArchive;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { /* An unavailable optional package must not block the selected online version. */ }
            if (localArchive == null && !IsLocalOnly(Engine))
                progress.Report(new($"未找到匹配 {Name} {offer.Tag} 的本地包，将下载所选版本。"));
        }
        if (IsLocalOnly(Engine) && localArchive == null)
            throw new IOException($"{Name} 原下载已下架。请导入 {Baseline(Engine)!.Name} 以部署或修复。");
        var previous = old == null ? null : Previous(old);
        var build = new VodkaBuild(offer.Tag, Guid.NewGuid().ToString("N"), offer.Sha256, legacy)
        {
            CacheId = repairTarget != null ? repairTarget.CacheId :
                upgrading && !ReusesShaderCache(old, offer) ? Guid.NewGuid().ToString("N") : old?.CacheId,
            Rollback = upgrading ? old! with { Rollback = null } : previous
        };
        string stage = BuildPath(build);
        string archive = stage + ".zip";
        LocalFiles.NoLinks(stage);
        Directory.CreateDirectory(stage);
        bool activated = false;
        try
        {
            if (localArchive != null)
            {
                File.Copy(localArchive, archive);
                if (!string.Equals(LocalFiles.Hash(archive), offer.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"复制过程中本地 {Name} 安装包发生了变化。");
                progress.Report(new($"已校验本地 {Name} {offer.Tag}。"));
            }
            else if (Engine == "vodka" && await Releases.CopyBundledVodka(offer, archive, ct).ConfigureAwait(false))
                progress.Report(new($"已校验内置 {Name} {offer.Tag}。"));
            else
                await feed.Download(Source(Engine), offer, archive, progress, ct).ConfigureAwait(false);
            progress.Report(new($"正在解压 {Name}，并核验厂商运行库…"));
            await Task.Run(() => Extract(archive, stage, ct, Engine, offer.Tag), ct).ConfigureAwait(false);
            if (Engine is "tequila" or "emu") await InstallModels(stage, ct).ConfigureAwait(false);
            if (Engine == "clancy") await InstallClancy(stage, ct).ConfigureAwait(false);
            if (Engine == "continued") await InstallContinued(stage, old, larp, legacy, progress, ct).ConfigureAwait(false);
            if (Engine == "reborn") await InstallReborn(stage, old, larp, legacy, progress, ct).ConfigureAwait(false);
            if (Engine == "vodka")
            {
                if (old != null) SeedVerifiedDependencies(BuildPath(old), stage, build.LegacyFrames, ct);
                await Dependencies(stage, build.LegacyFrames, progress, ct).ConfigureAwait(false);
            }
            if (!Ready(build)) throw new InvalidDataException($"{Name} 运行文件不完整。");
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                files.Add(Path.GetRelativePath(stage, file), LocalFiles.Hash(file));
            }
            LocalFiles.Save(Path.Combine(stage, Inventory), files);
            if (repairTarget != null && (Engine == "anachronic" || NativeSetup(Engine, repairTarget.Tag)))
            {
                // A new build directory would strand locally prepared assets (up to
                // tens of GB). A same-release repair can only restore the exact
                // files in the verified ZIP. The worker still cleans its stage.
                ct.ThrowIfCancellationRequested();
                RequireStopped();
                var installed = BuildPath(repairTarget);
                foreach (var (relative, digest) in files)
                {
                    ct.ThrowIfCancellationRequested();
                    var destination = LocalFiles.Inside(installed, relative);
                    LocalFiles.NoLinks(destination);
                    if (File.Exists(destination) && LocalFiles.Hash(destination) == digest) continue;
                    LocalFiles.CopyAtomic(LocalFiles.Inside(stage, relative), destination);
                }
                LocalFiles.Save(Path.Combine(installed, Inventory), files);
                if (!VerifyInstalled(repairTarget, ct)) throw new IOException($"{Name} 运行文件未通过修复后的校验。");
                if (upgrading) Reactivate(repairTarget);
                return offer;
            }
            Activate(build);
            activated = true;
            var retired = upgrading ? previous : old;
            if (retired != null && retired.Id != build.Id && retired.Id != build.Rollback?.Id) Retire(BuildPath(retired));
            if (autoClean) CleanAfterActivation(progress, ct);
        }
        finally
        {
            if (File.Exists(archive)) File.Delete(archive);
            if (!activated && Directory.Exists(stage)) Directory.Delete(stage, true);
        }
        return offer;
    }
    static void SeedVerifiedDependencies(string old, string stage, bool legacy, CancellationToken ct)
    {
        string inventory = Path.Combine(old, Inventory);
        string script = Path.Combine("scripts", "get-runtimes.ps1");
        LocalFiles.NoLinks(inventory);
        LocalFiles.NoLinks(Path.Combine(old, script));
        if (!File.Exists(inventory) || !File.Exists(Path.Combine(old, script))) return;
        var previousVerifier = LocalFiles.Hash(Path.Combine(old, script));
        var nextVerifier = LocalFiles.Hash(Path.Combine(stage, script));
        // 0.7.1 changed argument handling and 0.7.5 added optional Late Warp.
        // The components we request have the same pins. The destination script
        // checks every staged dependency again before activation.
        const string early = "8e44dc51ab7df96418235f0c9cdd56697036c687e870ad997c33f4997136d9cb";
        const string standard = "e66ce7a7b1cb8355d909d739f9b1f049ca7a0e3a6c9eafd31247703c2af6647b";
        const string lateWarp = "ba11ad8e0df025809f53a8430f3a46ba0d16d83bb72892432857b888b22389d2";
        if (previousVerifier != nextVerifier &&
            !(previousVerifier is early or standard && nextVerifier is standard or lateWarp)) return;
        Dictionary<string,string> files;
        try { files = LocalFiles.Read<Dictionary<string,string>>(inventory); }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException) { return; }
        // A damaged inventory must not break repair or seed unexpected files into the new build.
        foreach (string relative in RuntimeFiles.Concat(RuntimeLicenses).Append(LegacyLibrary))
        {
            ct.ThrowIfCancellationRequested();
            if ((relative == LegacyLibrary && !legacy) || !files.TryGetValue(relative, out string? hash) ||
                !GitHubReleases.ValidHash(hash)) continue;
            string from = LocalFiles.Inside(old, relative), to = LocalFiles.Inside(stage, relative);
            LocalFiles.NoLinks(from);
            if (!File.Exists(to) && File.Exists(from) && LocalFiles.Hash(from) == hash) LocalFiles.CopyAtomic(from, to);
        }
    }
    static void Retire(string path)
    {
        // Only remove the files we installed, and only while their contents still match.
        try
        {
            string manifest = Path.Combine(path, Inventory);
            LocalFiles.NoLinks(manifest);
            if (!File.Exists(manifest)) return;
            var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (relative, hash) in LocalFiles.Read<Dictionary<string,string>>(manifest))
            {
                string file = LocalFiles.Inside(path, relative);
                LocalFiles.NoLinks(file);
                if (File.Exists(file) && LocalFiles.Hash(file) == hash) File.Delete(file);
                for (string? dir = Path.GetDirectoryName(file); dir != path && dir != null; dir = Path.GetDirectoryName(dir)) parents.Add(dir);
            }
            File.Delete(manifest);
            foreach (string dir in parents.OrderByDescending(d => d.Length).Append(path))
                if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
    }

    // Run under the installation lock. A saved fixed/dynamic plug-in preset
    // wins even over its environment multiplier. Route this child to a private
    // follow-game profile so VODKA can still step down on unsupported hardware.
    internal static string? PrepareCommunityFrames(ProcessStartInfo start, string? trainerKey = null,
        IReadOnlySet<string>? hookKeys = null)
    {
        var env = start.Environment;
        if (!env.ContainsKey("LARP_MFG_UNLOCKER")) return null;
        int multiplier = env["LARP_FRAME_GENERATION"] switch
        {
            "2x" => 2, "3x" => 3, "4x" => 4,
            _ => throw new InvalidDataException("VODKA 社区插帧倍率无效。")
        };
        string profile = Path.Combine(start.WorkingDirectory, ".oneclick-mfg.json");
        LocalFiles.NoLinks(profile);
        var config = System.Text.Json.JsonSerializer.Serialize(new { followGame = true, mode = "follow", multiplier });
        if (!File.Exists(profile) || new FileInfo(profile).Length != config.Length || File.ReadAllText(profile) != config)
            LocalFiles.Text(profile, config);
        env["RTX_MFG_CONFIG_PATH"] = profile;
        env.Remove("RTX_MFG_ACTIVE_MULTIPLIER");
        // The private JSON follows the working directory, but the overlay looks
        // beside the rendering EXE. The Native supervisor has no overlay itself.
        string runner = Path.GetFileName(start.FileName);
        if (runner.Equals(Path.GetFileName(ContinuedNativeRunner), StringComparison.OrdinalIgnoreCase)) return null;
        string folder = Path.GetDirectoryName(start.FileName) is { Length: > 0 } bin ? bin : start.WorkingDirectory;
        return PrepareMfgMenu(folder, trainerKey, runner.Equals(RunnerFor("continued"), StringComparison.OrdinalIgnoreCase), hookKeys);
    }

    static bool KeepMfgKey(string value, string? trainerKey, IReadOnlySet<string>? hookKeys)
    {
        bool hex = value.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        var style = hex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer;
        if (!int.TryParse(value.AsSpan(hex ? 2 : 0), style, System.Globalization.CultureInfo.InvariantCulture, out int key) ||
            key is <= 0 or > 255 or 8) return false;
        return !TrainerMenuKey.MatchesVirtualKey(trainerKey, key) &&
            !(hookKeys?.Any(name => TrainerMenuKey.MatchesVirtualKey(name, key)) ?? (trainerKey != null && key == 0x2D));
    }

    // The first-run panel reads its own INI beside the game runner, which
    // can differ from the working directory when a renderer is prepared.
    static string? PrepareMfgMenu(string folder, string? trainerKey, bool useModFolder, IReadOnlySet<string>? hookKeys)
    {
        string file = Path.Combine(folder, MfgMenu);
        LocalFiles.NoLinks(file);
        // MFG 1.8 imports any old root INI over the live one and removes the old file.
        // Don't recreate that import file once the user's menu has been migrated.
        if (useModFolder && !File.Exists(file))
        {
            file = Path.Combine(folder, "MFG-Unlocker", MfgMenu);
            LocalFiles.NoLinks(file);
        }
        try
        {
            string prior = "";
            Encoding encoding = new UTF8Encoding(false, true);
            if (File.Exists(file))
            {
                using var reader = new StreamReader(file, encoding);
                prior = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
                if (prior.Contains('\0') || prior.Contains('\uFFFD')) throw new InvalidDataException("文件编码无法识别。");
            }
            // Win32's profile reader treats a UTF-8 BOM as part of the first
            // heading. Transcode marked Unicode files to its UTF-16LE format.
            bool transcode = encoding.GetPreamble().Length != 0 && encoding.CodePage != Encoding.Unicode.CodePage;
            if (transcode) encoding = Encoding.Unicode;
            // Insert, Scroll Lock, Pause, End, Page Down. The menu and the two
            // configurable ViceHook actions can reserve three of these keys.
            bool Available(string key) => KeepMfgKey(key, trainerKey, hookKeys);
            string toggle = new[] { "45", "145", "19", "35", "34" }.First(Available);
            string updated = IniFile.UpdateWindowsProfile(prior, "Overlay", new(StringComparer.OrdinalIgnoreCase)
            {
                ["FirstLaunchMenuShown"] = "1", ["ToggleKey"] = toggle
            }, (key, value) => key.Equals("FirstLaunchMenuShown", StringComparison.OrdinalIgnoreCase)
                ? value == "1"
                : Available(value));
            if (updated == prior && !transcode) return null;
            LocalFiles.AtomicWrite(file, output =>
            {
                output.Write(encoding.GetPreamble());
                output.Write(encoding.GetBytes(updated));
            });
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return "未能保存 MFG 菜单偏好，保留原文件。首次启动时可能显示设置面板。" + ex.Message;
        }
    }

    internal static string? FrameNotice(string line)
    {
        if (line.Contains("MFG Unlocker: could not load") || line.Contains("MFG Unlocker: could not resolve") ||
            line.Contains("Streamline: not set up"))
            return "VODKA 未能加载社区插帧所需的组件，详细原因见上一行。";
        // 'on' means requested. Menus and loading screens may have no motion
        // vectors. Only report a multiplier after Streamline observes it.
        if (!line.Contains("DLSS frame generation: running", StringComparison.Ordinal)) return null;
        string plain = Regex.Replace(line, @"\x1B\[[0-9;]*m", "");
        if (!Regex.IsMatch(plain, @"\bstatus=0x0\b")) return null;
        var match = Regex.Match(plain, @"\bpresented_each=([2-4])\b");
        return match.Success ? $"VODKA 的 Streamline 已报告 {match.Groups[1].Value}× 插帧。" : null;
    }

    internal ProcessStartInfo Command(VodkaBuild build, string game, string console, string resolution, string frames, GraphicsCard card,
        string input = "auto", string monitor = "off", string fps = "default", string budget = "default", string prompts = "auto",
        bool lazyPipelines = false, bool nativeRenderer = false)
    {
        // Resolve a relative game-dir.txt in the same directory as the launcher's
        // existence check. The child runs in its own versioned build directory.
        game = Path.GetFullPath(game);
        string path = BuildPath(build);
        var start = new ProcessStartInfo(Executable(build)) { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true };
        var env = start.Environment;
        foreach (string key in env.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToArray()) env.Remove(key);
        if (input is not ("mnk" or "auto" or "pad") || !Picture.ValidStreamBudget(budget) ||
            (fps != "default" && fps != "20" && !FrameRates.Valid(fps)))
            throw new InvalidDataException($"{Name} 启动选项无效。");
        env["LARP_LOG"] = "warn,vodka::mods=info,larp_hle::modules::gameinput::mnk=info,larp_gpu::pipeline::make=info,larp_gpu::host=info,larp_gpu::slfg=info,larp_gpu::dlss=info";
        if (lazyPipelines && Engine is ("vodka" or "continued" or "reborn")) env["LARP_LAZY_PIPELINES"] = "1";
        if (lazyPipelines && Engine == "lmb") env["LARP_PREWARM_TIER"] = "off";
        env["LARP_MNK"] = input == "pad" ? "0" : "1";
        // Native cursor hand-off leaves the pointer available for F6 and menus.
        env["LARP_HIDE_PAD_CURSOR"] = "1";
        env["LARP_PROMPTS"] = Game.PromptStyle(input, prompts);
        env["LARP_PERF_OVERLAY"] = PerformanceMode.NativePanel(monitor);
        if (fps != "default") env["LARP_FRAME_RATE"] = fps;
        env["LARP_GAME_DIR"] = game;
        env["LARP_DATA_DIR"] = Data;
        env["LARP_CACHE_DIR"] = CacheFor(build);
        env["LARP_MNK_BINDINGS"] = VodkaBindings.PathFor(this, false);
        env["LARP_SHADER_REPLACE"] = Path.Combine(path, "shader-replace");
        env["LARP_FSR_PATH"] = Path.Combine(path, "fsr");
        if (card.Platform == GpuPlatform.Nvidia)
        {
            env["LARP_DLSS_PATH"] = Path.Combine(path, "dlss");
            env["LARP_STREAMLINE_DIR"] = Path.Combine(path, "streamline");
        }
        else
        {
            if (!IsRadeon(card) || Engine == "vodka" && ReleaseInfo.CompareVersions(build.Tag, "v0.7.1") < 0)
                throw new IOException("Radeon 的实验性支持需要 VODKA v0.7.1 或更新版本。");
            env["LARP_FRAME_GENERATOR"] = "fsr";
            env["LARP_REFLEX"] = "off";
            env["LARP_UPSCALER"] = VodkaProfile.Values(Root).GetValueOrDefault("upscaler") == "off" ? "off" : "fsr";
        }
        if (!Portable && resolution == "ultrawide") env["LARP_ULTRAWIDE"] = "1";
        else if (ResolutionsFor(Engine).Contains(resolution)) env["LARP_RESOLUTION"] = resolution;
        string mode = FrameMode(frames, card);
        if (FrameIssue(build, mode) is {} issue) throw new IOException(issue);
        env["LARP_FRAME_GENERATION"] = mode == "off" ? "off" : mode[^1] + "x";
        if (mode != "off")
        {
            env["LARP_FRAME_GENERATOR"] = mode == "fsr2" ? "fsr" : "dlss";
            var picture = VodkaProfile.Values(Root);
            (env["LARP_UPSCALER"], env["LARP_REFLEX"]) = VodkaProfile.FrameInputs(card.Platform,
                picture.GetValueOrDefault("upscaler"), picture.GetValueOrDefault("reflex"));
        }
        if (mode.StartsWith("community", StringComparison.Ordinal))
        {
            env["LARP_MFG_UNLOCKER"] = Path.Combine(path, LegacyLibrary);
            env["LARP_LOG"] += ",larp_gpu::dlssfg=info,larp_gpu::streamline=info";
        }
        foreach (string arg in new[] { "run", Path.Combine(game, LocalFiles.GameExe), "--execute", "--console", console == "series-x" ? "series-x" : "series-s" })
            start.ArgumentList.Add(arg);
        if (budget != "default") { start.ArgumentList.Add("--stream-budget"); start.ArgumentList.Add(budget); }
        if (Engine == "continued") ConfigureContinued(start, build, input, card, nativeRenderer, game, console, budget);
        if (Engine == "reborn") ConfigureReborn(start);
        if (Portable) ConfigurePortable(start, build, input, card);
        return start;
    }
}
