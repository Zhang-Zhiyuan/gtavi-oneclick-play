using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed record VodkaBuild(string Tag, string Id, string ArchiveHash, bool LegacyFrames);

internal sealed class VodkaRuntime
{
    internal const string Repository = "https://github.com/skuza-oss/vodka";
    internal const string AssetName = "vodka-win64.zip";
    const string Owner = "GTAVI-OneClick-Play/VODKA/1";
    const string Inventory = ".oneclick-files.json";
    readonly GitHubReleases feed;
    internal string Root { get; }
    internal string Data => Path.Combine(Root, "data");
    internal string Cache => Path.Combine(Root, "cache");
    string ActivePath => Path.Combine(Root, "active.json");
    string OwnerPath => Path.Combine(Root, ".oneclick-vodka");
    internal bool Managed
    {
        get
        {
            if (!File.Exists(OwnerPath)) return false;
            LocalFiles.NoLinks(OwnerPath);
            return File.ReadAllText(OwnerPath) == Owner;
        }
    }
    internal VodkaRuntime(string root, GitHubReleases feed)
    {
        Root = LocalFiles.BasePath(root);
        this.feed = feed;
    }

    internal static readonly string[] Resolutions = ["3840x2400","3840x2160","2560x1600","2560x1440",
        "1920x1200","1920x1080","1680x1050","1664x936","1280x800","1280x720"];
    internal static bool ValidTag(string? tag) => tag != null && Regex.IsMatch(tag, @"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z");
    internal Task<GitHubAsset> Latest(CancellationToken ct) => feed.Find(GitHubReleases.Vodka, false, ValidTag,
        (tag, name) => ValidTag(tag) && name == AssetName, ct);

    internal static GitHubAsset? PreferredOffer(GitHubAsset? online)
    {
        var pin = Releases.BundledVodka;
        if (pin == null) return online;
        if (online == null || ReleaseInfo.CompareVersions(online.Tag, pin.Tag) < 0 || Releases.IsBundledVodka(online)) return pin;
        return online;
    }

