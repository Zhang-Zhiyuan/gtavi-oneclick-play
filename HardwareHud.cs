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
    readonly nint handle;
    static readonly Regex FrameTitle = new(@"\b(\d+(?:[.,]\d+)?)\s+fps\s+(\d+(?:[.,]\d+)?)\s+ms/frame\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    long nextSample;
    int lastX = int.MinValue, lastY = int.MinValue;

    HardwareHud()
    {
        Title = "GTAVI 硬件监控";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Width = 246;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;
        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(214, 14, 24, 25)),
            CornerRadius = new CornerRadius(5), Padding = new Thickness(11, 7, 11, 8), Child = output
        };
        handle = new WindowInteropHelper(this).EnsureHandle();
        const int extendedStyle = -20;
        const long transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        var style = GetWindowLongPtrW(handle, extendedStyle).ToInt64();
        SetWindowLongPtrW(handle, extendedStyle, (nint)(style | transparent | toolWindow | noActivate));
    }

    public static void RunWhile(int gamePid, Task gameFinished, Action<string> log, GpuPlatform? platform=null)
    {
        if (gameFinished.IsCompleted) return;
        using var sensors = new HardwareSensors(platform);
        var hud = new HardwareHud();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (gameFinished.IsCompleted) { frame.Continue = false; return; }
            try { hud.Update(gamePid, sensors); }
            catch (Exception ex) { log("硬件面板已结束。"+ex.Message); frame.Continue = false; }
        };
        try { timer.Start(); Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); hud.Close(); }
    }

    void Update(int gamePid, HardwareSensors sensors)
    {
        nint game = GetForegroundWindow();
        GetWindowThreadProcessId(game, out uint pid);
        if (pid != gamePid || !GetClientRect(game, out var rect) || rect.Right < 300 || rect.Bottom < 120)
        {
            if (IsVisible) Hide();
            return;
        }
        var corner = new ScreenPoint { X = rect.Right };
        if (!ClientToScreen(game, ref corner)) return;
        long now = Environment.TickCount64;
        if (!IsVisible || now >= nextSample)
        {
            var title = new StringBuilder(512);
            GetWindowTextW(game, title, title.Capacity);
            var rate = FrameTitle.Match(title.ToString());
            string fps = rate.Success ? $"游戏帧率  {rate.Groups[1].Value} FPS   {rate.Groups[2].Value} ms" : "游戏帧率  等待数据 · F9 查看";
            output.Text = fps + Environment.NewLine + sensors.Read();
            nextSample = now + 1000;
        }
        bool showing = !IsVisible;
        if (showing) { Opacity = 0; Show(); }
        uint dpi = GetDpiForWindow(handle);
        double scale = dpi == 0 ? 1 : dpi / 96.0;
        int width = GetWindowRect(handle, out var bounds) ? bounds.Right - bounds.Left : (int)Math.Ceiling(Width * scale);
        int margin = (int)Math.Round(12 * scale);
        int x = corner.X - width - margin, y = corner.Y + margin;
        if (showing || x != lastX || y != lastY)
        {
            const uint noSize = 1, noActivate = 0x10;
            if (SetWindowPos(handle, (nint)(-1), x, y, 0, 0, noSize | noActivate)) { lastX = x; lastY = y; }
        }
        if (showing) Opacity = 1;
    }

    [StructLayout(LayoutKind.Sequential)] struct ScreenPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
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
