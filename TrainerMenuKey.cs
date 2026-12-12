using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal static class TrainerMenuKey
{
    internal const string Default = "Home";
    // Kerosene v0.10.1's LARP parser recognizes F5/F8, including for automatic
    // assignments. LARP 1.3.0 itself handles both in WM_KEYDOWN.
    static readonly Dictionary<int, string> Keys = new()
    {
        [0x24] = Default, [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x2e] = "Delete", [0x91] = "Scroll Lock", [0x13] = "Pause", [0x6a] = "Num *",
        [0x6f] = "Num /", [0x6d] = "Num -", [0x6b] = "Num +",
        [0x70] = "F1", [0x72] = "F3", [0x73] = "F4", [0x74] = "F5", [0x77] = "F8", [0x7a] = "F11", [0x7b] = "F12"
    };
    internal static bool ConflictsWithGame(string key) => key is "F5" or "F8";
    internal static IEnumerable<string> Choices => Keys.Values.Where(key => !ConflictsWithGame(key));
    internal readonly record struct Menu(string Key, bool QuickToolsEnabled);
    static readonly string[] Other = ["clean_key", "ghost_key", "noclip_key", "first_person_key"];
    // At most four explicit actions can occupy the first five automatic choices.
    static readonly string[] Automatic = ["F5", "F4", "F12", "F11", "F8"];
    static string? Normalize(string? raw)
    {
        if (raw == null) return null;
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            int end = 2;
            while (end < raw.Length && Uri.IsHexDigit(raw[end])) ++end;
            return int.TryParse(raw.AsSpan(2, end - 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int vk)
                ? Keys.GetValueOrDefault(vk) : null;
        }
        return Keys.Values.FirstOrDefault(key => key.Equals(raw, StringComparison.OrdinalIgnoreCase));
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
    internal static void PrepareForLaunch(string root)
    {
        string path = Settings(root);
        var original = Contents(path, out bool bom, requireReadable: false);
        var repaired = RecoverVisualHeader(original, protect: true);
        if (original != repaired) Write(path, repaired, bom);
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
            values[line[..eq].TrimEnd(' ', '\t')] = line[(eq+1)..].Trim(' ', '\t', '\r');
        }
        return values;
    }
    internal static Menu Read(string root)
    {
        var cfg = Values(RecoverVisualHeader(Contents(Settings(root), out _), protect: false));
        var key = Normalize(cfg.GetValueOrDefault("menu_key"));
        key ??= Automatic.First(candidate => !Other.Any(id => Normalize(cfg.GetValueOrDefault(id)) == candidate));
        // The host parses this switch with strtol(base 0), including a numeric prefix before trailing text.
        var number = Regex.Match(cfg.GetValueOrDefault("addons_enabled", ""), @"^[+-]?(?:0[xX][0-9a-fA-F]+|0[0-7]*|[1-9][0-9]*)");
        bool enabled = !number.Success || number.Value.Any(c => Uri.IsHexDigit(c) && c != '0');
        var disabled = cfg.GetValueOrDefault("addon_disabled", "").Split(',');
        return new(key, enabled && !disabled.Any(id => id.Trim(' ', '\t', '\r') == "gtavi.oneclick.quicktools"));
    }
    internal static string Effective(string root) => Read(root).Key;

    static readonly Regex Assignment = new(@"^(?<indent>[ \t]*)(?<name>menu_key[ \t]*=[ \t]*)(?<value>[^\r\n]*)(?=\r?$)", RegexOptions.Multiline);
    static string WithKey(string text, string key)
    {
        var eol = text.Contains("\r\n") ? "\r\n" : "\n";
        var matches = Assignment.Matches(text);
        if (matches.Count == 0) return text + (text.Length > 0 && !text.EndsWith('\n') ? eol : "") + "menu_key=" + key + eol;
        var last = matches[^1];
        var value = last.Groups["value"].Value;
        int comment = value.IndexOfAny(['#',';']);
        string indent = last.Groups["indent"].Value;
        // Move an inline note to its own line so the host really accepts the new key.
        string replacement = (comment >= 0 ? indent + value[comment..] + eol : "") + indent + last.Groups["name"].Value + key;
        return text[..last.Index] + replacement + text[(last.Index + last.Length)..];
    }
    internal static void Set(string root, string key)
    {
        using var guard = LocalFiles.Lock(root);
        LocalFiles.RequireStopped(root);
        if (!StoryTrainer.Read(root).Installed) throw new IOException("请先安装故事模式修改器。");
        if (!Choices.Contains(key)) throw new InvalidDataException("请选择可用的游戏菜单呼出键。");
        string path = Settings(root), original = Contents(path, out bool bom);
        string repaired = RecoverVisualHeader(original, protect: false);
        var cfg = Values(repaired);
        if (Other.Any(id => Normalize(cfg.GetValueOrDefault(id)) == key))
            throw new IOException(key + " 已被修改器中的其他操作使用，请另选呼出键。");
        if (cfg.GetValueOrDefault("menu_key") != key) repaired = WithKey(repaired, key);
        if (original != repaired) Write(path, repaired, bom);
    }
}
