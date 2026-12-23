using System.Globalization;

namespace LarpManager;

// Stored once per launcher. "keep" means don't write that preference to the game.
public sealed record GameplayOptions(string Movement = "run", string Targeting = "lock", string Strength = "4",
    string SprintTrigger = "press")
{
    // 1.0.2.1's Gameplay menu writes these integer fields under Controls.
    // The adjacent Combat Movement Speed and Lock-On Time are separate options.
    internal const string MovementKey = "$0x8bbdfc6f";
    internal const string TargetKey = "$0x18a3fb95";
    internal const string StrengthKey = "$0xf1e7bcb2";

    // 1.18.17 encoded the full-stick trigger as a special case of native Run.
    internal GameplayOptions Normalize() => new(
        Movement == "sprint" ? "run" : Movement is "run" or "jog" or "fast" or "walk" or "keep" ? Movement : "keep",
        Targeting is "lock" or "partial" or "free" or "keep" ? Targeting : "keep",
        Strength is "0" or "1" or "2" or "3" or "4" or "keep" ? Strength : "keep",
        Movement == "sprint" || SprintTrigger == "tilt" ? "tilt" : "press");

    internal bool Managed => Movement != "keep" || Targeting != "keep";
    internal bool UsesAssistance => Targeting is "lock" or "partial";

    // The trigger belongs to the launcher. Never put it in the game's profile.
    internal const string SprintVariable = "GTAVI_ONECLICK_PAD_SPRINT";
    internal void SetSprintRequest(System.Diagnostics.ProcessStartInfo worker)
    {
        if (Normalize().SprintTrigger == "tilt") worker.Environment[SprintVariable] = "1";
        else worker.Environment.Remove(SprintVariable);
    }

    internal void Write(GameProfileJson json)
    {
        if (Normalize() != this) throw new InvalidDataException("请选择有效的移动与瞄准选项。");
        if (Movement != "keep")
            json.SetControl(GameProfileJson.Accessibility, MovementKey, Movement switch
            {
                "walk" => 0, "fast" => 1, "jog" => 2, "run" => 3, _ => throw new InvalidDataException()
            });
        if (Targeting != "keep")
            json.SetControl(GameProfileJson.Targeting, TargetKey, Targeting switch
            {
                "lock" => 0, "partial" => 1, "free" => 2, _ => throw new InvalidDataException()
            });
        if (UsesAssistance && Strength != "keep")
            json.SetControl(GameProfileJson.Targeting, StrengthKey, int.Parse(Strength, CultureInfo.InvariantCulture));
    }
}
