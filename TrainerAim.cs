namespace LarpManager;

internal static partial class TrainerMenuKey
{
    internal const string FollowVariable = "GTAVI_ONECLICK_AIM_FOLLOW";
    const string FollowKey = "oneclick_aim_follow";
    // Kerosene's Remember Options identifies rows by their original English
    // titles. List options are restored by name first and index second.
    const string Assist = "remember.Aim Assist.";
    internal readonly record struct AimState(string? Follow, string? Shot, bool RememberOff, bool Direct, bool CustomTargets);

    static AimState ReadAim(Dictionary<string, string> cfg)
    {
        int List(string key, int fallback, params string[] labels)
        {
            if (!cfg.TryGetValue(Assist + key, out string? value)) return fallback;
            int bar = value.IndexOf('|');
            int named = bar < 0 ? -1 : Array.IndexOf(labels, value[(bar + 1)..]);
            if (named >= 0) return named;
            // Kerosene's fallback uses strtol(..., 10), including the numeric
            // prefix of a setting whose label was renamed or hand-annotated.
            int end = value.StartsWith('+') || value.StartsWith('-') ? 1 : 0;
            while (end < value.Length && char.IsAsciiDigit(value[end])) ++end;
            return int.TryParse(value.AsSpan(0, end), System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out int n) && n >= 0 && n < labels.Length ? n : fallback;
        }
        int mode = List("Mode", 0, "Off", "Silent Aim (Bullet)", "Silent Aim (Direct Hit)");
        string? follow = cfg.GetValueOrDefault(FollowKey);
        return new(follow is "head" or "chest" ? follow : null,
            mode == 0 ? null : List("Aim Part", 0, "Head", "Chest") == 1 ? "chest" : "head",
            Number(cfg.GetValueOrDefault("remember_options", ""), 1) == 0, mode == 2,
            mode != 0 && (List("Target Filter", 1, "Hostile Only", "Hostile, Police & Gangs", "All Living Peds") != 0 ||
                cfg.GetValueOrDefault(Assist + "Line-of-Sight Check") == "0"));
    }

    // Called under the shared install lock. A plain graphics save must never
    // reset in-game edits, including a user's Direct Hit or custom filters.
    internal static void StoreAim(string root, AimState before, string? follow, string? shot, Action saveProfile)
    {
        bool trackChanged = before.Follow != follow, shotChanged = before.Shot != shot;
        if (!trackChanged && !shotChanged) { saveProfile(); return; }
        if (follow is not (null or "chest" or "head") || shot is not (null or "chest" or "head"))
            throw new InvalidDataException("请选择有效的瞄准部位。");
        var trainer = StoryTrainer.Read(root);
        if (!trainer.HostHealthy || !trainer.Enabled) throw new IOException("请先启用或修复故事模式修改器。");
        string path = Settings(root);
        string original = Contents(path, out bool bom);
        bool exists = File.Exists(path);
        string text = exists ? RecoverVisualHeader(original, protect: false) : FreshSettings;
        var cfg = Values(text);
        var current = ReadAim(cfg);
        if ((trackChanged && before.Follow != current.Follow) ||
            (shotChanged && before with { Follow = current.Follow } != current))
            throw new IOException("游戏内的瞄准设置已更改，请重新读取后再保存。");
        if (trackChanged)
        {
            if (follow != null && !Read(root).QuickToolsEnabled) throw new IOException("请先在修改器中启用快捷工具。");
            text = WithSetting(text, FollowKey, follow ?? "off");
        }
        if (shotChanged)
        {
            if (shot != null && current.RememberOff)
                throw new IOException("请先在修改器「设置」中启用记住选项。");
            text = WithSetting(text, Assist + "Mode", shot == null ? "0|Off" : "1|Silent Aim (Bullet)");
            if (shot != null)
            {
                text = WithSetting(text, Assist + "Aim Part", shot == "head" ? "0|Head" : "1|Chest");
                text = WithSetting(text, Assist + "Target Filter", "0|Hostile Only");
                text = WithSetting(text, Assist + "Line-of-Sight Check", "1");
            }
        }
        Write(path, text, bom);
        try { saveProfile(); }
        catch
        {
            if (exists) Write(path, original, bom);
            else File.Delete(path);
            throw;
        }
    }
}
