using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal static class GameWindow
{
    // The runtime appends frame statistics after up to 512 original title characters.
    internal const int CaptionCapacity = 768;
    // LarpCity 1.3.1 and VODKA 0.7.0 both use the first visible top-level
    // window owned by the game when they bind the swap chain.
    // A Chinese IME can create two visible 50×50 helpers before the first present.
    const uint EventObjectShow = 0x8002;
    delegate bool Visitor(nint hwnd, nint unused);
    delegate void WindowEvent(nint hook, uint kind, nint hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor visit, nint unused);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(nint hwnd, StringBuilder name, int length);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(nint hwnd, StringBuilder text, int length);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(nint hwnd, int mode);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first, uint last, nint module, WindowEvent callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);

    internal static bool HasRenderedFrame(string title) =>
        Regex.IsMatch(title, @"(?<![\w.,])[1-9][0-9,]* draws/frame\b", RegexOptions.CultureInvariant);

    internal static bool IsInputIndicator(string windowClass) =>
        windowClass is "UAC_InputIndicatorOverlayWnd" or "UAC Input Indicator";

    // Called on the launcher's dispatcher, which delivers out-of-context window events.
    internal static async Task<bool> WaitForGame(Process process, CancellationToken ct = default, TimeSpan? timeout = null,
        bool vodka = true, string? crashRoot = null, DateTimeOffset started = default, string? engine = null, string? frameLog = null,
        string? nativeRoot = null)
    {
        uint pid = (uint)process.Id;
        using var native = nativeRoot == null ? null : new NativeGameProcess(nativeRoot);
        var frames = frameLog == null ? null : new HostFrameLog(frameLog);
        bool presented = false;
        void Inspect(nint hwnd)
        {
            if (hwnd == 0 || GetWindowThreadProcessId(hwnd, out uint owner) == 0 ||
                native == null && owner != pid || !IsWindowVisible(hwnd)) return;
            var name = new StringBuilder(128);
            GetClassName(hwnd, name, name.Capacity);
            string windowClass = name.ToString();
            if (native != null && (windowClass != "sgaWindowClass" && !IsInputIndicator(windowClass) || !native.Owns((int)owner))) return;
            if (IsInputIndicator(windowClass))
            {
                ShowWindowAsync(hwnd, 0);
                return;
            }
            if (windowClass != "sgaWindowClass") return;
            var title = new StringBuilder(CaptionCapacity);
            GetWindowText(hwnd, title, title.Capacity);
            presented |= HasRenderedFrame(title.ToString()) || frames?.Read() != null;
        }
        WindowEvent onShow = (_,_,hwnd,obj,child,_,_) => { if (obj == 0 && child == 0) Inspect(hwnd); };
        nint hook = SetWinEventHook(EventObjectShow, EventObjectShow, 0, onShow, pid, 0, 0);
        var timer = Stopwatch.StartNew();
        TimeSpan nextCheck = TimeSpan.Zero;
        try
        {
            while (!process.HasExited)
            {
                EnumWindows((hwnd,_) => { Inspect(hwnd); return true; }, 0);
                ct.ThrowIfCancellationRequested();
                if (presented && !process.HasExited) return true;
                // Some engine errors leave a live process without a game window.
                // Report that session's record without closing the process.
                if (crashRoot != null && timer.Elapsed >= nextCheck)
                {
                    var crash = await Task.Run(() => EngineCrash.ForSession(crashRoot, process.Id, started), ct);
                    ct.ThrowIfCancellationRequested();
                    if (crash != null)
                        throw new IOException($"{(engine ?? (vodka ? "VODKA" : "LARP"))} 启动异常。{crash.Description(vodka)} 请确认游戏退出后再试。");
                    nextCheck = timer.Elapsed.Add(TimeSpan.FromSeconds(2));
                }
                if (timer.Elapsed >= (timeout ?? TimeSpan.FromSeconds(60))) return false;
                await Task.Delay(timer.Elapsed.TotalSeconds < 15 ? 30 : 150, ct);
            }
            // A process attached by PID can disappear before we obtain its
            // exit code. The worker still writes it to the session log.
            string code = "";
            try { code = $"（退出码 {EngineCrash.ExitCode(process.ExitCode)}）"; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            throw EngineCrash.Exit($"{(engine ?? (vodka ? "VODKA" : "LARP"))} 在显示画面前已退出{code}，请查看运行日志。",
                crashRoot, process.Id, started, vodka);
        }
        finally { if (hook != 0) UnhookWinEvent(hook); GC.KeepAlive(onShow); }
    }
}
