namespace LarpManager;

public partial class MainWindow
{
    void SetupGameplay()
    {
        var options = prefs.Gameplay.Normalize();
        Set(MovementSpeed, ("run", "推满即跑 · Run"), ("jog", "慢跑 · Jog"), ("fast", "快走 · Fast Walk"),
            ("walk", "步行 · Walk"), ("keep", "保留游戏内设置"));
        Set(Targeting, ("lock", "自动锁定 · Lock-On"), ("partial", "部分辅助 · Partial"),
            ("free", "自由瞄准 · Free Aim"), ("keep", "保留游戏内设置"));
        Set(AimStrength, ("4", "4 · 最强"), ("3", "3"), ("2", "2"), ("1", "1"), ("0", "0"),
            ("keep", "保留游戏内设置"));
        Choose(MovementSpeed, options.Movement);
        Choose(Targeting, options.Targeting);
        Choose(AimStrength, options.Strength);
        Targeting.SelectionChanged += (_, _) => DescribeGameplay();
        MovementSpeed.SelectionChanged += (_, _) => DescribeGameplay();
        DescribeGameplay();
    }

    GameplayOptions ReadGameplay() => new(Value(MovementSpeed), Value(Targeting), Value(AimStrength));

    void DescribeGameplay()
    {
        var options = ReadGameplay();
        AimStrength.IsEnabled = options.UsesAssistance;
        string movement = options.Movement == "run" ? "轻推慢走，推满奔跑。战斗移动速度保持不变。" : "";
        string aim = AimStrength.IsEnabled ? "手柄和键鼠共用瞄准设置，直接鼠标视角的辅助效果取决于引擎。" : "";
        GameplayNote.Text = options.Managed
            ? movement + aim + "每次保存或启动时同步到游戏。"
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
