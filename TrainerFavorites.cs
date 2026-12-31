using System.Globalization;

namespace LarpManager;

// Kerosene stores every kind of favorite in the same one-based sequence.
// Opening a weapon favorite runs its native Give Weapons action.
internal static class TrainerFavorites
{
    const int MaxWeapons = 200;
    static readonly (uint Id, string Label)[] Weapons =
    [
        (0xB46F4EFE, "Girardi ES18"), (0x5875B5DC, "Klose K17"),
        (0x2E40179C, "Girardi AZ1200"), (0x9B877501, "Vom Feuer VF5"),
        (0x5DD5E66D, "Kozlov KZ-59"), (0xF6F083A9, "Fairview FF-50")
    ];
    internal static int Total => Weapons.Length;
    internal static readonly string Defaults = Missing(new()).Lines();
    internal readonly record struct Addition(int Last, int Used, (uint Id, string Label)[] Items)
    {
        internal int Count => Items.Length;
        internal string Lines()
        {
            if (Used + Count > MaxWeapons) throw new IOException($"武器收藏最多 {MaxWeapons} 项，请先在游戏内腾出位置。");
            if (Last > int.MaxValue - Count) throw new IOException("收藏编号已超出范围，请先在游戏内整理收藏。");
            int index = Last;
            return string.Join('\n', Items.Select(w => $"favthing.{++index}=weapon|{w.Id:X8}|{w.Label}"));
        }
    }

    internal static Addition Missing(Dictionary<string, string> cfg)
    {
        int last = 0;
        var entries = new List<(int Index, string Id)>();
        foreach (var (key, value) in cfg)
        {
            if (!key.StartsWith("favthing.", StringComparison.Ordinal) ||
                !int.TryParse(key.AsSpan("favthing.".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index <= 0)
                continue;
            last = Math.Max(last, index);
            var parts = value.Split('|', 3);
            if (parts.Length < 3 || parts[0] != "weapon" || parts[1].Length == 0) continue;
            entries.Add((index, parts[1]));
        }
        // The host sorts by slot, then keeps the first 200 distinct raw IDs
        // per kind. Only those rows can appear on its Weapons page.
        var owned = new HashSet<uint>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.OrderBy(e => e.Index))
        {
            if (ids.Count >= MaxWeapons) break;
            if (!ids.Add(entry.Id)) continue;
            string hex = entry.Id.Trim();
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
            if (uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint id)) owned.Add(id);
        }
        return new(last, ids.Count, Weapons.Where(w => !owned.Contains(w.Id)).ToArray());
    }
}
