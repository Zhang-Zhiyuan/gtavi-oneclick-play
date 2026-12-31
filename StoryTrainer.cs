using System.IO.Compression;
using System.Security.Cryptography;

namespace LarpManager;

internal static class StoryTrainer
{
    sealed record PackagePin(string Version, int Bytes, string Sha256, string PluginHash, string HostHash);
    static readonly PackagePin Pin = Releases.Catalog<PackagePin>("kerosene");
    internal static string Version => Pin.Version;
    const string PreviousPackage = "Kerosene 0.14.5-alpha";
    const string LegacyPackage = "Kerosene 0.10.1-alpha";
    internal const string LaunchVariable = "LARP_ONECLICK_KEROSENE";
    static string PackageUrl => $"https://github.com/ACDevkit/Kerosene/releases/download/v{Version}/Kerosene-{Version}-larp.zip";
    internal static string CacheName => $"kerosene-{Version}-{Pin.Sha256[..12]}.zip";
    static readonly HttpClient Downloads = new() { MaxResponseContentBufferSize = Pin.Bytes, Timeout = TimeSpan.FromSeconds(90) };

    internal readonly record struct State(bool Installed, bool Enabled, bool HostHealthy, TrainerQuickTools.Status QuickTools)
    {
        internal bool UpdateAvailable { get; init; }
        bool ToolsRecoverable => QuickTools is not (TrainerQuickTools.Status.Damaged or TrainerQuickTools.Status.Conflict);
        internal bool Healthy => HostHealthy && ToolsRecoverable;
        internal bool CanAutoUpgrade => Enabled && UpdateAvailable && ToolsRecoverable && Releases.Packaged;
    }
    internal static string Folder(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "kerosene");
    // SHA-256 of bin/larp.exe in each verified Windows FULL archive.
    // BUILD.txt alone is not proof of compatibility. Keep unknown and preview builds out.
    static string? EngineHash(string? version) => version switch
    {
        "v1.4.2" => "24f4dd01209765adc128ffeebdc8c31e7cdb9062165dd139c4eb1bd48124cf48",
        "v1.4.2-amd" => "c785838fabf75e0d7e2dd42bc04497aaca410997b23e3887e884125593613c52",
        "v1.4.1" => "c6642a50f54cf694019374d5f3a89dd9070134a1a62c6d2fd81de8509096aaa9",
        "v1.4.1-amd" => "cda17579092e9f05bf4876e61289a60526202fbf16cd71af3d1559c1d6d0e2d7",
        "v1.4.0" => "5dc49bd563150bbe888fc5e08e84b9439b739bd7183afa852c890738f92b0508",
        "v1.4.0-amd" => "fe2c34f72ec3fd503a39defac9cd96c9c8e68bc5a7f9c625356881ec7d8a8c10",
        // Existing installations and rollbacks still use the previous stable.
        "v1.3.1" => "8e0461e4868939d031b71e47aa9490d1a5b1c22535f41941280db9664ea2da96",
        "v1.3.1-amd" => "a50d13ed91163236030e2c72ccb65831ed09431790933973930877d6afb95b96",
        _ => null
    };
    internal static bool Supports(string? version) => EngineHash(version) != null;
    internal static bool Enabled(string root) => File.Exists(Path.Combine(Folder(root), "enabled"));

