using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

public static class Hardware
{
    public static bool SupportsDlss(string gpu) => Regex.IsMatch(gpu, @"\bRTX(?=\b|\d)", RegexOptions.IgnoreCase);
    public static bool SupportsDlssFg(string gpu) => Regex.IsMatch(gpu, @"\bRTX\s*[45]0[5-9]0(?=\b|TI|SUPER)", RegexOptions.IgnoreCase);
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
        if (GraphicsAdapters.Installed(root) == GpuPlatform.Amd)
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
        CommunityDlssg.ConfigureLaunch(root, gpu, start);
        StoryTrainer.ConfigureLaunch(root, start);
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

    static string ReadyEvent(string id) => @"Local\LarpManagerStart-" + id;
    static string FailurePath(string id) => Path.Combine(Path.GetTempPath(), "LarpManagerStart-" + id + ".txt");

    public static async Task Start(string root, string game, string console, string input, string monitorMode = "hardware", bool hudOnLeft = false)
    {
        var id = Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, ReadyEvent(id));
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new IOException("无法找到管理器。"))
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = root };
        foreach (var arg in new[] { "--run-game", root, game, console, input, id, PerformanceMode.Normalize(monitorMode), hudOnLeft ? "left" : "right" }) start.ArgumentList.Add(arg);
        using var worker = Process.Start(start) ?? throw new IOException("无法启动游戏进程。");
        await Task.Run(() =>
        {
            while (!ready.WaitOne(150))
            {
                if (!worker.HasExited) continue;
                if (ready.WaitOne(0)) return;
                var failure = FailurePath(id);
                string reason = File.Exists(failure) ? File.ReadAllText(failure) : "启动进程已退出。";
                if (File.Exists(failure)) File.Delete(failure);
                throw new IOException(reason);
            }
        });
    }

    public static int RunWorker(string[] args)
    {
        if (args.Length is < 6 or > 8 || !Guid.TryParseExact(args[5], "N", out _)) return 2;
        string monitorMode = args.Length >= 7 ? PerformanceMode.Normalize(args[6]) : "off";
        bool hudOnLeft = args.Length == 8 && args[7] == "left";
        try
        {
            string root = LocalFiles.BasePath(args[1]);
            new Installer(root).Recover();
            Process engine;
            StreamWriter writer;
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
                foreach (var folder in new[] { "logs", "data", "cache" })
                {
                    string path = Path.Combine(root, folder);
                    LocalFiles.NoLinks(path); Directory.CreateDirectory(path);
                }
                string log = Path.Combine(root, "logs", $"manager-{DateTime.Now:yyyyMMdd-HHmmss}-{args[5][..8]}.log");
                writer = new StreamWriter(new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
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
                if (EventWaitHandle.TryOpenExisting(ReadyEvent(args[5]), out var signal))
                    using (signal) signal.Set();
                var finished = Task.WhenAll(output, errors, engine.WaitForExitAsync());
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
            try { File.WriteAllText(FailurePath(args[5]), e.Message); } catch (IOException) { }
            return 1;
        }
    }
}
