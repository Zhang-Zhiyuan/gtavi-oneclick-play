using System.Diagnostics;
using LarpManager;

internal static class StartupChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run(string home)
    {
        string root = Path.Combine(home, "Larp");
        string game = Path.Combine(home, "game");
        string bin = Directory.CreateDirectory(Path.Combine(root, "bin")).FullName;
        LocalFiles.Text(Path.Combine(game, LocalFiles.GameExe), "fixture");
        LocalFiles.Text(Path.Combine(root, "BUILD.txt"), "LarpCity v1.3.0 Windows NVIDIA");
        // This executable rejects the game arguments immediately without opening a window.
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(bin, "larp.exe"));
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
            try
            {
                GameWindow.WaitForGame(observer, vodka: false).GetAwaiter().GetResult();
                throw new Exception("An exited engine was accepted");
            }
            catch (IOException ex)
            {
                Check(ex.Message.Contains("退出") && ex.Message.Contains("日志"),
                    "a launcher attached by PID reports early exit without needing the owning process handle");
            }
        }
        error = null;
        try { Game.Start(root, game, "bad-console", "mnk", "off").GetAwaiter().GetResult(); }
        catch (IOException ex) { error = ex.Message; }
        Check(error == "启动选项无效。", "the worker preserves localized validation errors before process creation");
        using var process = Process.GetCurrentProcess();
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
