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
    public static ProcessStartInfo Engine(string root, string game, string console, string input, string gpu, string monitorMode = "off")
    {
        if (!LocalFiles.GameExists(game)) throw new IOException("请选择包含 " + LocalFiles.GameExe + " 的游戏目录。");
        if (console is not ("series-s" or "series-x") || input is not ("mnk" or "auto"))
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
        var start = new ProcessStartInfo(ManagedRuntime.EnginePath(root, exe, fps))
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
        env["LARP_PROMPTS"] = "auto";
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
        if (input == "mnk")
        {
            env["LARP_CONTROLS"] = "mnk";
            env["LARP_PROMPTS"] = "keys";
            env["LARP_MOUSE_CAMERA"] = "direct";
        }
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
    sealed record LaunchReply(int ProcessId, string? Error, string? LogName);

    public static async Task<bool> Start(string root, string game, string console, string input, string monitorMode = "hardware",
        bool hudOnLeft = false, CancellationToken ct = default, Action? onStarted = null,
        Action<int, string>? onLog = null)
    {
        ct.ThrowIfCancellationRequested();
        var id = Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException("无法找到管理器。"))
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root, RedirectStandardOutput = true };
        foreach (var arg in new[] { "--run-game", root, game, console, input, id, PerformanceMode.Normalize(monitorMode),
            hudOnLeft ? "left" : "right", "--report-start" }) start.ArgumentList.Add(arg);
        var started = DateTimeOffset.UtcNow;
        using var worker = Process.Start(start) ?? throw new IOException("无法启动游戏进程。");
        using var output = worker.StandardOutput;
        string? line = await output.ReadLineAsync(ct);
        if (line == null) throw new IOException("LARP 启动进程未返回结果，请检查运行日志。");
        var reply = JsonSerializer.Deserialize<LaunchReply>(line) ?? throw new IOException("未能读取 LARP 启动状态。");
        if (reply.Error != null) throw new IOException(reply.Error);
        Process engine;
        try { engine = Process.GetProcessById(reply.ProcessId); }
        catch (ArgumentException)
        {
            throw EngineCrash.Exit("LARP 在显示画面前已退出，请查看运行日志。", root, reply.ProcessId, started);
        }
        using (engine)
        {
            onStarted?.Invoke();
            if (reply.LogName is { } logName && Path.GetFileName(logName) == logName &&
                logName.EndsWith("-" + id[..8] + ".log", StringComparison.Ordinal))
                onLog?.Invoke(engine.Id, Path.Combine(root, "logs", logName));
            return await GameWindow.WaitForGame(engine, ct, vodka: false, crashRoot: root, started: started);
        }
    }

    public static int RunWorker(string[] args)
    {
        if (args.Length is < 6 or > 9 || !Guid.TryParseExact(args[5], "N", out _) ||
            args.Length == 9 && args[8] != "--report-start") return 2;
        string monitorMode = args.Length >= 7 ? PerformanceMode.Normalize(args[6]) : "off";
        bool hudOnLeft = args.Length >= 8 && args[7] == "left";
        bool pending = args.Length == 9;
        void Reply(int pid, string? error, string? logName = null)
        {
            if (!pending) return;
            pending = false;
            try { Console.WriteLine(JsonSerializer.Serialize(new LaunchReply(pid, error, logName))); }
            catch (IOException) { /* The launcher closed while the runtime was preparing. */ }
        }
        TrainerSpawns? trainerSpawns = null;
        try
        {
            string root = LocalFiles.BasePath(args[1]);
            new Installer(root).Recover();
            Process engine;
            StreamWriter writer;
            string log;
            using (var guard = LocalFiles.Lock(root))
            {
                LocalFiles.RequireStopped(root);
                var cards = GraphicsAdapters.Detect();
                var platform = GraphicsAdapters.Installed(root) ?? cards.FirstOrDefault()?.Platform;
                var gpu = cards.FirstOrDefault(c => c.Platform == platform)?.Name ?? "";
                var start = Engine(root, LocalFiles.BasePath(args[2]), args[3], args[4], gpu, monitorMode);
                if (ManagedRuntime.IsEngine(root, start.FileName)) ManagedRuntime.Prepare(root);
                CommunityDlssg.PrepareForLaunch(root, start);
                StoryTrainer.PrepareForLaunch(root, start);
                start.Environment.Remove(TrainerSpawns.Variable);
                foreach (var folder in new[] { "logs", "data", "cache" })
                {
                    string path = Path.Combine(root, folder);
                    LocalFiles.NoLinks(path); Directory.CreateDirectory(path);
                }
                log = Path.Combine(root, "logs", $"manager-{DateTime.Now:yyyyMMdd-HHmmss}-{args[5][..8]}.log");
                writer = new StreamWriter(new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
                if (start.Environment.TryGetValue(StoryTrainer.LaunchVariable, out var trainerOn) && trainerOn == "1")
                {
                    try { trainerSpawns = new TrainerSpawns(StoryTrainer.Folder(root), start, Guid.ParseExact(args[5], "N")); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    { writer.WriteLine("快捷领取武器未连接，可使用修改器主菜单。" + ex.Message); }
                }
                try { engine = Process.Start(start) ?? throw new IOException("无法启动 larp.exe。"); }
                catch { writer.Dispose(); throw; }
            }
            using (writer)
            using (engine)
            {
                writer.WriteLine($"{DateTime.Now:O}  {LocalFiles.VersionAt(root)}  {args[3]}  {args[4]}  PID {engine.Id}");
                writer.WriteLine($"基础帧率目标 {engine.StartInfo.Environment["LARP_FRAME_RATE"]} FPS · {engine.StartInfo.FileName}");
                bool community = engine.StartInfo.Environment.ContainsKey("LARP_MFG_UNLOCKER_DLL");
                if (community)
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
                        string? notice = community ? CommunityDlssg.RuntimeNotice(line) : null;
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
                var spawned = trainerSpawns?.RunUntilExit(exited, WriteLine) ?? Task.CompletedTask;
                var finished = Task.WhenAll(output, errors, exited, spawned);
                if (PerformanceMode.ShowsHardware(monitorMode))
                {
                    try { HardwareHud.RunWhile(engine.Id, finished, WriteLine, GraphicsAdapters.Installed(root), hudOnLeft); }
                    catch (Exception ex) { WriteLine("无法启动硬件监控。"+ex.Message); }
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
        finally { trainerSpawns?.Dispose(); }
    }
}
