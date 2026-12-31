using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LarpManager;

public static class PerformanceMode
{
    public static string Normalize(string? mode) => mode is "off" or "mini" or "hardware" or "detailed" ? mode : "hardware";
    public static bool ShowsHardware(string mode) => mode is "hardware" or "detailed";
    public static string NativePanel(string mode) => mode switch { "mini" => "mini", "detailed" => "medium", _ => "off" };
}

// This window belongs to the launcher worker. It follows the foreground game's
// client area, and never takes focus or handles mouse input.
sealed class HardwareHud : Window
{
    readonly TextBlock output = new()
    {
        Foreground = Brushes.White, FontSize = 14, FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI")
    };
    readonly Viewbox panel;
    readonly GuideToggle toggle = new();
    readonly VodkaKeyGuide? launchGuide;
    Viewbox? guide;
    long nextHardware;
    readonly nint handle;
    static readonly Regex FrameTitle = new(@"\b(\d+(?:[.,]\d+)?)\s+fps\s+(\d+(?:[.,]\d+)?)\s+ms/frame\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    HostFrameLog? hostFrames;
    nint rateWindow;
    long nextSample;

    internal HardwareHud(string? bindings = null)
    {
        if (bindings!=null)
        {
            // Keep just the initial keyboard layout for VODKA's cached icon
            // labels. A missing or unfinished file can still be read on F2.
            try { if (VodkaBindings.Read(bindings) is { } text) launchGuide=new VodkaKeyGuide(text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { }
        }
        Title = "GTAVI 硬件监控";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;
        Content = panel = CreatePanel(output);
        handle = new WindowInteropHelper(this).EnsureHandle();
        const int extendedStyle = -20;
        const long transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var style = GetWindowLongPtrW(handle, extendedStyle).ToInt64();
        SetWindowLongPtrW(handle, extendedStyle, (nint)(style | transparent | toolWindow | noActivate));
    }

    internal static Viewbox CreatePanel(TextBlock text)
    {
        text.TextWrapping = TextWrapping.Wrap;
        return new Viewbox
        {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            Child = new Border
            {
                Width = 246, Background = new SolidColorBrush(Color.FromArgb(214, 14, 24, 25)),
                CornerRadius = new CornerRadius(5), Padding = new Thickness(11, 7, 11, 8), Child = text
            }
        };
    }

    internal static int FitPanel(Viewbox panel, int width, int height, uint dpi)
    {
        // Client bounds are pixels, WPF sizes are DIPs. Keep the top and bottom quarters clear.
        double scale = dpi == 0 ? 1 : dpi / 96.0;
        int margin = (int)Math.Round(12 * scale);
        panel.MaxWidth = Math.Max(1, width - 2 * margin) / scale;
        panel.MaxHeight = Math.Floor(height / 2.0) / scale;
        return margin;
    }

    public static void RunWhile(int gamePid, Task gameFinished, Action<string> log, GpuPlatform? platform, bool onLeft,
        bool hardware=true, string? bindings=null, string? frameLog=null, string? nativeRoot=null)
    {
        if (gameFinished.IsCompleted || (!hardware && bindings==null)) return;
        using var sensors = hardware ? new HardwareSensors(platform) : null;
        using var native = nativeRoot == null ? null : new NativeGameProcess(nativeRoot);
        var hud = new HardwareHud(bindings) { hostFrames = frameLog == null ? null : new(frameLog) };
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(bindings==null ? 250 : 32) };
        timer.Tick += (_, _) =>
        {
            if (gameFinished.IsCompleted) { frame.Continue = false; return; }
            try
            {
                nint foreground = GetForegroundWindow();
                int pid = gamePid;
                if (native != null)
                {
                    GetWindowThreadProcessId(foreground, out uint owner);
                    pid = native.Owns((int)owner) ? (int)owner : -1;
                }
                hud.Update(foreground, pid, sensors, onLeft, bindings, log);
            }
            catch (Exception ex) { log("游戏面板已结束。"+ex.Message); frame.Continue = false; }
        };
        try { timer.Start(); Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); hud.Close(); }
    }

    internal static (int X, int Y) SideOffset(int clientWidth, int clientHeight, int hudWidth, int hudHeight, int margin, bool onLeft)
    {
        int space = Math.Max(0, clientWidth - hudWidth);
        int inset = Math.Min(margin, space / 2);
        return (onLeft ? inset : space - inset, Math.Max(0, (clientHeight - hudHeight) / 2));
    }

    internal static string? ReadFrameRate(nint game, int gamePid, ref nint previous)
    {
        string? From(nint window)
        {
            if (window == 0) return null;
            GetWindowThreadProcessId(window, out uint owner);
            if (owner != gamePid) return null;
            var title = new StringBuilder(GameWindow.CaptionCapacity);
            if (GetWindowTextW(window, title, title.Capacity) == 0) return null;
            string caption = title.ToString();
            var match = FrameTitle.Match(caption);
            if (!match.Success) return null;
            // VODKA and the portable engines use other names, or none, but
            // append the same draw counter to the game's window title.
            if (window != game && !caption.Contains("LarpCity", StringComparison.OrdinalIgnoreCase) &&
                (!caption.Contains('|') || !GameWindow.HasRenderedFrame(caption))) return null;
            return $"基础帧率  {match.Groups[1].Value} FPS   {match.Groups[2].Value} ms";
        }

        if (From(game) is string primary) { previous = game; return primary; }
        if (previous != game && From(previous) is string cached) return cached;
        // Some LARP versions write the title's rendering rate to a different top-level window.
        nint found = 0;
        string? rate = null;
        EnumWindows((window, _) =>
        {
            if (window == game || From(window) is not string candidate) return true;
            found = window;
            rate = candidate;
            return false;
        }, 0);
        previous = found;
        return rate;
    }

    Viewbox? ReadGuide(string path, Action<string> log)
    {
        var source = Path.GetFileName(path).Equals("oneclick-larp-bindings.ini", StringComparison.OrdinalIgnoreCase)
            ? "跟随 LARP" : "独立键位";
        try
        {
            var data = new VodkaKeyGuide(VodkaBindings.Read(path) ?? "", launchGuide);
            if (data.F2Bound)
            {
                log("F2 已分配给游戏，暂停键位对照快捷键。");
                return null;
            }
            return VodkaGuidePanel.Create(data, source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            log("无法读取游戏键位。"+ex.Message);
            return VodkaGuidePanel.Create(null, source);
        }
    }

    internal void Update(nint game, int gamePid, HardwareSensors? sensors, bool onLeft, string? bindings,
        Action<string> log, Func<bool>? readGuideKey = null)
    {
        GetWindowThreadProcessId(game, out uint pid);
        if (pid != gamePid || !GetClientRect(game, out var rect) || rect.Right < 300 || rect.Bottom < 120)
        {
            toggle.Update(false,false);
            if (IsVisible) Hide();
            return;
        }
        long now = Environment.TickCount64;
        if (bindings != null && toggle.Update(true, readGuideKey?.Invoke() ?? GetAsyncKeyState(0x71)<0) && toggle.Open)
        {
            guide=ReadGuide(bindings,log);
            if (guide==null) toggle.Dismiss();
        }
        bool showGuide=toggle.Open && guide!=null;
        if (!showGuide && sensors==null) { if (IsVisible) Hide(); return; }
        var view=showGuide ? guide! : panel;
        if (Content != view)
        {
            Opacity=0;
            Content=view;
            nextSample=nextHardware=0;
        }
        else if (!showGuide && IsVisible && now<nextHardware) return;
        var origin = new ScreenPoint();
        if (!ClientToScreen(game, ref origin)) { if (IsVisible) Hide(); return; }
        if (bindings!=null) nextHardware=now+240;
        if (!showGuide && sensors!=null && (!IsVisible || now >= nextSample))
        {
            string fps = ReadFrameRate(game, gamePid, ref rateWindow) ?? hostFrames?.Read() ?? "基础帧率  等待数据 · F9 查看";
            output.Text = fps + Environment.NewLine + sensors.Read();
            nextSample = now + 1000;
        }
        uint dpi = GetDpiForWindow(handle);
        if (showGuide) VodkaGuidePanel.Fit(view,rect.Right,rect.Bottom,dpi);
        int margin = showGuide ? 0 : FitPanel(panel, rect.Right, rect.Bottom, dpi);
        if (!IsVisible) { Opacity = 0; Show(); }
        if (!view.IsMeasureValid || !IsMeasureValid || Opacity==0) UpdateLayout();
        if (!GetWindowRect(handle, out var bounds)) { Hide(); return; }
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        var (dx, dy) = showGuide ? ((rect.Right-width)/2,(rect.Bottom-height)/2)
            : SideOffset(rect.Right, rect.Bottom, width, height, margin, onLeft);
        int x = origin.X + dx, y = origin.Y + dy;
        if (bounds.Left != x || bounds.Top != y)
        {
            const uint noSize = 1, noActivate = 0x10;
            if (!SetWindowPos(handle, (nint)(-1), x, y, 0, 0, noSize | noActivate)) { Hide(); return; }
        }
        Opacity = width <= rect.Right && height <= rect.Bottom ? 1 : 0;
    }

    [StructLayout(LayoutKind.Sequential)] struct ScreenPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    delegate bool WindowVisitor(nint window, nint parameter);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit, nint parameter);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetWindowTextW(nint window, StringBuilder text, int capacity);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint window, ref ScreenPoint point);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll")] static extern nint SetWindowLongPtrW(nint window, int index, nint value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
}
