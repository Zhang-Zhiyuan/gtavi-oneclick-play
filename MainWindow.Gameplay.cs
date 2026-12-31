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
        foreach (var box in new[] { AimFollow, AimShot })
        {
            Set(box, ("off", "关闭"), ("chest", "核心躯干（胸部）"), ("head", "头部"));
            Choose(box, "off");
            box.SelectionChanged += (_, _) => DescribeAim();
        }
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

    static string? Part(System.Windows.Controls.ComboBox box) => Value(box) is "chest" or "head" ? Value(box) : null;

    bool AimAvailable => TrainerSupported && trainerError == null && trainer.HostHealthy && trainer.Enabled;
    bool CanFollow => AimAvailable && trainerMenu.QuickToolsEnabled && trainer.Healthy;
    bool CanCorrect => AimAvailable && !trainerMenu.Aim.RememberOff;

    void DescribeAim()
    {
        var current = trainerMenu.Aim;
        AimFollow.IsEnabled = CanFollow;
        AimShot.IsEnabled = CanCorrect;
        if (!AimAvailable)
        {
            AimNote.Text = "这两项需要启用故事模式修改器。上方游戏自带的辅助瞄准仍可独立使用。";
            return;
        }
        string? tracking = Part(AimFollow), shots = Part(AimShot);
        var note = new List<string>();
        if (!CanFollow) note.Add("准星跟随需要启用一键玩快捷工具。");
        if (current.RememberOff) note.Add("修改器未开启「记住选项」，请在游戏内设置射击修正。");
        if (tracking != null && CanFollow)
            note.Add("徒步持枪时按住左扳机或鼠标右键瞄向敌人，松开即停止跟随。");
        if (shots != null && CanCorrect)
        {
            if (shots == current.Shot && (current.Direct || current.CustomTargets))
                note.Add("当前沿用修改器的自定义命中方式或筛选条件。更换部位将改用子弹模式、仅敌对和视线检测。");
            else note.Add("你开枪时会向圈内可见的敌人补发修正弹。修正弹未造成伤害时，修改器可能补算伤害。");
        }
        if (tracking != null && CanFollow && shots != null && CanCorrect)
        {
            if (tracking != shots) note.Add("跟随和射击修正的部位不同。");
            note.Add("两项独立选敌，可能选中不同目标。");
        }
        if (note.Count == 0) note.Add("两项可分别开启，均不会自动开火。键鼠和手柄通用。");
        note.Add("支持修改器的引擎共用，保存后下次进入剧情生效。");
        AimNote.Text = string.Concat(note);
    }

    void DescribeSprint()
    {
        if (SprintTrigger.SelectedIndex < 0) return;
        const string next = "各引擎共用，保存后下次启动游戏生效。";
        if (Value(SprintTrigger) != "tilt")
        {
            SprintNote.Text = "移动时按下左摇杆冲刺，推满只按所选速度移动。" + next;
            return;
        }

        string issue = TrainerNeedsPreparation ? "请先在「安装与恢复」完成引擎首次准备。" :
            !TrainerSupported ? "当前引擎版本不支持修改器。" :
            trainerError != null ? "无法确认修改器状态，请检查修改器设置。" :
            !trainer.Installed || !trainer.Enabled ? "请先在「故事模式修改器」启用修改器和快捷工具。" :
            trainer.QuickTools == TrainerQuickTools.Status.Conflict ? "请先解决快捷工具的同名文件冲突。" :
            !trainer.Healthy && !trainer.CanAutoUpgrade ? "请先在「故事模式修改器」更新或修复修改器和快捷工具。" :
            !trainerMenu.QuickToolsEnabled ? "请在修改器的「扩展 → 扩展设置」启用快捷工具。" :
            trainerMenu.PadCombo == null ? "请在「修改器设置」点「恢复修改器手柄输入」。" : "";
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
        void SaveProfile()
        {
            try { GameTextLanguage.Apply(next.InstallRoot, language, next.Gameplay); }
            catch (InvalidDataException ex) when (language == null && next.Gameplay.Managed)
            {
                throw new InvalidDataException(ex.Message + " 可将「步行与奔跑」和「辅助瞄准」都改成「保留游戏内设置」后重试。", ex);
            }
        }
        // Saving temporarily disables the entire panel, including enabled options.
        var old = trainerMenu.Aim;
        string? follow = CanFollow ? Part(AimFollow) : old.Follow;
        string? shot = CanCorrect ? Part(AimShot) : old.Shot;
        TrainerMenuKey.StoreAim(next.InstallRoot, old, follow, shot, SaveProfile);
        if (follow != old.Follow || shot != old.Shot)
            trainerMenu = trainerMenu with { Aim = new(follow, shot, old.RememberOff,
                shot == old.Shot && old.Direct, shot == old.Shot && old.CustomTargets) };
    }
}
