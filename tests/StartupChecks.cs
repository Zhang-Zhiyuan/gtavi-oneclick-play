using System.Diagnostics;
using LarpManager;

internal static class StartupChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    static void EngineRootChecks(string home)
    {
        var prefs = new Preferences();
        string parent = Path.Combine(home, "engines");
        string[] engines = { "larp", "vodka", "continued", "reborn", "anachronic", "clancy", "lmb", "tequila", "emu" };
        bool Allowed(string engine, string path)
        {
            try { prefs.ValidateEngineRoot(engine, path); return true; }
            catch (IOException) { return false; }
        }
        foreach (string owner in engines)
        {
            string root = Path.Combine(parent, owner);
            if (owner == "larp") prefs.InstallRoot = root;
            else prefs.Profile(owner).VodkaRoot = root;
            Check(Allowed(owner, root) && Allowed(owner, Path.Combine(root, "new")) &&
                  engines.Where(key => key != owner).All(key =>
                      !Allowed(key, root.ToUpperInvariant() + Path.DirectorySeparatorChar) &&
                      !Allowed(key, Path.Combine(root, "builds", "empty")) &&
                      !Allowed(key, parent) && Allowed(key, root + "-other") && Allowed(key, "")),
                $"{owner} reserves only its own directory tree against every other engine");
            if (owner == "larp") prefs.InstallRoot = "";
            else prefs.Profile(owner).VodkaRoot = "";
            Check(engines.All(key => Allowed(key, root)), $"clearing {owner} releases its directory");
        }
    }

    internal static void Run(string home)
    {
        EngineRootChecks(home);
        string native = Path.Combine(home, "native"), generation = Guid.NewGuid().ToString("N");
        Check(NativeGameProcess.Matches(native,Path.Combine(native,generation,"larp.exe")) &&
            !NativeGameProcess.Matches(native,Path.Combine(native+"-other",generation,"larp.exe")) &&
            !NativeGameProcess.Matches(native,Path.Combine(native,"tools","larp.exe")) &&
            !NativeGameProcess.Matches(native,Path.Combine(native,generation,"hustler.exe")),
            "only the renderer from the selected native generation can own the game window");
        Check(GameWindow.IsInputIndicator("UAC_InputIndicatorOverlayWnd") &&
              GameWindow.IsInputIndicator("UAC Input Indicator") &&
              !GameWindow.IsInputIndicator("sgaWindowClass") &&
              !GameWindow.IsInputIndicator("IME") &&
              !GameWindow.IsInputIndicator("UAC_InputIndicatorOverlayWndOther"),
            "both engines limit startup suppression to the two input indicator classes");
        Check(!GameWindow.HasRenderedFrame("Americas") &&
              !GameWindow.HasRenderedFrame("Americas | LarpCity v1.3.1 60 fps 0 draws/frame") &&
              GameWindow.HasRenderedFrame("Americas | LarpCity v1.3.1 60 fps 11 draws/frame") &&
              GameWindow.HasRenderedFrame("Americas | larp 27 fps 36.5 ms/frame 6933 draws/frame"),
            "real engine titles require a nonzero draw count on the game window");
        string root = Path.Combine(home, "Larp");
        var hostPath = Path.Combine(home, "portable.log");
        var host = new HostFrameLog(hostPath);
        string sample = "INFO tequila_gpu::host: 30.0 fps, 33.3 ms/frame (0.2 ms preparing), 11 draws/frame; dropped per frame: 0";
        File.WriteAllText(hostPath, sample);
        Check(host.Read(0) == null, "portable startup waits for a complete host sample");
        File.AppendAllText(hostPath, "\n");
        Check(host.Read(1000) == "基础帧率  30.0 FPS   33.3 ms", "TEQUILA base rate comes from this session when the title is missing");
        File.AppendAllText(hostPath, sample.Replace("11 draws", "0 draws") + "\n");
        Check(host.Read(2000) == null, "no startup confirmation for zero draws");
        File.AppendAllText(hostPath, sample.Replace("tequila_gpu", "larp_gpu") + "\n");
        Check(host.Read(3000) != null && host.Read(16000) == null, "LMB rate expires when rendering stops");
        File.WriteAllText(hostPath, "other: 30.0 fps, 33.3 ms/frame (0 ms), 11 draws/frame;\n");
        Check(host.Read(18000) == null, "truncated or foreign data cannot confirm startup");
        File.AppendAllText(hostPath, "INFO larp_gpu::host: 20.0 fps, 50.0 ms/frame, 5123 draws/frame\r\n");
        Check(host.Read(19000) == "基础帧率  20.0 FPS   50.0 ms", "Anachronic compact base rate without a trailing semicolon");
        File.AppendAllText(hostPath, sample.Replace("tequila_gpu", "clancy_gpu") + "\n");
        Check(host.Read(20000) == "基础帧率  30.0 FPS   33.3 ms", "Clancy session log reports the base rate");
        var progress = new PipelineProgress();
        string statusLog = Path.Combine(home, "session.log");
        LocalFiles.Text(statusLog, "larp_gpu::pipeline::make: pipelines: previous creations queued=83867 other=0\n");
        progress.Poll(statusLog);
        Check(!progress.Ready && progress.Text.Contains("排队"), "initial queue is not presented as a fixed total");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: skipped (5113 being");
        progress.Poll(statusLog);
        File.AppendAllText(statusLog, " made)\n");
        progress.Poll(statusLog);
        Check(!progress.Ready && progress.Text.Contains(5113.ToString("N0")), "partial lines yield the next live pipeline count");
        File.AppendAllText(statusLog, "INFO \x1b[32mlarp_gpu::host\x1b[0m: 11 draws/frame; 0 without a host pipeline (5107 being made)\n");
        progress.Poll(statusLog, TimeSpan.FromMinutes(4));
        Check(progress.Text.Contains("少 6 条") && progress.Text.Contains("4 分钟") && !progress.Ready,
            "draw calls while compiling do not mean the menu accepts input");
        progress.Poll(statusLog, TimeSpan.FromMinutes(5));
        Check(progress.Text.Contains("未收到新进度") && progress.Text.Contains(5107.ToString("N0")) && !progress.Ready,
            "idle log shows last sample rather than claiming live compilation");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: skipped (5118 being made)\n");
        progress.Poll(statusLog, TimeSpan.FromMinutes(5));
        Check(progress.Text.Contains("多 11 条") && !progress.Text.Contains("未收到新进度") && !progress.Text.Contains('%'),
            "new work clears the stale warning without a made-up percentage");
        File.WriteAllText(statusLog, "INFO larp_gpu::host: skipped (0 being made)\n");
        progress.Poll(statusLog);
        Check(progress.Text.Length == 0 && !progress.Ready, "log truncation discards the prior launch's last sample");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: skipped (6 being made)\n");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: skipped (0 being made)\n");
        progress.Poll(statusLog);
        Check(!progress.Ready && progress.Text.Contains("等待"), "zero pending alone does not assert input readiness");
        File.AppendAllText(statusLog, "INFO larp_gpu::pipeline::make: pipelines: every queued one is made, the title gets its input made=84429\n");
        progress.Poll(statusLog);
        Check(!progress.Ready && progress.Text.Contains("接收输入"), "menu input does not finish scene pipeline tracking");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: 11 draws/frame; 0 without a host pipeline (0 being made)\n");
        progress.Poll(statusLog,TimeSpan.FromMinutes(2));
        Check(!progress.Ready && progress.Text.Length == 0, "idle menus do not report a stalled compiler");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: 1 draws/frame; 0 without a host pipeline (21976 being made)\n");
        progress.Poll(statusLog,TimeSpan.FromMinutes(3));
        Check(!progress.Ready && progress.Text.Contains("场景") && progress.Text.Contains(21976.ToString("N0")) &&
              !progress.Text.Contains("比上次"), "first world queue does not compare with menu counts");
        File.AppendAllText(statusLog, "INFO larp_gpu::host: skipped (0 being made)\n");
        progress.Poll(statusLog,TimeSpan.FromMinutes(4));
        Check(!progress.Ready && progress.Text.Contains("等待") && !progress.Text.Contains("接收输入"),
            "an empty world queue still waits for the engine's phase confirmation");
        const string phases = "INFO larp_gpu::pipeline::make: pipelines: the title's render phases are built, it was held until every queued pipeline was made queued_at_its_start=0 ms=0\n";
        File.AppendAllText(statusLog,phases);
        progress.Poll(statusLog,TimeSpan.FromMinutes(5));
        Check(progress.Ready && progress.Text.Contains("场景图形管线已就绪"), "world phase completion ends tracking");
        string tequilaLog = Path.Combine(home, "tequila.log");
        LocalFiles.Text(tequilaLog, File.ReadAllText(statusLog).Replace("larp_gpu::","tequila_gpu::"));
        var tequila = new PipelineProgress();
        tequila.Poll(tequilaLog);
        Check(tequila.Ready, "TEQUILA pipeline markers complete scene tracking");
        string emuLog = Path.Combine(home, "emu.log");
        LocalFiles.Text(emuLog, File.ReadAllText(statusLog).Replace("larp_gpu::","xbox_gpu::"));
        var emu = new PipelineProgress();
        emu.Poll(emuLog);
        Check(emu.Ready, "EMU-XBOX pipeline markers complete scene tracking");
        var warm = new PipelineProgress();
        warm.Poll(statusLog);
        Check(warm.Ready, "a warm start can report menu and scene completion in a single read");
        string crash = EngineCrash.Log(root);
        Check(EngineCrash.Latest(root) == null, "missing crash history is normal");
        var now = DateTimeOffset.UtcNow;
        var header = $"unix time {now.ToUnixTimeSeconds()}, process 12345\r\n";
        var gpu = header + "larp: host GPU failure: device removed: (0x887a0006)\r\n";
        var exception = header + "larp: unhandled exception 0x80000003 at test.dll+0x1234\r\n";
        LocalFiles.Text(crash, new string('x', 70000) + "\r\n" + gpu);
        Check(EngineCrash.Latest(root) is { Gpu: true, Code: "0x887A0006" }, "bounded history read detects actual GPU failure format");
        File.AppendAllText(crash, exception);
        Check(EngineCrash.Latest(root) is { Gpu: false, Code: "0x80000003" } last &&
            !last.Description().Contains("test.dll") && !last.Description(true).Contains("原目录"),
            "newest exception decoded without exposing raw engine details or assuming a first-launch failure");
        File.AppendAllText(crash, exception.Replace("test.dll+0x1234", "larp-image-b99f876b74d4a77f.dll+0x19f4f58"));
        Check(EngineCrash.Exit("exit", root, 12345, now, true).Message.Contains("原目录") &&
            !EngineCrash.Exit("exit", root, 12345, now).Message.Contains("原目录"),
            "reproduced first-launch signature suggests a same-directory retry only in VODKA");
        Check(EngineCrash.Exit("exit", root, 12345, now).Message.Contains("0x80000003") &&
            EngineCrash.Exit("exit", root, 12345, now.AddSeconds(1)).Message == "exit" &&
            EngineCrash.Exit("exit", root, 12346, now).Message == "exit", "only matching PID and launch time explain an early exit");
        File.AppendAllText(crash, header + "larp: unhandled exception 0x80");
        Check(EngineCrash.Latest(root) == null, "a partial final crash does not revive a previous entry");
        using (File.Open(crash, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Check(EngineCrash.Exit("exit", root, 12345, now).Message == "exit", "locked log does not mask the original startup error");
        var probe=Path.Combine(home,"exit-probe");
        var probeLog=Path.Combine(probe,"logs","manager-20261216-224735-1234abcd.log");
        string session=$"{now.AddMinutes(-2):O}  VODKA v0.7.6  series-x  pad  PID 8864\r\n";
        string final=$"{now.AddMinutes(-1):O}  exit -1073740791\r\n";
        LocalFiles.Text(EngineCrash.Log(probe),"");
        foreach (var renderer in new[] { "Native", "Legacy" })
        {
            LocalFiles.Text(probeLog,session.Replace("VODKA v0.7.6","Vodka Continued v1.1.5 "+renderer)+final);
            Check(EngineCrash.LatestReport(probe,"Vodka Continued").Contains("0xC0000409"),
                "Continued exit code includes renderer "+renderer);
        }
        LocalFiles.Text(probeLog,session+"private detail "+new string('x',9000)+"\r\n"+final);
        foreach (string name in new[]{"LMB","TEQUILA","EMU-XBOX","Vodka Continued","Vodka Reborn","Anachronic","Clancy"})
        {
            LocalFiles.Text(probeLog,session.Replace("VODKA",name)+final);
            Check(EngineCrash.LatestReport(probe,name).Contains("0xC0000409") &&
                !EngineCrash.LatestReport(probe,true).Contains("0xC0000409"), name+" exit belongs to its own log");
        }
        LocalFiles.Text(probeLog,session+"private detail "+new string('x',9000)+"\r\n"+final);
        var report=EngineCrash.LatestReport(probe,true);
        Check(report.Contains("0xC0000409") && report.Contains(Path.GetFileName(probeLog)) && !report.Contains("private") &&
            !EngineCrash.LatestReport(probe,false).Contains("0xC0000409"),"empty crash history falls back to the right engine's exit code without exposing log content");
        Check(EngineCrash.Exit("exit",probe,8864,now,true).Message=="exit","historical exit codes cannot explain a new launch");
        LocalFiles.Text(probeLog,session+final.TrimEnd());
        Check(!EngineCrash.LatestReport(probe,true).Contains("退出码"),"partial final line cannot be a completed exit");
        LocalFiles.Text(probeLog,session+final.Replace("-1073740791","0"));
        Check(!EngineCrash.LatestReport(probe,true).Contains("退出码"),"clean exit is not an incident");
        LocalFiles.Text(probeLog,session.Replace("VODKA ","")+final.Replace("-1073740791","7"));
        Check(EngineCrash.LatestReport(probe,false).Contains("退出码 7"),"LARP process exit retains its short code");
        LocalFiles.Text(EngineCrash.Log(probe),exception);
        Check(EngineCrash.LatestReport(probe,false).Contains("0x80000003"),"a real engine report takes priority over the process log");
        string game = Path.Combine(home, "game");
        string bin = Directory.CreateDirectory(Path.Combine(root, "bin")).FullName;
        LocalFiles.Text(Path.Combine(game, LocalFiles.GameExe), "fixture");
        LocalFiles.Text(Path.Combine(root, "BUILD.txt"), "LarpCity v1.3.0 Windows NVIDIA");
        // This executable rejects the game arguments immediately without opening a window.
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(bin, "larp.exe"));
        string? policy = Environment.GetEnvironmentVariable("RUST_LOG");
        try
        {
            Environment.SetEnvironmentVariable("RUST_LOG", "warn");
            var start = Game.Engine(root, game, "series-s", "mnk", "NVIDIA GeForce RTX 2080 Ti");
            Check(start.Environment["LARP_LOG"] == "warn,larp_gpu::pipeline::make=info,larp_gpu::host=info",
                "quiet parent logging keeps the two pipeline status channels visible");
        }
        finally { Environment.SetEnvironmentVariable("RUST_LOG", policy); }
        void Start() => Game.Start(root, game, "series-s", "mnk", "off").GetAwaiter().GetResult();
        string? error = null;
        try { Start(); } catch (IOException ex) { error = ex.Message; }
        Check(error != null && error.Contains("LARP") && error.Contains("退出") && error.Contains("日志"),
            "a real worker detects an engine exit before the first frame and points to the log");
        string log = Directory.GetFiles(Path.Combine(root, "logs"), "manager-*.log").Single();
        // The UI can observe the exit before the worker has drained both pipes
        // and released its log. Wait for the final, closed file before cleanup.
        bool LogComplete()
        {
            try { return File.ReadAllText(log).Contains("  exit "); }
            catch (IOException) { return false; }
        }
        Check(SpinWait.SpinUntil(LogComplete, 5000),
            "engine exit is recorded after the launcher stops observing it");
        using (var owner = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--wait-for-eof")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!)
        using (var observer = Process.GetProcessById(owner.Id))
        {
            owner.StandardInput.Close();
            if (!owner.WaitForExit(10000)) throw new TimeoutException("The exit fixture did not finish");
            foreach(bool isVodka in new[]{false,true})
            try
            {
                GameWindow.WaitForGame(observer, vodka: isVodka).GetAwaiter().GetResult();
                throw new Exception("An exited engine was accepted");
            }
            catch (IOException ex)
            {
                Check(ex.Message.Contains("退出") && ex.Message.Contains("日志") && ex.Message.Contains(isVodka?"VODKA":"LARP"),
                    (isVodka?"VODKA":"LARP")+" attached by PID reports early exit without needing the owning process handle");
            }
        }
        error = null;
        try { Game.Start(root, game, "bad-console", "mnk", "off").GetAwaiter().GetResult(); }
        catch (IOException ex) { error = ex.Message; }
        Check(error == "启动选项无效。", "the worker preserves localized validation errors before process creation");
        Directory.Move(root,root+".released");
        Directory.Move(root+".released",root);
        Check(Directory.Exists(root),"a failed worker releases the installation directory before reporting failure");
        using var process = Process.GetCurrentProcess();
        LocalFiles.Text(crash, exception.Replace("process 12345", "process " + process.Id));
        try
        {
            GameWindow.WaitForGame(process, timeout: TimeSpan.Zero, crashRoot: root, started: now).GetAwaiter().GetResult();
            throw new Exception("Missed the crash recorded by the live fixture");
        }
        catch (IOException ex)
        {
            Check(ex.Message.Contains("0x80000003") && !process.HasExited,
                "a live process which recorded a matching crash is not reported as compiling");
        }
        Check(!GameWindow.WaitForGame(process, timeout: TimeSpan.Zero, vodka: false).GetAwaiter().GetResult(),
            "LARP without a rendered frame is reported as still loading at timeout");
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(100);
        try
        {
            GameWindow.WaitForGame(process, cancel.Token, TimeSpan.FromSeconds(2), vodka: false).GetAwaiter().GetResult();
            throw new Exception("Still waiting after cancellation");
        }
        catch (OperationCanceledException)
        {
            Check(!process.HasExited, "stop waiting leaves the observed process running");
        }
        Check(!GameWindow.HasRenderedFrame("Americas | LarpCity 60 fps 16.7 ms/frame 0 draws/frame") &&
            GameWindow.HasRenderedFrame("Americas | LarpCity v1.3.0-manager-keys-nvidia 60 fps 16.7 ms/frame 1 draws/frame"),
            "the LARP title must contain a positive draw count");
    }
}
