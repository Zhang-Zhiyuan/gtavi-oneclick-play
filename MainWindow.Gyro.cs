using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace LarpManager;

public partial class MainWindow
{
    void SetupGyro()
    {
        Set(GyroMode, ("0", "关闭"), ("1", "按住左扳机（推荐）"), ("2", "双击左扳机并按住"), ("3", "左扳机 + 独立背键"));
        Set(GyroDamping, ("0", "灵敏"), ("1", "均衡"), ("2", "稳定"));
        Set(GyroHorizontal, ("0", "自动适应握姿"), ("1", "水平转向"), ("2", "左右侧倾"));
        static void Percent(ComboBox box, params int[] values) =>
            Set(box, values.Select(n => (n.ToString(CultureInfo.InvariantCulture), n + "%")).ToArray());
        Percent(GyroGain, 50, 75, 100, 125, 150, 200);
        Percent(GyroVertical, 50, 65, 80, 100, 125, 150);
        Percent(GyroOffset, 0, 8, 14, 18, 22, 26, 30);
        GyroMode.SelectionChanged += (_, _) => UpdateGyroHint();
        var options = prefs.Gyro?.Normalize() ?? new();
        Choose(GyroMode, options.Mode.ToString(CultureInfo.InvariantCulture));
        ShowGyroParameters(options);
        // A previous result only describes the tested options.
        foreach (var field in new[] { GyroMode, GyroGain, GyroDamping, GyroHorizontal, GyroVertical, GyroOffset })
            field.SelectionChanged += (_, _) => GyroResult.Visibility = Visibility.Collapsed;
        GyroFlipX.Click += (_, _) => GyroResult.Visibility = Visibility.Collapsed;
        GyroFlipY.Click += (_, _) => GyroResult.Visibility = Visibility.Collapsed;
    }

    void UpdateGyroHint()
    {
        string help = Value(GyroMode) switch
        {
            "1" => "按住 LT / L2 / ZL 微调，松开即停。开车刹车也会触发，常开车可选双击。",
            "2" => "轻点左扳机，0.42 秒内再次按住才启用体感。单次刹车不会触发。",
            "3" => "同时按住左扳机和任一独立背键。仅复制其他按键的背键无法单独识别。",
            _ => "关闭时仍可按左扳机检测体感，不会开启游戏内体感。只有普通 XInput 时无法读取体感，可尝试手柄支持的 Switch / NS 模式。"
        };
        GyroHint.Text = Value(GyroMode) == "0" ? help : "进游戏后松开左扳机，静置 1 秒校准。右摇杆转向，体感微调。" + help;
    }

    void ShowGyroParameters(GyroOptions o)
    {
        static void Pick(ComboBox box, int n) => Choose(box, n.ToString(CultureInfo.InvariantCulture));
        Pick(GyroGain, o.Gain);
        Pick(GyroVertical, o.Vertical);
        Pick(GyroOffset, o.Compensation);
        Pick(GyroHorizontal, o.Horizontal);
        Pick(GyroDamping, o.Damping);
        GyroFlipX.IsChecked = o.InvertX;
        GyroFlipY.IsChecked = o.InvertY;
    }

    GyroOptions ReadGyro()
    {
        static int Number(ComboBox box) => int.Parse(Value(box), CultureInfo.InvariantCulture);
        return new GyroOptions
        {
            Mode = Number(GyroMode), Gain = Number(GyroGain), Vertical = Number(GyroVertical),
            Compensation = Number(GyroOffset), Horizontal = Number(GyroHorizontal), Damping = Number(GyroDamping),
            InvertX = GyroFlipX.IsChecked == true, InvertY = GyroFlipY.IsChecked == true
        }.Normalize();
    }

    void GyroReset_Click(object sender, RoutedEventArgs e)
    {
        ShowGyroParameters(new());
        GyroResult.Visibility = Visibility.Collapsed;
    }

    async void GyroTest_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        await Work(async (progress, token) =>
        {
            GyroResult.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(RootBox.Text)) LocalFiles.RequireStopped(RootBox.Text);
            if (!string.IsNullOrWhiteSpace(VodkaRootBox.Text)) Vodka.RequireStopped();
            var options = ReadGyro();
            string gesture = options.Mode switch
            {
                2 => "轻点左扳机后立即再次按住，左右转动并上下抬压手柄",
                3 => "同时按住左扳机和独立背键，左右转动并上下抬压手柄",
                _ => "按住左扳机，左右转动并上下抬压手柄"
            };
            string message = "检测约 5 秒。请先松开左扳机，静置 1 秒，再" + gesture + "，不要碰右摇杆。";
            GyroResult.Text = message;
            GyroResult.Visibility = Visibility.Visible;
            progress.Report(new(message));
            try { GyroResult.Text = await GyroProbe.CheckAsync(options, token); }
            catch { GyroResult.Visibility = Visibility.Collapsed; throw; }
        }, "手柄检测完成，设置没有改变。", true);
    }
}
