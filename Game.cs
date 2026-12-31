using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpManager;

public static class Hardware
{
    public static bool SupportsDlss(string gpu) => Regex.IsMatch(gpu, @"\bRTX(?=\b|\d)", RegexOptions.IgnoreCase);
    public static bool SupportsDlssFg(string gpu) => NativeDlssLimit(gpu) > 0;
    internal static int NativeDlssLimit(string gpu)
    {
        var model = Regex.Match(gpu, @"\bRTX\s*([45])0[5-9]0(?=\b|TI|SUPER|D(?:\b|V2\b))", RegexOptions.IgnoreCase);
        return model.Groups[1].Value switch { "4" => 2, "5" => 6, _ => 0 };
    }
    internal static string NativeDlssMode(string mode, int limit)
    {
        if (mode.Equals("default", StringComparison.OrdinalIgnoreCase)) return "default";
        var value = mode.AsSpan();
        if (value.EndsWith("x", StringComparison.OrdinalIgnoreCase)) value = value[..^1];
        return value.Length == 1 && value[0] is >= '1' and <= '6'
            ? $"{Math.Clamp(value[0]-'0', 2, limit)}x" : "off";
    }
    public static bool SupportsCommunityDlssFg(string gpu) => Regex.IsMatch(gpu, @"\bRTX\s*(?:20[5-8]0|30[5-9]0)(?=\b|TI|SUPER)", RegexOptions.IgnoreCase);
    public static bool PrefersPresetK(string gpu) => Regex.IsMatch(gpu, @"\bRTX\s*(?:20|30)\d{2}", RegexOptions.IgnoreCase);
}

public static class Game
{
    internal static string PromptChoice(string? choice) =>
        choice is "keys" or "xbox" or "playstation" ? choice : "auto";

    internal static string PromptStyle(string input, string? choice) =>
        // Even with keyboard mapping off, both engines can see fallback keyboard
        // input before the first physical pad action. Never show keys in pad mode.
        input == "pad" ? (choice == "playstation" ? "playstation" : "xbox") : PromptChoice(choice);