    static bool FilesMatch(string dir, string? package = null)
    {
        bool Matches(string file, string hash)
        {
            var path = Path.Combine(dir, "mods", file);
            LocalFiles.NoLinks(path);
            return File.Exists(path) && LocalFiles.Hash(path) == hash;
        }
        var locale = Path.Combine(dir, "mods", "Kerosene", "locales", "zh-CN.ini");
        LocalFiles.NoLinks(locale);
        var (plugin, host) = package switch
        {
            PreviousPackage => ("b494e73be65becad41958e3625811750addaa68816007e312dca3c85bfa19b99",
                                "46392d8109bb86ebf2135725b2ad0a5aefc13c855d362841b74a8f68cbeb6db0"),
            LegacyPackage => ("f04c2167785f5db2a87c5d74abf32a1324bbd65ec05a0ca7735394cdb024fbdd",
                              "becfed30ab81b0c15228c0e2239da8719f4ddd421baacf4a21e88857a420dd36"),
            _ => (Pin.PluginHash, Pin.HostHash)
        };
        return Matches("Kerosene.asi", plugin) && Matches("ViceHook.dll", host)
            && new FileInfo(locale) is { Exists: true, Length: > 0 };
    }

    static bool CachedPackageMatches(string dir)
    {
        string path = Path.Combine(dir, CacheName);
        LocalFiles.NoLinks(path);
        return new FileInfo(path) is { Exists: true } file && file.Length == Pin.Bytes && LocalFiles.Hash(path) == Pin.Sha256;
    }

    static string Receipt(string dir)
    {
        var receipt = Path.Combine(dir, "package.txt");
        LocalFiles.NoLinks(receipt);
        return new FileInfo(receipt) is { Exists: true, Length: <= 256 } ? File.ReadAllText(receipt).Trim() : "";
    }

    internal static State Read(string root)
    {
        var dir = Folder(root);
        var package = Receipt(dir);
        if (!Directory.Exists(dir)) return default;
        bool previous = package is PreviousPackage or LegacyPackage;
        bool coreMatches;
        try { coreMatches = FilesMatch(dir, package); }
        catch (IOException) { coreMatches = false; }
        catch (UnauthorizedAccessException) { coreMatches = false; }
        if (!package.StartsWith("Kerosene ", StringComparison.Ordinal) &&
            !(TrainerQuickTools.HasKnownReceipt(dir) && (coreMatches || CachedPackageMatches(dir))))
            throw new IOException("修改器目录中有其他文件，启动器无法接管该目录。");
        bool complete = coreMatches && !File.Exists(Path.Combine(dir, "repair.pending"));
        bool healthy = complete && package == "Kerosene " + Version;
        TrainerQuickTools.Status tools;
        try { tools = TrainerQuickTools.Check(dir); }
        catch (IOException) { tools = TrainerQuickTools.Status.Conflict; }
        catch (UnauthorizedAccessException) { tools = TrainerQuickTools.Status.Conflict; }
        return new(true, Enabled(root), healthy, tools) { UpdateAvailable = previous && complete };
    }

    static string CompatibleEngine(string root, VodkaRuntime? vodka = null)
    {
        if (vodka != null)
        {
            var build = vodka.Installed();
            if (build == null || !vodka.Ready(build) || !VodkaRuntime.SupportsTrainer(build, vodka.Engine))
                throw new IOException($"请先部署支持原生插件的 {vodka.Name} 正式版。");
            return vodka.Executable(build);
        }
        var engine = Path.Combine(root, "bin", "larp.exe");
        LocalFiles.NoLinks(engine);
        var version = LocalFiles.VersionAt(root);
        if (EngineHash(version) is not {} expected)
            throw new IOException("请先部署支持故事模式修改器的 LARP 正式版，或更新启动器。");
        if (LocalFiles.Hash(engine) != expected)
            throw new IOException($"LARP {version} 主程序与官方文件不一致。请校验并修复当前版本，或先停用修改器。");
        return engine;
    }

