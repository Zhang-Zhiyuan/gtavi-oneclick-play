namespace LarpManager;

public partial class MainWindow
{
    void SetupGameplay()
    {
        var options = prefs.Gameplay.Normalize();
        Set(MovementSpeed, ("run", "普通跑步 · Run"),
            ("jog", "慢跑 · Jog"), ("fast", "快走 · Fast Walk"), ("walk", "步行 · Walk"), ("keep", "保留游戏内设置"));
        Set(SprintTrigger, ("press", "按下左摇杆（LS / L3）"), ("tilt", "推满左摇杆（自动冲刺）"));
        Set(Targeting, ("lock", "自动锁定 · Lock-On"), ("partial", "部分辅助 · Partial"),
            ("free", "自由瞄准 · Free Aim"), ("keep", "保留游戏内设置"));
        Set(AimStrength, ("4", "4 · 最强"), ("3", "3"), ("2", "2"), ("1", "1"), ("0", "0"),
            ("keep", "保留游戏内设置"));
        Choose(MovementSpeed, options.Movement);
        Choose(SprintTrigger, options.SprintTrigger);
        Choose(Targeting, options.Targeting);
        Choose(AimStrength, options.Strength);
        Targeting.SelectionChanged += (_, _) => DescribeGameplay();
        MovementSpeed.SelectionChanged += (_, _) => DescribeGameplay();
        SprintTrigger.SelectionChanged += (_, _) => DescribeSprint();
        DescribeGameplay();
    }

    GameplayOptions ReadGameplay() => new(Value(MovementSpeed), Value(Targeting), Value(AimStrength), Value(SprintTrigger));

    void DescribeSprint()
    {
        if (SprintTrigger.SelectedIndex < 0) return;
        const string next = "两套引擎共用，保存后下次启动游戏生效。";
        if (Value(SprintTrigger) != "tilt")
        {
            SprintNote.Text = "移动时按下左摇杆冲刺，推满只按所选速度移动。" + next;
            return;
        }

        string issue = !TrainerSupported ? "当前引擎版本不支持修改器。" :
            trainerError != null ? "无法确认修改器状态，请检查修改器设置。" :
            !trainer.Installed || !trainer.Enabled ? "请先在「故事模式修改器」启用修改器和快捷工具。" :
            trainer.QuickTools == TrainerQuickTools.Status.Conflict ? "请先解决快捷工具的同名文件冲突。" :
            !trainer.Healthy && !trainer.CanAutoUpgrade ? "请先在「故事模式修改器」更新或修复修改器和快捷工具。" :
            !trainerMenu.QuickToolsEnabled ? "请在修改器的「扩展 → 扩展设置」启用快捷工具。" : "";
        SprintNote.Text = issue.Length > 0 ? issue + "自动冲刺不可用时，请按下左摇杆冲刺。" :
            "徒步时推到约八成并保持约 0.12 秒可冲刺，回中再推可再次触发。驾驶或瞄准时不触发。" + next;
    }

    void DescribeGameplay()
    {
        var options = ReadGameplay();
        AimStrength.IsEnabled = options.UsesAssistance;
        string aim = AimStrength.IsEnabled ? "手柄和键鼠共用瞄准设置，直接鼠标视角的辅助效果取决于引擎。" : "";
        GameplayNote.Text = options.Managed
            ? aim + "保存或启动时同步所选设置，跳过「保留游戏内设置」的项目。"
            : "由游戏管理移动速度和辅助瞄准。";
    }

    void StoreGameProfile(Preferences next)
    {
        string selection = Value(TextLanguage);
        string? language = selection != "keep" && selection != loadedTextLanguage ? selection : null;
        try { GameTextLanguage.Apply(next.InstallRoot, language, next.Gameplay); }
        catch (InvalidDataException ex) when (language == null && next.Gameplay.Managed)
        {
            throw new InvalidDataException(ex.Message + " 可将「步行与奔跑」和「辅助瞄准」都改成「保留游戏内设置」后重试。", ex);
        }
    }
}
