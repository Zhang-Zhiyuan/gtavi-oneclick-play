using System.Globalization;

namespace LarpManager;

internal static class FrameRates
{
    internal static readonly string[] Presets =
        ["30", "40", "60", "72", "75", "90", "100", "120", "144", "165", "180", "200", "240", "360", "480", "1000"];

    internal static bool IsHigh(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var rate) &&
        rate is >= 61 and <= 1000 && value == rate.ToString(CultureInfo.InvariantCulture);

    internal static bool Valid(string value) => value is "30" or "40" or "60" || IsHigh(value);

    internal static string OverridePath(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "frame-rate.ini");

    internal static string Read(string root, IReadOnlyDictionary<string,string> options, string fallback = "60")
    {
        var managerRate = IniFile.Read(OverridePath(root), "").GetValueOrDefault("frame_rate");
        return managerRate is null or "default" ? options.GetValueOrDefault("frame_rate", fallback) : managerRate;
    }
}