    public static ProcessStartInfo Engine(string root, string game, string console, string input, string gpu,
        string monitorMode = "off", string prompts = "auto")
    {
        if (!LocalFiles.GameExists(game)) throw new IOException("请选择包含 " + LocalFiles.GameExe + " 的游戏目录。");
        if (console is not ("series-s" or "series-x") || input is not ("mnk" or "auto" or "pad"))
            throw new InvalidDataException("启动选项无效。");
        var bin = Path.Combine(root, "bin");
        var exe = Path.Combine(bin, "larp.exe");
        if (!File.Exists(exe)) throw new IOException("请先部署 LARP。");
        if (new Installer(root).MissingRuntimeFiles()) throw new IOException("LARP 运行文件不完整，请先校验并修复。");
        var cfg = IniFile.Read(Path.Combine(root, "options.ini"), "");
        var fps = FrameRates.Read(root, cfg);
        var budget = cfg.GetValueOrDefault("stream_budget", "default");
        if (!FrameRates.Valid(fps) || !Picture.ValidStreamBudget(budget))
            throw new InvalidDataException("options.ini 中的帧率或流式加载预算无效。");
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("LARP_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        var env = start.Environment;
        env["LARP_CACHE_DIR"] = Path.Combine(root, "cache");
        env["LARP_DATA_DIR"] = Path.Combine(root, "data");
        env["LARP_DLSS_PATH"] = Path.Combine(bin, "dlss");
        env["LARP_FSR_PATH"] = Path.Combine(bin, "fsr");
        var platform = GraphicsAdapters.Installed(root);
        if (platform == GpuPlatform.Amd)
        {
            var version = cfg.GetValueOrDefault("fsr_fg_version", "default");
            if (version != "default")
            {
                if (!Regex.IsMatch(version, @"\A[0-9]+(?:\.[0-9]+){0,2}\z")) throw new InvalidDataException("FSR 插帧版本无效。");
                env["LARP_FSR_FG_VERSION"] = version;
            }
        }
        else if (Hardware.PrefersPresetK(gpu)) env["LARP_DLSS_PRESET"] = "K";
        env["LARP_FRAME_RATE"] = fps;
        env["LARP_DISPLAY_MODE"] = "borderless";
        env["LARP_PERF_OVERLAY"] = PerformanceMode.NativePanel(monitorMode);
        env["LARP_DS_TRIGGERS"] = "1";
        env["LARP_PROMPTS"] = PromptStyle(input, prompts);
        // LARP 1.3.1 follows the last device only when BOTH are auto. Direct
        // camera control remains a separate switch. Set auto explicitly so
        // an inherited DARNER_CONTROLS or a previous F10 value cannot win.
        env["LARP_CONTROLS"] = input == "mnk" && env["LARP_PROMPTS"] == "auto" ? "auto" : input;
        env["LARP_TRAINER"] = "1";
        int nativeLimit = Hardware.NativeDlssLimit(gpu);
        if (nativeLimit > 0 && platform != GpuPlatform.Amd)
        {
            // These explicit values take precedence over a previous card's F10 settings.
            env["LARP_MFG_UNLOCKER"] = "0";
            env["LARP_FG_BACKEND"] = "ngx";
            env["LARP_FRAME_GENERATOR"] = "dlss";
            var savedMode = Picture.ReadSettings(root).GetValueOrDefault("frame_generation", "default");
            var mode = Hardware.NativeDlssMode(savedMode, nativeLimit);
            if (mode != savedMode) env["LARP_FRAME_GENERATION"] = mode;
        }
        else CommunityDlssg.ConfigureLaunch(root, gpu, start);
        StoryTrainer.ConfigureLaunch(root, start);
        // Keep the inherited logging policy for other modules. A global
        // RUST_LOG=warn would otherwise hide every pipeline progress event.
        if (!env.TryGetValue("LARP_LOG", out var filter)) env.TryGetValue("RUST_LOG", out filter);
        if (!string.IsNullOrWhiteSpace(filter))
        {
            foreach (string module in new[] { "larp_gpu::pipeline::make", "larp_gpu::host" })
                if (!filter.Contains(module + "=", StringComparison.Ordinal)) filter += "," + module + "=info";
            env["LARP_LOG"] = filter;
        }
        if (input == "mnk") env["LARP_MOUSE_CAMERA"] = "direct";
        start.ArgumentList.Add("run");
        start.ArgumentList.Add(Path.Combine(game, LocalFiles.GameExe));
        start.ArgumentList.Add("--execute");
        start.ArgumentList.Add("--console");
        start.ArgumentList.Add(console);
        if (budget != "default") { start.ArgumentList.Add("--stream-budget"); start.ArgumentList.Add(budget); }
        start.ArgumentList.Add("--");
        start.ArgumentList.Add("-skipToIIS");
        return start;
    }

    // The worker owns the engine and the log for the entire game session. Only
    // the launch reply goes to the UI, so closing it never closes the game log.
    sealed record LaunchReply(int ProcessId, string? Error, string? LogName, string? NativeRoot);

    public static async Task<bool> Start(string root, string game, string console, string input, string monitorMode = "hardware",
        bool hudOnLeft = false, CancellationToken ct = default, Action? onStarted = null,
        Action<int, string>? onLog = null, Preferences? vodka = null, GyroOptions? gyro = null, string? prompts = null,
        GameplayOptions? gameplay = null)
    {
        ct.ThrowIfCancellationRequested();
        var id = Guid.NewGuid().ToString("N");
        // The actual engine gets its own working directory. The observer shouldn't
        // keep the installation directory open while it drains the final log.
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException("无法找到管理器。"))
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory, RedirectStandardOutput = true };
        GyroRuntime.SetRequest(start, gyro ?? vodka?.Gyro);
        (gameplay ?? vodka?.Gameplay ?? new GameplayOptions()).SetSprintRequest(start);
        var kind = vodka?.Engine ?? "vodka";
        var profile = vodka?.Profile(kind);
        start.Environment["LARP_MANAGER_NATIVE_RENDERER"] = kind == "continued" && vodka?.ContinuedNative == true ? "1" : "0";
        start.Environment["LARP_MANAGER_LAZY_PIPELINES"] = VodkaRuntime.SupportsLazy(kind) && profile?.VodkaLazyPipelines == true ? "1" : "0";
        start.Environment["LARP_MANAGER_VODKA_GUIDE"] = VodkaRuntime.UsesVodkaKeys(kind) && profile?.VodkaKeyGuideEnabled == true ? "1" : "0";
        if (vodka != null) game = Path.GetFullPath(game);
        string engineRoot = profile?.VodkaRoot ?? root;
        string name = vodka == null ? "LARP" : VodkaRuntime.NameFor(kind);
        foreach (var arg in new[] { vodka == null ? "--run-game" : "--run-" + kind, root, game, console, input, id, PerformanceMode.Normalize(monitorMode),
            hudOnLeft ? "left" : "right", "--report-start" }) start.ArgumentList.Add(arg);
        if (profile != null)
            foreach (var arg in new[] { engineRoot, profile.VodkaResolution, profile.VodkaFrames, profile.VodkaFps, profile.VodkaStreamBudget,
                         profile.VodkaFollowLarpKeys ? "larp" : "independent" })
                start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--prompts=" + PromptChoice(prompts ?? vodka?.ButtonPrompts));
        var started = DateTimeOffset.UtcNow;
        using var worker = Process.Start(start) ?? throw new IOException("无法启动游戏进程。");
        using var output = worker.StandardOutput;
        string? line = await output.ReadLineAsync(ct);
        if (line == null) throw new IOException($"{name} 启动进程未返回结果，请检查运行日志。");
        var reply = JsonSerializer.Deserialize<LaunchReply>(line) ?? throw new IOException($"未能读取 {name} 启动状态。");
        async Task FinishFailedStart()
        {
            // A failed start or early exit can be observed before the worker
            // finishes logging and releases the temporary mod mount.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await worker.WaitForExitAsync(cleanup.Token); }
            catch (OperationCanceledException) when (cleanup.IsCancellationRequested) { }
        }
        if (reply.Error != null)
        {
            await FinishFailedStart();
            throw new IOException(reply.Error);
        }
        Process engine;
        try { engine = Process.GetProcessById(reply.ProcessId); }
        catch (ArgumentException)
        {
            await FinishFailedStart();
            throw EngineCrash.Exit($"{name} 在显示画面前已退出，请查看运行日志。", engineRoot, reply.ProcessId, started, vodka != null);
        }
        using (engine)
        {
            onStarted?.Invoke();
            string? frameLog = null;
            if (reply.LogName is { } logName && Path.GetFileName(logName) == logName &&
                logName.EndsWith("-" + id[..8] + ".log", StringComparison.Ordinal))
            {
                string path = Path.Combine(engineRoot, "logs", logName);
                onLog?.Invoke(engine.Id, path);
                if (VodkaRuntime.IsPortable(kind) || reply.NativeRoot != null) frameLog = path;
            }
            try
            {
                return await GameWindow.WaitForGame(engine, ct, vodka: vodka != null && VodkaRuntime.UsesVodkaKeys(kind),
                    crashRoot: engineRoot, started: started, engine: name, frameLog: frameLog, nativeRoot: reply.NativeRoot);
            }
            catch (IOException) when (engine.HasExited)
            {
                await FinishFailedStart();
                throw;
            }
        }
    }

    public static int RunWorker(string[] args)
    {
        string prompts = "auto";
        const string prefix = "--prompts=";
        if (args.Length is 10 or 16 && args[^1].StartsWith(prefix, StringComparison.Ordinal))
        {
            prompts = args[^1][prefix.Length..];
            if (prompts != PromptChoice(prompts)) return 2;
            args = args[..^1];
        }
        bool isVodka = args.Length > 0 && VodkaRuntime.IsWorker(args[0]);
        if ((isVodka ? args.Length is not (14 or 15) : args.Length is < 6 or > 9) ||
            (isVodka && args.Length == 15 && args[14] is not ("larp" or "independent")) || !Guid.TryParseExact(args[5], "N", out _) ||
            args.Length >= 9 && args[8] != "--report-start") return 2;
        string monitorMode = args.Length >= 7 ? PerformanceMode.Normalize(args[6]) : "off";
        bool hudOnLeft = args.Length >= 8 && args[7] == "left";
        bool pending = args.Length >= 9;
        string? nativeRoot = null;
        string? nativeMenuSource = null;
        string? trainerKey = null;
        IReadOnlySet<string>? hookKeys = null;
        void Reply(int pid, string? error, string? logName = null)
        {
            if (!pending) return;
            pending = false;
            try { Console.WriteLine(JsonSerializer.Serialize(new LaunchReply(pid, error, logName, nativeRoot))); }
            catch (IOException) { /* The launcher closed while the runtime was preparing. */ }
        }
        IDisposable? trainerMount = null;
        try
        {
            string root = LocalFiles.BasePath(args[1]);
            var vodka = isVodka ? new VodkaRuntime(args[9], new Releases().Feed, args[0][6..]) : null;
            string game = LocalFiles.BasePath(args[2]);
            string engineRoot = vodka?.Root ?? root;
            if (vodka == null) new Installer(root).Recover();
            else
            {
                vodka.ValidateLocation(root, game);
                if (!vodka.Managed || !LocalFiles.GameExists(game)) throw new IOException($"请检查 {vodka.Name} 和游戏本体目录。");
            }
            string? engineVersion;
            GpuPlatform? platform;
            Process engine;
            StreamWriter writer;
            string log;
            string? menuWarning = null;
            using (var guard = LocalFiles.Lock(root))
            {
                using var runtimeLock = vodka?.Lock();
                LocalFiles.RequireStopped(root);
                var cards = GraphicsAdapters.Detect();
                ProcessStartInfo start;
                if (vodka != null)
                {
                    vodka.RequireStopped();
                    var card = VodkaRuntime.Card(cards);
                    if (VodkaRuntime.Unsupported(card, vodka.Engine) is {} issue) throw new IOException(issue);
                    var build = vodka.Installed() ?? throw new IOException($"请先部署 {vodka.Name}。");
                    if (!vodka.Ready(build)) throw new IOException($"{vodka.Name} 运行文件不完整，请先校验并修复。");
                    if (vodka.Engine == "anachronic" && !vodka.AnachronicPrepared(build, game))
                        throw new IOException("请先在「安装与恢复」中完成 Anachronic 首次准备。");
                    if (VodkaRuntime.NativeSetup(vodka.Engine,build.Tag) && !vodka.LmbPrepared(build,game))
                        throw new IOException("请先在「安装与恢复」完成 LMB 的首次准备。");
                    bool native = vodka.Engine == "continued" && Environment.GetEnvironmentVariable("LARP_MANAGER_NATIVE_RENDERER") == "1";
                    if (native && vodka.ContinuedNativeIssue(build,card) is {} reason) throw new IOException(reason);
                    SharedSaves.ConnectLocked(root, vodka, default);
                    start = vodka.Command(build, game, args[3], args[10], args[11], card!, args[4], monitorMode, args[12], args[13], prompts,
                        lazyPipelines: Environment.GetEnvironmentVariable("LARP_MANAGER_LAZY_PIPELINES") == "1", nativeRenderer:native);
                    if (native) nativeRoot = start.Environment["VODKA_NATIVE_ROOT"] ?? throw new IOException("无法确定 Native 运行目录。");
                    bool follow = args.Length == 15 ? args[14] == "larp" : Preferences.Load().Profile(vodka.Engine).VodkaFollowLarpKeys;
                    if (args[4] != "pad")
                        start.Environment[vodka.BindingsVariable] = VodkaBindings.ApplyLocked(root, vodka, args[4], follow);
                    start.RedirectStandardOutput = start.RedirectStandardError = true;
                    LocalFiles.NoLinks(vodka.CacheFor(build));
                    Directory.CreateDirectory(vodka.CacheFor(build));
                    if (VodkaRuntime.SupportsTrainer(build, vodka.Engine)) StoryTrainer.UpgradeEnabledLocked(root, vodka);
                    if (vodka.UsesControlsIni) trainerMount = vodka.PreparePortable(root, build, start);
                    else StoryTrainer.PrepareVodka(root, vodka, build, start,
                        args[4] != "pad" && Environment.GetEnvironmentVariable("LARP_MANAGER_VODKA_GUIDE") == "1");
                    if (!vodka.UsesControlsIni && start.Environment.ContainsKey(StoryTrainer.LaunchVariable) && start.Environment.ContainsKey("LARP_MFG_UNLOCKER"))
                    {
                        try
                        {
                            hookKeys = TrainerMenuKey.ViceHookKeys(root);
                            trainerKey = TrainerMenuKey.Read(root, vodka.Engine, native).Key;
                        }
                        catch (InvalidDataException) { trainerKey = TrainerMenuKey.Default; } // Leave unsupported settings encodings intact.
                    }
                    if (!vodka.UsesControlsIni) menuWarning = VodkaRuntime.PrepareCommunityFrames(start, trainerKey, hookKeys);
                    if (nativeRoot != null && start.Environment.ContainsKey("LARP_MFG_UNLOCKER"))
                    {
                        nativeMenuSource = vodka.ContinuedMenuSource(build);
                        menuWarning ??= VodkaRuntime.PrepareContinuedNativeMenu(nativeRoot, trainerKey, nativeMenuSource, hookKeys);
                    }
                    engineVersion = vodka.Name + " " + build.Tag + (vodka.Engine == "continued" ? native ? " Native" : " Legacy" : "");
                    platform = card!.Platform;
                }
                else
                {
                    platform = GraphicsAdapters.Installed(root) ?? cards.FirstOrDefault()?.Platform;
                    var gpu = cards.FirstOrDefault(c => c.Platform == platform)?.Name ?? "";
                    StoryTrainer.UpgradeEnabledLocked(root, null);
                    start = Engine(root, game, args[3], args[4], gpu, monitorMode, prompts);
                    CommunityDlssg.PrepareForLaunch(root, start);
                    trainerMount = StoryTrainer.PrepareForLaunch(root, start);
                    engineVersion = LocalFiles.VersionAt(root);
                }
                string? motion = GyroRuntime.Configure(start, isVodka);
                foreach (var folder in isVodka ? new[] { "logs", "data" } : new[] { "logs", "data", "cache" })
                {
                    string path = Path.Combine(engineRoot, folder);
                    LocalFiles.NoLinks(path); Directory.CreateDirectory(path);
                }
                log = Path.Combine(engineRoot, "logs", $"manager-{DateTime.Now:yyyyMMdd-HHmmss}-{args[5][..8]}.log");
                writer = new StreamWriter(new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
                if (motion != null) writer.WriteLine(motion);
                try { engine = Process.Start(start) ?? throw new IOException("无法启动 " + Path.GetFileName(start.FileName)); }
                catch { writer.Dispose(); throw; }
            }
            using (writer)
            using (engine)
            {
                writer.WriteLine($"{DateTime.Now:O}  {engineVersion}  {args[3]}  {args[4]}  PID {engine.Id}");
                string target = engine.StartInfo.Environment.TryGetValue("LARP_FRAME_RATE", out var fps) ? fps + " FPS" : "游戏设置";
                writer.WriteLine($"基础帧率目标 {target} · {engine.StartInfo.FileName}");
                var launch = engine.StartInfo.Environment;
                writer.WriteLine($"按键提示 · {launch["LARP_PROMPTS"]} · {(isVodka ? "LARP_MNK=" + launch["LARP_MNK"] : "LARP_CONTROLS=" + launch["LARP_CONTROLS"])}");
                if (isVodka && args[4] != "pad")
                    writer.WriteLine(vodka!.Name + " 键位文件 · " + engine.StartInfo.Environment[vodka.BindingsVariable]);
                if (trainerMount != null || vodka != null && engine.StartInfo.Environment.ContainsKey("LARP_MODS_DIR"))
                    writer.WriteLine($"已通过 {(vodka?.Name ?? "LARP")} 原生插件目录请求加载故事模式修改器。");
                else if (vodka == null && StoryTrainer.Enabled(root) && !StoryTrainer.Supports(engineVersion))
                    writer.WriteLine($"LARP {engineVersion} 尚未通过修改器兼容性验证，本次跳过加载。已保留启用状态和个人设置。");
                bool community = engine.StartInfo.Environment.ContainsKey("LARP_MFG_UNLOCKER_DLL");
                bool vodkaCommunity = vodka is { UsesControlsIni:false } && engine.StartInfo.Environment.ContainsKey("LARP_MFG_UNLOCKER");
                if (vodkaCommunity)
                {
                    var env = engine.StartInfo.Environment;
                    writer.WriteLine($"{vodka!.Name} 已请求社区 DLSS-G {env["LARP_FRAME_GENERATION"]}，超分 {env["LARP_UPSCALER"]}，Reflex {env["LARP_REFLEX"]}。菜单及加载画面可能暂停插帧。");
                    if (menuWarning != null) writer.WriteLine(menuWarning);
                }
                else if (community)
                    writer.WriteLine($"已选择社区 DLSS-G {CommunityDlssg.Version} · NVIDIA Streamline 2.14.16");
                else if (engine.StartInfo.Environment.TryGetValue("LARP_FG_BACKEND", out var backend) && backend == "ngx")
                    writer.WriteLine("本机使用 NVIDIA 官方 NGX 帧生成后端，插帧开关由画面设置决定。");
                var gate = new object();
                var reportedNotices = new HashSet<string>(StringComparer.Ordinal);
                void WriteLine(string line) { lock (gate) writer.WriteLine(line); }
                WriteLine($"性能监控 {monitorMode} · LARP_PERF_OVERLAY={PerformanceMode.NativePanel(monitorMode)}");
                async Task Pump(StreamReader stream)
                {
                    while (await stream.ReadLineAsync().ConfigureAwait(false) is string line)
                    {
                        string? notice = vodkaCommunity ? VodkaRuntime.FrameNotice(line) :
                            community ? CommunityDlssg.RuntimeNotice(line) : null;
                        if (nativeRoot != null && vodkaCommunity && line.Trim() == "Starting the game.")
                        {
                            try { notice = VodkaRuntime.PrepareContinuedNativeMenu(nativeRoot, trainerKey, nativeMenuSource, hookKeys); }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                            { notice = "未能设置 Native 插帧菜单快捷键。" + ex.Message; }
                        }
                        lock (gate)
                        {
                            writer.WriteLine(line);
                            if (notice != null && reportedNotices.Add(notice)) writer.WriteLine(notice);
                        }
                    }
                }
                var output = Pump(engine.StandardOutput);
                var errors = Pump(engine.StandardError);
                Reply(engine.Id, null, Path.GetFileName(log));
                var exited = engine.WaitForExitAsync();
                var finished = Task.WhenAll(output, errors, exited);
                bool hardware = PerformanceMode.ShowsHardware(monitorMode);
                string? bindings = vodka is { UsesControlsIni:false } && args[4] != "pad" && Environment.GetEnvironmentVariable("LARP_MANAGER_VODKA_GUIDE") == "1"
                    ? engine.StartInfo.Environment["LARP_MNK_BINDINGS"] : null;
                if (bindings!=null) WriteLine($"{vodka!.Name} 键位对照 · F2 打开或收起，重新打开时读取本次启动的键位文件。");
                if (hardware || bindings!=null)
                {
                    try { HardwareHud.RunWhile(engine.Id, finished, WriteLine, platform, hudOnLeft, hardware, bindings,
                        vodka is { Portable: true } || nativeRoot != null ? log : null, nativeRoot); }
                    catch (Exception ex) { WriteLine("无法启动游戏面板。"+ex.Message); }
                }
                finished.GetAwaiter().GetResult();
                writer.WriteLine($"{DateTime.Now:O}  exit {engine.ExitCode}");
                return engine.ExitCode;
            }
        }
        catch (Exception e)
        {
            Reply(0, e.Message);
            return 1;
        }
        finally { trainerMount?.Dispose(); }
    }
}