    internal static bool DifferentArchive(VodkaBuild current, GitHubAsset offer) =>
        ReleaseInfo.CompareVersions(current.Tag, offer.Tag) == 0 &&
        !current.ArchiveHash.Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase);

    internal static GraphicsCard? Card(IReadOnlyList<GraphicsCard> cards) => cards
        .Where(c => c.Platform == GpuPlatform.Nvidia && Regex.IsMatch(c.Name, @"\bGeForce\s+RTX", RegexOptions.IgnoreCase))
        // A mixed RTX system must never enable a community provider on a 40/50 series card.
        .OrderBy(c => Hardware.NativeDlssLimit(c.Name) switch { 2 => 0, > 2 => 1, _ => 2 }).FirstOrDefault();

    internal static string? Unsupported(GraphicsCard? card) =>
        card == null ? "本启动器的 VODKA 模式适用于 GeForce RTX。Radeon 可选择 LarpCity 的 AMD 版。" :
        !Environment.Is64BitProcess || !Avx2.IsSupported || !Bmi1.IsSupported || !Bmi2.IsSupported || !Fma.IsSupported || !Lzcnt.IsSupported
            ? "VODKA 需要 Windows x64 和支持 x86-64-v3 的处理器。" : null;

    internal static string FrameMode(string? mode, GraphicsCard card)
    {
        if (mode is not ("native2" or "native3" or "native4" or "community2" or "community3" or "community4" or "fsr2")) return "off";
        int native = Hardware.NativeDlssLimit(card.Name);
        if (native > 0 && (mode.StartsWith("native") || mode.StartsWith("community") || mode == "fsr2"))
            return "native" + Math.Clamp(mode[^1] - '0', 2, Math.Min(native, 4));
        if (mode == "fsr2") return mode;
        if (mode is "community2" or "community3" or "community4" && Hardware.SupportsCommunityDlssFg(card.Name)) return mode;
        return "off";
    }
    internal static string? FrameIssue(VodkaBuild build, string mode) =>
        !build.LegacyFrames && mode.StartsWith("community", StringComparison.Ordinal)
            ? "缺少 VODKA 社区插帧组件。可改用 FSR 2× 或关闭插帧。" : null;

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
            throw new IOException("请选择独立的 VODKA 目录，与游戏本体及 LARP 目录分开放置。");
        if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any() && !Managed)
            throw new IOException("此目录已有其他文件。请选择空目录或由本启动器部署的 VODKA 目录。");
    }
    internal string BuildPath(VodkaBuild build)
    {
        if (!ValidTag(build.Tag) || !Guid.TryParseExact(build.Id, "N", out _) || !GitHubReleases.ValidHash(build.ArchiveHash))
            throw new InvalidDataException("VODKA 安装记录异常。");
        return LocalFiles.Inside(Root, "builds/" + build.Id);
    }
    internal VodkaBuild? Installed()
    {
        if (!File.Exists(ActivePath)) return null;
        LocalFiles.NoLinks(ActivePath);
        if (!Managed) throw new IOException("无法识别 VODKA 安装目录。");
        var build = LocalFiles.Read<VodkaBuild>(ActivePath);
        LocalFiles.NoLinks(BuildPath(build));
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
    static readonly string[] CoreFiles = ["vodka.exe", @"scripts\get-runtimes.ps1"];
    static readonly string[] RuntimeFiles = [@"D3D12\D3D12Core.dll", @"dlss\nvngx_dlss.dll",
        @"fsr\amd_fidelityfx_loader_dx12.dll", @"fsr\amd_fidelityfx_upscaler_dx12.dll", @"fsr\amd_fidelityfx_framegeneration_dx12.dll",
        @"streamline\sl.interposer.dll", @"streamline\sl.common.dll", @"streamline\sl.dlss_g.dll", @"streamline\sl.reflex.dll",
        @"streamline\sl.pcl.dll", @"streamline\nvngx_dlssg.dll", "SDL3.dll"];
    const string LegacyLibrary = @"mfg\MFGUnlocker.dll";
    static readonly string[] RuntimeLicenses = ["sdl3-license.txt", @"D3D12\LICENSE.txt", @"D3D12\LICENSE-CODE.txt",
        @"dlss\LICENSE.txt", @"fsr\LICENSE.md", @"streamline\license.txt", @"streamline\3rd-party-licenses.md",
        @"streamline\nvngx_dlss.license.txt", @"streamline\reflex.license.txt"];
    static readonly string[] UserSettings = [@"ultrawide\uw-options.ini", "RTX40MFG-UI.ini", "RTX40MFG-UI-layout.ini"];
    static bool HasBytes(string path)
    {
        LocalFiles.NoLinks(path);
        return new FileInfo(path) is { Exists: true, Length: > 0 };
    }
    static bool HasCore(string path)
    {
        string shaders = Path.Combine(path, "shader-replace");
        LocalFiles.NoLinks(shaders);
        return CoreFiles.All(f => HasBytes(Path.Combine(path, f))) &&
            Directory.Exists(shaders) && Directory.EnumerateFiles(shaders, "*.dxil").Any(HasBytes);
    }
    internal bool Ready(VodkaBuild? build)
    {
        if (build == null) return false;
        string path = BuildPath(build);
        return HasCore(path) && RuntimeFiles.All(f => HasBytes(Path.Combine(path, f))) &&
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
            if (!CoreFiles.Concat(RuntimeFiles).All(files.ContainsKey) || build.LegacyFrames && !files.ContainsKey(LegacyLibrary) ||
                !files.Keys.Any(f => f.StartsWith(@"shader-replace\", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".dxil", StringComparison.OrdinalIgnoreCase))) return false;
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
        catch (IOException ex) { throw new IOException("另一项 VODKA 操作正在进行。", ex); }
    }
    internal void RequireStopped()
    {
        foreach (var process in Process.GetProcessesByName("vodka"))
        using (process)
        {
            try
            {
                if (LocalFiles.ProcessImagePath(process) is {} file && Overlap(Path.Combine(Root, "builds"), file))
                    throw new IOException("请先正常退出正在运行的 VODKA 游戏。");
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
        }
    }

    internal static void Extract(string archive, string destination, CancellationToken ct)
    {
        using var zip = ZipFile.OpenRead(archive);
        long total = 0;
        if (zip.Entries.Count > 16000) throw new InvalidDataException("VODKA 发布包文件过多。");
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string path = LocalFiles.Inside(destination, entry.FullName.TrimEnd('/', '\\'));
            if (((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("VODKA 发布包包含链接。");
            if ((total += entry.Length) > 1024L * 1024 * 1024) throw new InvalidDataException("VODKA 发布包解压后过大。");
            if (entry.Name.Length == 0) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }
        if (!HasCore(destination)) throw new InvalidDataException("VODKA 官方包缺少引擎、着色器或依赖安装脚本。");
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
        IProgress<WorkProgress> progress, CancellationToken ct)
    {
        if (Unsupported(card) is {} error) throw new IOException(error);
        ct.ThrowIfCancellationRequested();
        if (offer != null && (offer.Preview || offer.Name != AssetName || !ValidTag(offer.Tag) || !GitHubReleases.ValidHash(offer.Sha256)))
            throw new InvalidDataException("无效的 VODKA 正式版。");
        ValidateLocation(larp, game);
        Directory.CreateDirectory(Root);
        if (!File.Exists(OwnerPath)) LocalFiles.Text(OwnerPath, Owner);
        using var guard = Lock();
        RequireStopped();
        var old = ReadInstalled(out _);
        bool legacy = Hardware.SupportsCommunityDlssFg(card.Name);
        if (old != null && old.LegacyFrames == legacy && (offer == null || old.Tag == offer.Tag &&
            string.Equals(old.ArchiveHash, offer.Sha256, StringComparison.OrdinalIgnoreCase)))
        {
            progress.Report(new("正在按安装清单校验 VODKA 本地运行文件…"));
            if (VerifyInstalled(old, ct)) return offer;
        }
        if (offer == null)
        {
            var pin = Releases.BundledVodka;
            if (pin != null && (old == null || ReleaseInfo.CompareVersions(old.Tag, pin.Tag) <= 0 && !DifferentArchive(old, pin)))
                offer = pin;
            else
            {
                progress.Report(new("正在获取 VODKA 官方稳定版以补齐运行文件…"));
                offer = await Latest(ct).ConfigureAwait(false);
            }
        }
        if (old != null && ReleaseInfo.CompareVersions(old.Tag, offer.Tag) > 0) throw new IOException("已安装更新的 VODKA。");
        if (old != null && DifferentArchive(old, offer))
            throw new IOException("VODKA 同版本安装包的校验值发生变化，已保留本机版本。");
        var build = new VodkaBuild(offer.Tag, Guid.NewGuid().ToString("N"), offer.Sha256, legacy);
        string stage = BuildPath(build);
        string archive = stage + ".zip";
        LocalFiles.NoLinks(stage);
        Directory.CreateDirectory(stage);
        bool activated = false;
        try
        {
            if (await Releases.CopyBundledVodka(offer, archive, ct).ConfigureAwait(false))
                progress.Report(new($"已校验内置 VODKA {offer.Tag}。"));
            else
                await feed.Download(GitHubReleases.Vodka, offer, archive, progress, ct).ConfigureAwait(false);
            progress.Report(new("正在解压 VODKA，并核验厂商运行库…"));
            await Task.Run(() => Extract(archive, stage, ct), ct).ConfigureAwait(false);
            if (old != null) SeedVerifiedDependencies(BuildPath(old), stage, build.LegacyFrames, ct);
            await Dependencies(stage, build.LegacyFrames, progress, ct).ConfigureAwait(false);
            if (!Ready(build)) throw new InvalidDataException("VODKA 运行文件不完整。");
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                files.Add(Path.GetRelativePath(stage, file), LocalFiles.Hash(file));
            }
            LocalFiles.Save(Path.Combine(stage, Inventory), files);
            if (old != null)
            {
                foreach (string settings in UserSettings)
                {
                    string source = Path.Combine(BuildPath(old), settings);
                    LocalFiles.NoLinks(source);
                    if (File.Exists(source)) LocalFiles.CopyAtomic(source, Path.Combine(stage, settings));
                }
            }
            ct.ThrowIfCancellationRequested();
            LocalFiles.Save(ActivePath, build);
            activated = true;
            if (old != null) Retire(BuildPath(old));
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
        if (!File.Exists(inventory) || !File.Exists(Path.Combine(old, script)) ||
            LocalFiles.Hash(Path.Combine(old, script)) != LocalFiles.Hash(Path.Combine(stage, script))) return;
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

    internal ProcessStartInfo Command(VodkaBuild build, string game, string console, string resolution, string frames, GraphicsCard card)
    {
        // Resolve a relative game-dir.txt in the same directory as the launcher's
        // existence check. The child runs in its own versioned build directory.
        game = Path.GetFullPath(game);
        string path = BuildPath(build);
        var start = new ProcessStartInfo(Path.Combine(path, "vodka.exe")) { WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true };
        var env = start.Environment;
        foreach (string key in env.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToArray()) env.Remove(key);
        env["LARP_GAME_DIR"] = game;
        env["LARP_DATA_DIR"] = Data;
        env["LARP_CACHE_DIR"] = Cache;
        env["LARP_MNK_BINDINGS"] = Path.Combine(Data, "bindings.ini");
        env["LARP_SHADER_REPLACE"] = Path.Combine(path, "shader-replace");
        env["LARP_DLSS_PATH"] = Path.Combine(path, "dlss");
        env["LARP_FSR_PATH"] = Path.Combine(path, "fsr");
        env["LARP_STREAMLINE_DIR"] = Path.Combine(path, "streamline");
        if (resolution == "ultrawide") env["LARP_ULTRAWIDE"] = "1";
        else if (Resolutions.Contains(resolution)) env["LARP_RESOLUTION"] = resolution;
        string mode = FrameMode(frames, card);
        if (FrameIssue(build, mode) is {} issue) throw new IOException(issue);
        env["LARP_FRAME_GENERATION"] = mode == "off" ? "off" : mode[^1] + "x";
        if (mode != "off")
        {
            env["LARP_FRAME_GENERATOR"] = mode == "fsr2" ? "fsr" : "dlss";
            env["LARP_UPSCALER"] = "dlss";
            env["LARP_REFLEX"] = "on";
        }
        if (mode.StartsWith("community", StringComparison.Ordinal))
            env["LARP_MFG_UNLOCKER"] = Path.Combine(path, "mfg", "MFGUnlocker.dll");
        foreach (string arg in new[] { "run", Path.Combine(game, LocalFiles.GameExe), "--execute", "--console", console == "series-x" ? "series-x" : "series-s" })
            start.ArgumentList.Add(arg);
        return start;
    }
    internal async Task<bool> Start(string larp, string game, string console, string resolution, string frames, GraphicsCard card,
        CancellationToken ct, Action? onStarted = null)
    {
        if (Unsupported(card) is {} error) throw new IOException(error);
        ValidateLocation(larp, game);
        if (!LocalFiles.GameExists(game)) throw new IOException("请先选择含游戏本体的目录。");
        if (!File.Exists(ActivePath)) throw new IOException("请先部署 VODKA。");
        DateTimeOffset started = default;
        using var child = await Task.Run(() => {
            using var saveLock = LocalFiles.Lock(larp);
            using var guard = Lock();
            RequireStopped();
            LocalFiles.RequireStopped(larp);
            var build = Installed() ?? throw new IOException("请先部署 VODKA。");
            if (!Ready(build)) throw new IOException("VODKA 运行文件不完整，请先校验并修复。");
            var command = Command(build, game, console, resolution, frames, card);
            SharedSaves.ConnectLocked(larp, this, ct);
            foreach (string dir in new[] { Data, Cache }) { LocalFiles.NoLinks(dir); Directory.CreateDirectory(dir); }
            ct.ThrowIfCancellationRequested();
            started = DateTimeOffset.UtcNow;
            return Process.Start(command) ?? throw new IOException("无法启动 VODKA。");
        }, ct);
        onStarted?.Invoke();
        return await GameWindow.WaitForGame(child, ct, crashRoot: Root, started: started);
    }
}
