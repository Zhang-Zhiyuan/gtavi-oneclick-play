using System.Globalization;

namespace LarpManager;

internal static class TrainerMenuKey
{
    internal const string Default = "Home";
    // Kerosene v0.10.1, LARP layer. F2, F6, F7, F9 and F10 are reserved by the runtime.
    static readonly Dictionary<int, string> Keys = new()
    {
        [0x24] = Default, [0x23] = "End", [0x21] = "Page Up", [0x22] = "Page Down",
        [0x2e] = "Delete", [0x91] = "Scroll Lock", [0x13] = "Pause", [0x6a] = "Num *",
        [0x6f] = "Num /", [0x6d] = "Num -", [0x6b] = "Num +",
        [0x70] = "F1", [0x72] = "F3", [0x73] = "F4", [0x74] = "F5", [0x77] = "F8", [0x7a] = "F11", [0x7b] = "F12"
    };
    internal static IEnumerable<string> Choices => Keys.Values;
    static readonly string[] Other = ["clean_key", "ghost_key", "noclip_key", "first_person_key"];
    // At most four explicit actions can occupy the first five automatic choices.
    static readonly string[] Automatic = ["F5", "F4", "F12", "F11", "F8"];
    static string? Normalize(string? raw)
    {
        if (raw == null) return null;
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(raw.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int vk))
            return Keys.GetValueOrDefault(vk);
        return Choices.FirstOrDefault(key => key.Equals(raw, StringComparison.OrdinalIgnoreCase));
    }
    static string Settings(string root) => Path.Combine(StoryTrainer.Folder(root), "mods", "Kerosene", "settings.ini");
    static Dictionary<string, string> Read(string root)
    {
        string path = Settings(root);
        LocalFiles.NoLinks(path);
        return IniFile.Read(path, "");
    }
    internal static string Effective(string root)
    {
        var cfg = Read(root);
        var key = Normalize(cfg.GetValueOrDefault("menu_key"));
        return key ?? Automatic.First(candidate => !Other.Any(id => Normalize(cfg.GetValueOrDefault(id)) == candidate));
    }
    internal static void Set(string root, string key)
    {
        using var guard = LocalFiles.Lock(root);
        LocalFiles.RequireStopped(root);
        if (!StoryTrainer.Read(root).Installed) throw new IOException("请先安装故事模式修改器。");
        if (!Choices.Contains(key)) throw new InvalidDataException("请选择可用的游戏菜单呼出键。");
        var cfg = Read(root);
        if (Other.Any(id => Normalize(cfg.GetValueOrDefault(id)) == key))
            throw new IOException(key + " 已被修改器中的其他操作使用，请另选呼出键。");
        string path = Settings(root);
        string? updated = IniFile.Render(path, ("", new() { ["menu_key"] = key }));
        if (updated != null) LocalFiles.Text(path, updated);
    }
}
