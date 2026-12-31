using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal static partial class TrainerMenuKey
{
    internal const string Default = "Home";
    // Menu choices common to LarpCity and VODKA. The launcher uses F2 for the guide.
    static readonly Dictionary<int, string> Keys = new()
    {
        [0x24] = Default, [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x2e] = "Delete", [0x91] = "Scroll Lock", [0x13] = "Pause", [0x6a] = "Num *",
        [0x6f] = "Num /", [0x6d] = "Num -", [0x6b] = "Num +",
        [0x70] = "F1", [0x72] = "F3", [0x73] = "F4", [0x7a] = "F11", [0x7b] = "F12"
    };
    internal static IEnumerable<string> Choices => Keys.Values;
    internal const string DefaultPad = "RB + 十字键左";
    internal readonly record struct Menu(string Key, bool QuickToolsEnabled, string? PadCombo = DefaultPad,
        int PadWindow = 150, int WeaponCount = 0, bool ExplicitF2 = false, AimState Aim = default)
    {
        internal string PadHint => PadCombo == null ? "修改器已关闭手柄输入，仍可用键盘操作。"
            : !PadCombo.Contains('+') ? $"Xbox 手柄按 {PadCombo} 打开或收起菜单。A 确认，B 返回。"
            : $"Xbox 手柄同时按 {PadCombo} 打开或收起菜单" +
              (PadWindow > 0 ? $"，两键间隔不超过 {PadWindow} 毫秒。" : "。") + "A 确认，B 返回。";
    }
    // Order and names match Kerosene's padComboName/FromName. RB+Right belongs to ViceMenu.
    static readonly string[] PadButtons = ["LB","RB","LT","RT","LS","RS","View","Menu","A","B","X","Y","Up","Down","Left","Right"];
    static string PadCombo(string raw)
    {
        var parts = raw.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length is not (1 or 2)) return DefaultPad;
        var names = PadButtons.Where(b => parts.Contains(b, StringComparer.OrdinalIgnoreCase)).ToArray();
        // Kerosene 0.15 accepts a single button, except the menu controls,
        // analog triggers and either half of ViceMenu's RB+Right shortcut.
        if (names.Length != parts.Length || names is ["RB","Right"] or ["A" or "B" or "Menu" or "LT" or "RT" or "RB" or "Right"])
            return DefaultPad;
        return string.Join(" + ", names.Select(b => b switch
        {
            "Up" => "十字键上", "Down" => "十字键下", "Left" => "十字键左", "Right" => "十字键右", _ => b
        }));
    }

    // Ini::geti uses strtol(base 0), so a numeric prefix also counts. These
    // settings need only the sign, zero and a window clamped to 400 ms.
    static int Number(string raw, int fallback)
    {
        var match = Regex.Match(raw, @"^([+-]?)(0[xX][0-9a-fA-F]+|0[0-7]*|[1-9][0-9]*)");
        if (!match.Success) return fallback;
        string digits = match.Groups[2].Value;
        int radix = digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : digits[0] == '0' ? 8 : 10;
        int value = 0;
        foreach (char c in digits.AsSpan(radix == 16 ? 2 : 0))
            value = Math.Min(400, value * radix + Uri.FromHex(c));
        return match.Groups[1].Value == "-" ? -value : value;
    }
    static readonly string[] Other = ["clean_key", "ghost_key", "noclip_key", "first_person_key", "waypoint_key",
        "undo_teleport_key", "auto_drive_key", "vehicle_jump_key", "restore_character_key", "spooner_key",
        "search_key", "favorites_key", "favorite_row_key", "noclip_faster_key", "noclip_slower_key", "screenshot_key"];
    // Kerosene 0.15.0 falls back to Victory for unrecognized executable names,
    // including Clancy and EMU-XBOX. It tries the menu default (F7) before kSpare.
    static readonly string[] VictoryAutomatic = ["F7", "F5", "F4", "F12", "F11", "F8", "F3", "F6", "F9", "F10", "F1", "F2",
        "Home", "End", "Page Up", "Page Down", "Delete", "Pause", "Scroll Lock"];
    static bool EngineReserved(string? key) => key is "F5" or "F6" or "F7" or "F8" or "F9" or "F10";
    static readonly string[] Automatic = VictoryAutomatic.Where(key => !EngineReserved(key)).ToArray();
    // Hotkeys with a nonzero VODKA default, in Kerosene's allocation order.
    static readonly (string Name, string DefaultKey)[] VodkaDefaults =
    [
        ("menu_key", "F4"), ("clean_key", "F3"), ("ghost_key", "F2"), ("noclip_key", "F11"),
        ("first_person_key", "F12"), ("spooner_key", "F1"), ("favorite_row_key", "=")
    ];
    static readonly Dictionary<int,string> CustomKeys = new(Keys)
    {
        [0x2d] = "Insert",
        [0x71] = "F2", [0x69] = "Num 9", [0x6e] = "Num .", [0xba] = ";", [0xde] = "'", [0xbc] = ",",
        [0xbe] = ".", [0xbf] = "/", [0xdb] = "[", [0xdd] = "]", [0xbb] = "="
    };
    static TrainerMenuKey()
    {
        foreach (char c in "BCEFGHIJKLMNOPQRTUVXYZ0123456789") CustomKeys[c] = c.ToString();
        for (int n = 5; n <= 10; ++n) CustomKeys[0x6f + n] = "F" + n;
    }
    static string? Normalize(string? raw, bool victory = false)
    {
        if (raw == null) return null;
        string? result;
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            int end = 2;
            while (end < raw.Length && Uri.IsHexDigit(raw[end])) ++end;
            result = int.TryParse(raw.AsSpan(2, end - 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int vk)
                ? CustomKeys.GetValueOrDefault(vk) : null;
        }
        else result = CustomKeys.Values.FirstOrDefault(key => key.Equals(raw, StringComparison.OrdinalIgnoreCase));
        return !victory && EngineReserved(result) ? null : result;
    }
    internal static bool MatchesVirtualKey(string? menuKey, int vk) =>
        menuKey != null && CustomKeys.TryGetValue(vk, out var key) && key.Equals(menuKey, StringComparison.OrdinalIgnoreCase);
    // ViceHook consumes these keys before Kerosene sees them. Its own file
    // lives beside ViceHook.dll, separate from the menu's settings.ini.
    internal static HashSet<string> ViceHookKeys(string root)
    {
        string path = Path.Combine(StoryTrainer.Folder(root), "mods", "ViceHook.ini");
        LocalFiles.NoLinks(path);
        var cfg = IniFile.Read(path, "keys");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (Normalize(cfg.GetValueOrDefault("console_key"), victory: true) is string console) keys.Add(console);
        var reload = cfg.GetValueOrDefault("reload_key", "Insert");
        if (!reload.Equals("none", StringComparison.OrdinalIgnoreCase))
            keys.Add(Normalize(reload, victory: true) ?? "Insert");
        return keys;
    }
    static string Settings(string root) => Path.Combine(StoryTrainer.Folder(root), "mods", "Kerosene", "settings.ini");
    // Kerosene 0.10.1's visual settings writer prepends this header directly to
    // the first assignment. Its INI implementation retains unknown keys in order.
    const string VisualHeader = "Kerosene settings";
    internal const string GuardKey = "oneclick_visual_ini_guard";
    internal const string Defaults = GuardKey + "=1\nlanguage=zh-CN\nmenu_key=Home\n";
    static readonly Regex FirstSetting = new(@"^(?<indent>[ \t]*)(?<key>[^#;\[ \t\r\n=][^\r\n=]*?)[ \t]*=", RegexOptions.Multiline);
    static bool UnsupportedEncoding(string text) => text.Contains('\0') ||
        text.StartsWith("\u00ff\u00fe", StringComparison.Ordinal) || text.StartsWith("\u00fe\u00ff", StringComparison.Ordinal);
    static string RecoverVisualHeader(string text, bool protect)
    {
        // ViceHook accepts single-byte encodings and UTF-8. Leave an unsupported wide-character file intact.
        if (UnsupportedEncoding(text)) return text;
        var first = FirstSetting.Match(text);
        var key = first.Groups["key"];
        string name = key.Value;
        int prefix = 0;
        while (name.AsSpan(prefix).StartsWith(VisualHeader, StringComparison.Ordinal)) prefix += VisualHeader.Length;
        if (prefix > 0 && prefix < name.Length && name[prefix..].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'))
        {
            text = text.Remove(key.Index, prefix);
            name = name[prefix..];
        }
        if (!protect || name == GuardKey) return text;
        int lf = text.IndexOf('\n');
        string eol = lf > 0 && text[lf-1] == '\r' ? "\r\n" : "\n";
        return text.Insert(first.Success ? first.Index : 0, GuardKey + "=1" + eol);
    }
    // Kerosene reads bytes, strips an optional UTF-8 BOM and compares ASCII keys.
    // Map each byte to one char so editing a key also preserves comments in legacy encodings.
    static string Contents(string path, out bool bom, bool requireReadable = true)
    {
        LocalFiles.NoLinks(path);
        byte[] bytes = File.Exists(path) ? File.ReadAllBytes(path) : [];
        bom = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        string text = Encoding.Latin1.GetString(bytes.AsSpan(bom ? Encoding.UTF8.Preamble.Length : 0));
        if (requireReadable && UnsupportedEncoding(text))
            throw new InvalidDataException("无法读取修改器呼出键，请将 Kerosene 的 settings.ini 保存为 UTF-8 后重试。");
        return text;
    }
    static void Write(string path, string text, bool bom) => LocalFiles.AtomicWrite(path, file =>
    {
        if (bom) file.Write(Encoding.UTF8.Preamble);
        file.Write(Encoding.Latin1.GetBytes(text));
    });
    static string AppendLines(string text, string lines)
    {
        string eol = text.Contains("\r\n") ? "\r\n" : "\n";
        return text + (text.Length > 0 && !text.EndsWith('\n') ? eol : "") + lines.Replace("\n", eol) + eol;
    }

    static string FreshSettings => AppendLines(Defaults, TrainerFavorites.Defaults);

    internal static void EnsureSettings(string folder)
    {
        string path = Path.Combine(folder, "mods", "Kerosene", "settings.ini");
        LocalFiles.NoLinks(path);
        if (File.Exists(path)) return;
        LocalFiles.Text(path, FreshSettings);
    }

    // During a migration an existing collection is never changed. Adding the
    // missing entries to such a collection requires an explicit button click.
    internal static void SeedWeaponFavorites(string path)
    {
        string text = Contents(path, out bool bom, requireReadable: false);
        if (UnsupportedEncoding(text)) return;
        // Inspect the same keys the launch-time repair will expose. Otherwise
        // the legacy visual header can hide an existing slot until after seeding.
        var cfg = Values(RecoverVisualHeader(text, protect: false));
        if (cfg.Keys.Any(k => k.StartsWith("favthing.", StringComparison.Ordinal))) return;
        Write(path, AppendLines(text, TrainerFavorites.Defaults), bom);
    }

    internal static int AddWeaponFavorites(string root)
    {
        using var guard = LocalFiles.Lock(root);
        LocalFiles.RequireStopped(root);
        if (!StoryTrainer.Read(root).HostHealthy) throw new IOException("请先安装、更新或修复修改器。");
        string path = Settings(root);
        var text = Contents(path, out bool bom);
        if (!File.Exists(path)) text = Defaults;
        text = RecoverVisualHeader(text, protect: false);
        var missing = TrainerFavorites.Missing(Values(text));
        if (missing.Count != 0) Write(path, AppendLines(text, missing.Lines()), bom);
        return missing.Count;
    }

    internal static void PrepareForLaunch(string root, bool reserveGuide = false, System.Diagnostics.ProcessStartInfo? start = null)
    {
        string path = Settings(root);
        var original = Contents(path, out bool bom, requireReadable: false);
        var repaired = RecoverVisualHeader(original, protect: true);
        if (reserveGuide && !UnsupportedEncoding(repaired)) repaired = ReserveGuideKey(repaired, ViceHookKeys(root));
        if (original != repaired) Write(path, repaired, bom);
        if (start != null)
        {
            start.Environment.Remove(FollowVariable);
            if (!UnsupportedEncoding(repaired) && ReadAim(Values(repaired)).Follow is string part)
                start.Environment[FollowVariable] = part;
        }
    }

    static string ReserveGuideKey(string text, HashSet<string> taken)
    {
        var cfg = Values(text);
        foreach (string name in Other.Prepend("menu_key"))
            if (Normalize(cfg.GetValueOrDefault(name)) is string key && key is not ("[" or "]")) taken.Add(key);
        if (taken.Contains("F2")) return text; // A manual choice takes precedence. The UI explains the conflict.

        // Moving Ghost off F2 alone is insufficient. When the menu uses F4,
        // Spooner can inherit F2 as its first spare. Follow the host's order
        // and only adjust automatic bindings that would claim the guide key.
        foreach (var (name, defaultKey) in VodkaDefaults)
        {
            string raw = cfg.GetValueOrDefault(name, "");
            if (Normalize(raw) is string key && key is not ("[" or "]")) continue;
            if (name != "menu_key" && raw.Equals("none", StringComparison.OrdinalIgnoreCase)) continue;
            string candidate = taken.Contains(defaultKey) ? Automatic.FirstOrDefault(k => !taken.Contains(k)) ?? defaultKey : defaultKey;
            if (candidate == "F2")
            {
                if (raw != "" && !raw.Equals("auto", StringComparison.OrdinalIgnoreCase)) continue;
                candidate = name == "ghost_key" ? (taken.Contains("F1") ? "none" : "F1")
                    : Automatic.FirstOrDefault(k => k != "F2" && (name == "menu_key" || k != Default) && !taken.Contains(k)) ?? "none";
                if (name == "menu_key" && candidate == "none") continue;
                text = WithSetting(text, name, candidate);
            }
            taken.Add(candidate);
        }
        return text;
    }
    // Keys are flat and case-sensitive. Only whole lines are comments.
    static Dictionary<string, string> Values(string text)
    {
        var values = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim(' ', '\t', '\r');
            int eq = line.IndexOf('=');
            if (eq <= 0 || line[0] is '#' or ';' or '[') continue;
            var key = line[..eq].TrimEnd(' ', '\t');
            // The host's INI reader strips the old visual prefix on any key,
            // including names with spaces. Don't rewrite unrelated lines on disk.
            while (key.Length > VisualHeader.Length && key.StartsWith(VisualHeader, StringComparison.Ordinal))
                key = key[VisualHeader.Length..];
            values[key] = line[(eq+1)..].Trim(' ', '\t', '\r');
        }
        return values;
    }
    // Kerosene chooses its layer from the process running the plugin.
    // Anachronic and Continued Native both use larp.exe, even with VODKA controls.
    internal static bool UsesVodkaHotkeys(string engine, bool nativeRenderer = false) =>
        engine is "vodka" or "tequila" or "reborn" || (engine == "continued" && !nativeRenderer);

    internal static Menu Read(string root, bool vodka = false) => Read(root, vodka ? "vodka" : "larp");
    internal static Menu Read(string root, string engine, bool nativeRenderer = false)
    {
        bool vodka = UsesVodkaHotkeys(engine, nativeRenderer);
        bool victory = engine is "clancy" or "emu";
        string path = Settings(root);
        var text = Contents(path, out _);
        var cfg = Values(File.Exists(path) ? RecoverVisualHeader(text, protect: false) : FreshSettings);
        var reserved = ViceHookKeys(root);
        var key = Normalize(cfg.GetValueOrDefault("menu_key"), victory);
        if ((!vodka && !victory && key == "F2") || (vodka && key is "[" or "]") ||
            (key != null && reserved.Contains(key))) key = null;
        var candidates = victory ? VictoryAutomatic : Automatic;
        key ??= candidates.FirstOrDefault(candidate => (vodka || victory || candidate != "F2") &&
            !reserved.Contains(candidate) && !Other.Any(id => Normalize(cfg.GetValueOrDefault(id), victory) == candidate)) ?? candidates[0];
        bool enabled = Number(cfg.GetValueOrDefault("addons_enabled", ""), 1) != 0;
        var disabled = cfg.GetValueOrDefault("addon_disabled", "").Split(',');
        string? pad = Number(cfg.GetValueOrDefault("pad_input", ""), 1) == 0 ? null : PadCombo(cfg.GetValueOrDefault("menu_pad", ""));
        return new(key, enabled && !disabled.Any(id => id.Trim(' ', '\t', '\r') == "gtavi.oneclick.quicktools"),
            pad, Math.Max(0, Number(cfg.GetValueOrDefault("pad_combo_window", ""), 150)),
            TrainerFavorites.Total - TrainerFavorites.Missing(cfg).Count,
            VodkaRuntime.UsesVodkaKeys(engine) && (reserved.Contains("F2") ||
                vodka && Other.Append("menu_key").Any(id => Normalize(cfg.GetValueOrDefault(id)) == "F2")), ReadAim(cfg));
    }
    internal static string Effective(string root) => Read(root).Key;

    static string WithSetting(string text, string name, string key)
    {
        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var matches = Regex.Matches(text, @"^(?<indent>[ \t]*)(?:" + Regex.Escape(VisualHeader) + @")*(?<name>" + Regex.Escape(name) +
            @"[ \t]*=[ \t]*)(?<value>[^\r\n]*)(?=\r?$)", RegexOptions.Multiline);
        if (matches.Count == 0) return AppendLines(text, name + "=" + key);
        var last = matches[^1];
        var value = last.Groups["value"].Value;
        int comment = value.IndexOfAny(['#',';']);
        string indent = last.Groups["indent"].Value;
        // Move an inline note to its own line so the host really accepts the new key.
        string replacement = (comment >= 0 ? indent + value[comment..] + eol : "") + indent + last.Groups["name"].Value + key;
        return text[..last.Index] + replacement + text[(last.Index + last.Length)..];
    }
    internal static void EnablePad(string root)
    {
        using var guard = LocalFiles.Lock(root);
        LocalFiles.RequireStopped(root);
        if (!StoryTrainer.Read(root).HostHealthy) throw new IOException("请先安装、更新或修复修改器。");
        string path = Settings(root), original = Contents(path, out bool bom);
        var text = RecoverVisualHeader(original, protect: false);
        if (Number(Values(text).GetValueOrDefault("pad_input", ""), 1) == 0)
            Write(path, WithSetting(text, "pad_input", "1"), bom);
    }
    internal static void Set(string root, string key)
    {
        using var guard = LocalFiles.Lock(root);
        LocalFiles.RequireStopped(root);
        if (!StoryTrainer.Read(root).Installed) throw new IOException("请先安装故事模式修改器。");
        if (!Choices.Contains(key)) throw new InvalidDataException("请选择可用的游戏菜单呼出键。");
        string path = Settings(root), original = Contents(path, out bool bom);
        // A shortcut can be changed before the first launch recreates a lost
        // settings file. An existing empty collection, however, is intentional.
        string repaired = File.Exists(path) ? RecoverVisualHeader(original, protect: false) : FreshSettings;
        var cfg = Values(repaired);
        if (ViceHookKeys(root).Contains(key) || Other.Any(id => Normalize(cfg.GetValueOrDefault(id)) == key))
            throw new IOException(key + " 已被修改器中的其他操作使用，请另选呼出键。");
        if (cfg.GetValueOrDefault("menu_key") != key) repaired = WithSetting(repaired, "menu_key", key);
        if (original != repaired) Write(path, repaired, bom);
    }
}