    static void CheckOtherHosts(string root, string engine, bool usesVodkaMods = false)
    {
        var bin = Path.GetDirectoryName(engine)!;
        bool vodka = usesVodkaMods || Path.GetFileName(engine).ToLowerInvariant() is "vodka.exe" or "vodka-continued.exe";
        if (File.Exists(Path.Combine(bin, "xinput1_4.dll")) && !(usesVodkaMods && VodkaRuntime.IsVerifiedRebornLoader(engine)))
            throw new IOException("运行目录已有其他加载器，请先核对 xinput1_4.dll 或停用启动器修改器。");
        string host = Path.GetFileName(engine).ToLowerInvariant() switch
        {
            "clancy.exe" => "clancy", "tequila.exe" => "tequila", "emu-xbox.exe" => "xbox", _ => "larp"
        };
        string runner = Path.GetDirectoryName(bin)!;
        var folders = vodka ? new[] { Path.Combine(bin, "mods") } : new[] {
            Path.Combine(runner, "mods"), Path.Combine(bin, "mods"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), host, "mods") };
        foreach (var dir in folders)
            foreach (var name in new[] { "ViceHook.dll", "Kerosene.asi", TrainerQuickTools.FileName })
                if (File.Exists(Path.Combine(dir, name)))
                    throw new IOException("检测到另一份 " + Path.Combine(dir, name) + "。同名组件只能加载一份，可停用启动器里的修改器。");
        if (!vodka) _ = PortableModPath(engine);
    }

    static string PortableModPath(string engine)
    {
        string bin = Path.GetDirectoryName(engine)!;
        string runner = Path.GetDirectoryName(bin)!;
        // LMB Native runs builds/<id>/larp.exe directly. Its parent "builds"
        // is shared with rollback versions, so mount only beside the current EXE.
        if (Path.GetFileName(engine).Equals("larp.exe", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(runner).Equals("builds", StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(Path.GetFileName(bin), "N", out _))
        {
            string path = Path.Combine(bin, "mods");
            try { _ = File.GetAttributes(path); }
            catch (FileNotFoundException) { return path; }
            catch (DirectoryNotFoundException) { return path; }
            throw new IOException("当前 LMB 原生版的 mods 目录已被占用，请先移开已有目录或停用修改器。");
        }
        return FreeModPath(runner);
    }

    // Stock LARP scans these two paths. Never repurpose even an empty user directory.
    static string FreeModPath(string root)
    {
        foreach (var path in new[] { Path.Combine(root, "bin", "mods"), Path.Combine(root, "mods") })
        {
            try { _ = File.GetAttributes(path); }
            catch (FileNotFoundException) { return path; }
            catch (DirectoryNotFoundException) { return path; }
        }
        throw new IOException(@"LARP 的 bin\mods 和 mods 均已存在。请保留一个空闲路径，或停用启动器修改器。");
    }

    internal static void ConfigureLaunch(string root, System.Diagnostics.ProcessStartInfo start)
    {
        if (!Enabled(root) || !Supports(LocalFiles.VersionAt(root))) return;
        if (!string.Equals(start.FileName, CompatibleEngine(root), StringComparison.OrdinalIgnoreCase))
            throw new IOException("LARP 启动路径与安装记录不一致。");
        CheckLaunch(root, start);
    }

    static void CheckLaunch(string root, System.Diagnostics.ProcessStartInfo start, bool usesVodkaMods = false)
    {
        var state = Read(root);
        if (state.UpdateAvailable) throw new IOException("请在「故事模式修改器」更新或停用旧版修改器。");
        if (!state.HostHealthy) throw new IOException("故事模式修改器文件不完整，请先修复或停用修改器。");
        if (!state.Healthy) throw new IOException(state.QuickTools == TrainerQuickTools.Status.Conflict
            ? "快捷工具路径被其他文件占用，请移开同名文件或停用修改器。"
            : "快捷工具文件损坏，请在启动器中修复或停用修改器。");
        CheckOtherHosts(root, start.FileName, usesVodkaMods);
        start.Environment[LaunchVariable] = "1";
    }

    // VODKA loads a separate native mod directory before the game starts.
    // Keep a single verified installation and the user's menu configuration.
    internal static void PrepareVodka(string root, VodkaRuntime vodka, VodkaBuild build, System.Diagnostics.ProcessStartInfo start, bool reserveGuide = false)
    {
        if (!Enabled(root) || !VodkaRuntime.SupportsTrainer(build, vodka.Engine)) return;
        if (!string.Equals(start.FileName, vodka.Executable(build), StringComparison.OrdinalIgnoreCase) &&
            !vodka.IsContinuedNativeCommand(build, start))
            throw new IOException($"{vodka.Name} 启动路径与安装记录不一致。");
        CheckLaunch(root, start, usesVodkaMods:true);
        // Native and Anachronic run as larp.exe. Kerosene already reserves F2
        // on those hosts, so changing their automatic keys would affect other engines.
        start.Environment["LARP_MODS_DIR"] = PrepareMods(root, start, reserveGuide &&
            TrainerMenuKey.UsesVodkaHotkeys(vodka.Engine, vodka.IsContinuedNativeCommand(build, start)));
    }

    internal static IDisposable? PreparePortable(string root, System.Diagnostics.ProcessStartInfo start)
    {
        if (!Enabled(root)) return null;
        CheckLaunch(root, start);
        string mods = PrepareMods(root, start);
        // Portable runners can scan .asi before ViceHook.dll. Resolve it
        // only in this child process and only from the checked private folder.
        if (!mods.Contains(';')) start.Environment["PATH"] = mods + ";" + start.Environment["PATH"];
        return DirectoryJunction.Temporary(PortableModPath(start.FileName), mods);
    }

    static string PrepareMods(string root, System.Diagnostics.ProcessStartInfo start, bool reserveGuide = false)
    {
        string folder = Folder(root), mods = Path.Combine(folder, "mods");
        LocalFiles.NoLinks(mods);
        foreach (var file in Directory.EnumerateFiles(mods))
        {
            var ext = Path.GetExtension(file);
            if (!ext.Equals(".dll", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".asi", StringComparison.OrdinalIgnoreCase)) continue;
            LocalFiles.NoLinks(file);
            if (!new[] { "ViceHook.dll", "Kerosene.asi", TrainerQuickTools.FileName }.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase))
                throw new IOException("修改器目录发现其他插件，请先移出或停用修改器。" + Path.GetFileName(file));
        }
        TrainerQuickTools.Ensure(folder);
        TrainerMenuKey.EnsureSettings(folder);
        TrainerMenuKey.PrepareForLaunch(root, reserveGuide, start);
        return mods;
    }

    internal static void SetEnabled(string root, bool on, VodkaRuntime? vodka = null)
    {
        using var guard = LocalFiles.Lock(root);
        var state = Read(root);
        if (!state.Installed) throw new IOException("请先安装故事模式修改器。");
        var flag = Path.Combine(Folder(root), "enabled");
        LocalFiles.NoLinks(flag);
        if (on)
        {
            if (!state.Healthy) throw new IOException("请先修复修改器文件。");
            CheckOtherHosts(root, CompatibleEngine(root, vodka), vodka is { UsesControlsIni:false });
            LocalFiles.Text(flag, "1\n");
        }
        else File.Delete(flag);
    }

    // Called with the install lock held, while no engine is using the private mod directory.
    internal static IDisposable? PrepareForLaunch(string root, System.Diagnostics.ProcessStartInfo start)
    {
        if (!start.Environment.TryGetValue(LaunchVariable, out var on) || on != "1") return null;
        if (!string.Equals(start.FileName, Path.Combine(root, "bin", "larp.exe"), StringComparison.OrdinalIgnoreCase))
            throw new IOException("LARP 启动路径与安装记录不一致。");
        return DirectoryJunction.Temporary(FreeModPath(root), PrepareMods(root, start));
    }

    static bool PackageMod(string name) => name is "mods/Kerosene.asi" or "mods/ViceHook.dll" or "mods/Kerosene/themes/keys.json" ||
        (name.StartsWith("licenses/", StringComparison.Ordinal) && Path.GetExtension(name) is ".txt" or ".md") ||
        (name.StartsWith("mods/Kerosene/", StringComparison.Ordinal) && name != "mods/Kerosene/settings.ini" &&
            Path.GetExtension(name) is ".ini" or ".png" or ".txt");

    // Only replace editable files whose bytes still match the previous official defaults.
    // The old ZIP may already have been cleared. User lists, locales and themes take priority.
    static bool PreserveAsset(string name, FileInfo existing)
    {
        if (!existing.Exists || !name.StartsWith("mods/Kerosene/", StringComparison.Ordinal)) return false;
        if (existing.Length == 0 && name == "mods/Kerosene/locales/zh-CN.ini") return false;
        if (name.StartsWith("mods/Kerosene/pricedown/", StringComparison.Ordinal)) return false;
        var relative = name["mods/Kerosene/".Length..];
        var legacy = relative switch
        {
            "locations.txt" => "e522c91b1dcfad41f8a5bf358ed011f378d6dfc12cf9811d56bb9da9d7138eb0",
            "peds.txt" => "fab3f8a239f85ecabedecde959c9f17947e007e0f055cb8a9ba5e6395d11484d",
            "vehicles.txt" => "3f65fefe131bfa3a9ef4c50f95290405a0072e57630742afbd75688e07733d15",
            "weapons.txt" => "948706b455f635fcb5314b73e3a72bf998e55e6aa6ffa7210957f226a02f0259",
            "themes/README.txt" => "f97b69b5127c3f3447f511b88c920471c109fef4d4f2aec14f020d945300cf8c",
            "locales/en-US.ini" => "e0bb195dbc68291dfbc8eb974b11e2bb85d22cf31f2f324c586fbb3926f05e75",
            "locales/zh-CN.ini" => "e822a6a12c58f300b35247adaba572b58e8a3fa852d04ba6060d3f3eaceb0399",
            _ => null
        };
        var previous = relative switch
        {
            "items.txt" => "f4e05266be4321dbe94b9c84ac51340532f8951336819f3ed72cedec638cc356",
            "locales/de-DE.ini" => "d70ae4d0fe660dee1e28fdfd64d271a5923a7f2a54e7ee7e935178f58fb0a1c7",
            "locales/en-US.ini" => "265276c2a434a784a559687df2dd4bd30a305a9e441b8fa22764de9f980a7447",
            "locales/es-MX.ini" => "d4074b1d0781138928361b4cc7830e7fdf044bf16a3e9fdf375fb8ff0adf18e1",
            "locales/fr-FR.ini" => "89778d4bac76df4e4ce1e4233432c9759e3270013a370b1ca960176887b83b94",
            "locales/it-IT.ini" => "b9a3bbe71bcae99d7754c6af22429c1de901571f3948bd5847c8512c43db0d46",
            "locales/ko-KR.ini" => "39bb3c38ec7ba19b3666956f66ecb966f9b0449ee534f2e5b4550864e41dfdad",
            "locales/pl-PL.ini" => "ee372c5a943afdd02c9cd1e139c9251c613f2a98a56ee99c9ad14f22187fceb0",
            "locales/pt-BR.ini" => "5120682e153e1d959e06fec50bbf36fc450510c49c050767cd1bdcfdd69e2d4e",
            "locales/ru-RU.ini" => "42eb616d796d86c55ce9c6ea918ffd3f813d2915be0d113078f2e56517607639",
            "locales/tr-TR.ini" => "b7d52735276e6fa8f5596ddc914eeefd93585dad196a21685bcf62184a2327ae",
            "locales/zh-CN.ini" => "2128fc56e0a19163eec1f2202d643929166a559490e68e76779e8149b73f2640",
            "locations.txt" => "e24e128e89760bb299c27ea54122e20a9f023222936bbc97633f0160b9efac5d",
            "locations_surveyed.txt" => "0901caca5a04ae0b4ff64a903867e9ddbd31dd5056859d620b5727153ec87e8e",
            "objects.txt" => "dba78601b7aae0a89aefc7e842dee4fb729f2afb994602670336ad44728e9ddf",
            "peds.txt" => "a0cab683ccbfb48a92fa066232742fa6b36ca423b84fef4aaf10eabacf4fad1b",
            "scenarios.txt" => "39515a2c3b1048191f356ba6e0fc1dec51168efe8694e368382eda0ef39e4ab3",
            "themes/README.txt" => "64608e507296917a33f20d1a3dbea2f188ef2343446c58890061be1607780137",
            "themes/keys.json" => "6f3a568758b2cba909f825ceae981cec529e1d093e0a011721a54befe56255b2",
            "themes/midnight_gold.ini" => "dd6d75a6be96ebed0d2d625dcf317953cff91fea2f9f81e714ff61accc336747",
            "themes/neon_glass.ini" => "72b9c68fd71e4ce759b128b98268cc0ff6faa85798e745f41bfff4552e69e7a3",
            "vehicle_model_parts.txt" => "755fd95efe6d97f6240ad0b6eca0e694fe6dd0cc577cf5af9b3f25140d31c5b0",
            "vehicle_parts.txt" => "4ee2f72bf912e4311b1493b0fded72dcb218cc74892e88b6b291b8207ca84546",
            "vehicles.txt" => "73c3a90d3b168d8a47b72a13b82777cae7ca14cc0e5ab26ec784a962ed984711",
            "weapons.txt" => "b6fc437fe6f6f6b85bda57c35f459a2b7113be2920da51689b6ef88656e5fc9a",
            _ => null
        };
        if (legacy == null && previous == null) return true;
        var digest = LocalFiles.Hash(existing.FullName);
        return digest != legacy && digest != previous;
    }

    static bool ValidPackage(byte[] bytes) => bytes.Length == Pin.Bytes &&
        Convert.ToHexString(SHA256.HashData(bytes)).Equals(Pin.Sha256, StringComparison.OrdinalIgnoreCase);

    static byte[] BundledPackage()
    {
        using var input = LarpRuntimeBundles.Content.Open("kerosene-larp.zip");
        if (input.Length != Pin.Bytes) throw new InvalidDataException("内置修改器包长度不符。");
        var bytes = new byte[Pin.Bytes];
        input.ReadExactly(bytes);
        if (!ValidPackage(bytes)) throw new InvalidDataException("内置修改器包校验失败。");
        return bytes;
    }

    static async Task<(byte[] Bytes, bool Cached)> Package(string target, IProgress<WorkProgress> progress, HttpClient? client, CancellationToken token)
    {
        var cache = Path.Combine(target, CacheName);
        LocalFiles.NoLinks(cache);
        if (new FileInfo(cache) is { Exists: true } file && file.Length == Pin.Bytes)
        {
            var saved = await File.ReadAllBytesAsync(cache, token).ConfigureAwait(false);
            if (ValidPackage(saved)) return (saved, true);
        }
        if (client == null && Releases.Packaged) return (BundledPackage(), false);
        progress.Report(new("正在下载 Kerosene " + Version + "…", -1));
        var bytes = await (client ?? Downloads).GetByteArrayAsync(PackageUrl, token).ConfigureAwait(false);
        if (!ValidPackage(bytes)) throw new InvalidDataException("Kerosene 下载文件与发布版本的 SHA-256 不符。");
        return (bytes, false);
    }

    internal static async Task Install(string root, IProgress<WorkProgress> progress, CancellationToken token, HttpClient? client = null, VodkaRuntime? vodka = null)
    {
        using var guard = LocalFiles.Lock(root);
        using var runtimeLock = vodka?.Lock();
        vodka?.RequireStopped();
        var engine = CompatibleEngine(root, vodka);
        var before = Read(root);
        if (before.Installed) LocalFiles.RequireStopped(root);
        if (!before.Installed || before.Enabled) CheckOtherHosts(root, engine, vodka is { UsesControlsIni:false });
        var target = Folder(root);
        token.ThrowIfCancellationRequested();
        if (before.HostHealthy && before.QuickTools != TrainerQuickTools.Status.Current)
        {
            TrainerQuickTools.Ensure(target, repair: true);
            TrainerMenuKey.EnsureSettings(target);
            return;
        }
        var (bytes, cached) = await Package(target, progress, client, token).ConfigureAwait(false);
        progress.Report(new("正在校验并安装修改器…", -1));
        Deploy(root, before, bytes, cached, token);
    }

    // The launch worker holds both applicable install locks and has checked for running games.
    internal static void UpgradeEnabledLocked(string root, VodkaRuntime? vodka)
    {
        if (!Releases.Packaged || !Enabled(root) || (vodka == null && !Supports(LocalFiles.VersionAt(root)))) return;
        if (Receipt(Folder(root)) is not (PreviousPackage or LegacyPackage)) return;
        var before = Read(root);
        if (!before.CanAutoUpgrade) return;
        CheckOtherHosts(root, CompatibleEngine(root, vodka), vodka is { UsesControlsIni:false });
        Deploy(root, before, BundledPackage(), false, CancellationToken.None);
    }

    static void Deploy(string root, State before, byte[] bytes, bool cached, CancellationToken token)
    {
        var target = Folder(root);
        var stage = Path.Combine(root, LocalFiles.PrivateFolder, "kerosene-stage-" + Guid.NewGuid().ToString("N"));
        LocalFiles.NoLinks(stage);
        Directory.CreateDirectory(stage);
        try
        {
            using var archive = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
            var files = archive.Entries.Where(e => e.Name.Length > 0 && PackageMod(e.FullName)).ToArray();
            foreach (var entry in files)
            {
                token.ThrowIfCancellationRequested();
                var file = LocalFiles.Inside(stage, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                entry.ExtractToFile(file);
            }
            if (!FilesMatch(stage)) throw new InvalidDataException("修改器组件校验失败。");
            token.ThrowIfCancellationRequested();
            var settings = Path.Combine("mods", "Kerosene", "settings.ini");
            string receipt = "Kerosene " + Version + "\n";
            if (!before.Installed)
            {
                TrainerQuickTools.Ensure(stage);
                LocalFiles.AtomicWrite(Path.Combine(stage, CacheName), f => f.Write(bytes));
                TrainerMenuKey.EnsureSettings(stage);
                LocalFiles.Text(Path.Combine(stage, "package.txt"), receipt);
                LocalFiles.Text(Path.Combine(stage, "enabled"), "1\n");
                Directory.Move(stage, target);
            }
            else
            {
                TrainerQuickTools.Ensure(target, repair: true);
                // After an interrupted repair the next launch offers repair or disable.
                var pending = Path.Combine(target, "repair.pending");
                LocalFiles.Text(pending, "1\n");
                foreach (var entry in files)
                {
                    token.ThrowIfCancellationRequested();
                    var name = entry.FullName;
                    var destination = LocalFiles.Inside(target, name);
                    LocalFiles.NoLinks(destination);
                    if (PreserveAsset(name, new FileInfo(destination))) continue;
                    LocalFiles.CopyAtomic(LocalFiles.Inside(stage, name), destination);
                }
                TrainerMenuKey.EnsureSettings(target);
                if (before.UpdateAvailable && Receipt(target) == LegacyPackage) TrainerMenuKey.SeedWeaponFavorites(Path.Combine(target, settings));
                LocalFiles.Text(Path.Combine(target, "package.txt"), receipt);
                if (!cached) LocalFiles.AtomicWrite(Path.Combine(target, CacheName), f => f.Write(bytes));
                File.Delete(pending);
            }
        }
        finally { SaveManager.RemoveTree(stage); }
    }
}
