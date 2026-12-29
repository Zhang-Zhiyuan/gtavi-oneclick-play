using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpManager;

// The title reads picture and experimental values from its own settings.ini.
// Resolution, high frame rates and the provider are launch-only overrides.
internal static class VodkaProfile
{
    internal const string DefaultFps = "游戏默认";
    internal static string FrameOption(Picture picture) =>
        VodkaRuntime.DlssModes.Contains(picture.FrameGeneration) ? picture.Generator switch
        {
            CommunityDlssg.Provider => "community" + picture.FrameGeneration[0],
            "dlss" => "native" + picture.FrameGeneration[0],
            "fsr" when picture.FrameGeneration == "2x" => "fsr2",
            _ => "off"
        } : "off";

    internal static (string Upscaler, string Reflex) FrameInputs(GpuPlatform platform, string? upscaler, string? reflex) =>
        platform == GpuPlatform.Amd ? ("fsr", "off") :
        (upscaler == "fsr" ? "fsr" : "dlss", reflex == "boost" ? "boost" : "on");

    internal static Dictionary<string,string> Values(string root)
    {
        LocalFiles.NoLinks(Path.Combine(root, LocalFiles.Picture));
        return Picture.ReadSettings(root);
    }

    internal static Picture Load(string root, EnginePreferences preferences, GraphicsCard? card, string engine = "vodka")
    {
        var values = Values(root);
        string Get(string key) => values.GetValueOrDefault(key, "default");
        string mode = card == null ? "off" : VodkaRuntime.FrameMode(preferences.VodkaFrames, card);
        string generator = mode.StartsWith("community", StringComparison.Ordinal) ? CommunityDlssg.Provider :
            mode.StartsWith("native", StringComparison.Ordinal) ? "dlss" : "fsr";
        string resolution = preferences.VodkaResolution;
        if (!VodkaRuntime.SupportsResolution(engine, resolution)) resolution = "auto";
        string rate = LaunchRate(engine, preferences.VodkaFps) ? preferences.VodkaFps : Get("frame_rate") switch
        {
            "20" or "30" or "40" or "60" => Get("frame_rate"),
            string saved when FrameRates.IsHigh(saved) => saved,
            _ => DefaultFps
        };
        string budget = preferences.VodkaStreamBudget;
        string upscaler = Get("upscaler"), reflex = Get("reflex");
        if (mode != "off" && card != null)
            (upscaler, reflex) = FrameInputs(card.Platform, upscaler, reflex);
        else if (card?.Platform == GpuPlatform.Amd)
        {
            upscaler = upscaler == "off" ? "off" : "fsr";
            reflex = "off";
        }
        return new(resolution, upscaler, Get("upscaler_mode"), mode == "off" ? "off" : mode[^1] + "x", generator,
            Get("upscaler_sharpening"), reflex, Get("motion_blur"), rate, budget != null && Picture.ValidStreamBudget(budget) ? budget : "default");
    }

    // The portable INI menus have no 20 FPS choice. Their environment
    // accepts this cap just like a custom high rate.
    internal static bool LaunchRate(string engine, string rate) =>
        FrameRates.IsHigh(rate) || (VodkaRuntime.IsPortable(engine) && rate == "20");

    internal static void Validate(Picture picture, string engine = "vodka")
    {
        var rate = picture.Fps is DefaultFps or "20" ? "30" : picture.Fps;
        (picture with { Fps = rate }).Validate();
        if (!VodkaRuntime.SupportsResolution(engine, picture.Resolution))
            throw new InvalidDataException($"请选择 {VodkaRuntime.NameFor(engine)} 支持的输出分辨率。");
        if (picture.FrameGeneration != "off" && FrameOption(picture) == "off")
            throw new InvalidDataException($"请选择 {VodkaRuntime.NameFor(engine)} 支持的插帧模式。");
    }

    // VODKA will generate a full bindings.ini if absent. Only correct flags
    // which explicitly turn off direct mouse input, including duplicate keys.
    internal static string? InputFlags(string path, string? input)
    {
        if (input is not ("mnk" or "auto") || VodkaBindings.Read(path, strictUtf8: true) is not {} original) return null;
        var next = Regex.Replace(original, @"^(\uFEFF*[ \t]*(?:Enabled|NativeAim)[ \t]*=[ \t]*)(0|off|false|no)(?=[ \t]*(?:#|\r?$))",
            entry => input == "auto" && entry.Groups[1].Value.Contains("NativeAim", StringComparison.OrdinalIgnoreCase)
                ? entry.Value : entry.Groups[1].Value + "1",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return original == next ? null : next;
    }

    internal static void Store(VodkaRuntime runtime, Preferences next, string? preferencesFolder, Picture original, Picture edited,
        IReadOnlyDictionary<string,string> details, Action? saveLanguage)
    {
        Validate(edited, runtime.Engine);
        runtime.ValidateLocation(next.InstallRoot, next.GameDir);
        if (!runtime.Managed) throw new IOException($"请先部署 {runtime.Name}。");
        using var guard = LocalFiles.Lock(next.InstallRoot);
        using var operation = runtime.Lock();
        runtime.RequireStopped();
        LocalFiles.RequireStopped(next.InstallRoot);
        string path = Path.Combine(runtime.Root, LocalFiles.Picture);
        LocalFiles.NoLinks(path);
        var picture = new Dictionary<string,string>();
        var advanced = new Dictionary<string,string>();
        void Change(string key, string before, string now)
        {
            if (before != now) picture[key] = now;
        }
        Change("upscaler", original.Upscaler, edited.Upscaler);
        Change("upscaler_mode", original.Quality, edited.Quality);
        Change("upscaler_sharpening", original.Sharpening, edited.Sharpening);
        Change("reflex", original.Reflex, edited.Reflex);
        Change("motion_blur", original.Blur, edited.Blur);
        if (edited.Fps != original.Fps && !LaunchRate(runtime.Engine, edited.Fps))
            picture["frame_rate"] = edited.Fps == DefaultFps ? "default" : edited.Fps;
        foreach (var (key, value) in details)
        {
            var setting = GraphicsDetail.Options.FirstOrDefault(x => x.Key == key);
            if (setting == null || !setting.Choices.Any(c => c.Value == value)) throw new InvalidDataException("画面细节选项无效。");
            (setting.Section == "picture" ? picture : advanced)[key] = value;
        }
        var ini = IniFile.RenderGameSettings(path, false, ("picture", picture), ("untested", advanced));
        var profile = next.Profile(runtime.Engine);
        string input = profile.VodkaInput ?? next.Input;
        var keyboard = VodkaBindings.Plan(next.InstallRoot, runtime, input, profile.VodkaFollowLarpKeys);
        bool enableLocal = runtime.UsesControlsIni && !profile.VodkaFollowLarpKeys &&
            input is ("auto" or "mnk") && File.Exists(keyboard.Path);
        Picture.Commit([(path, ini), keyboard, (Preferences.FilePath(preferencesFolder), JsonSerializer.Serialize(next, LocalFiles.Json))],
            saveLanguage, enableLocal ? keyboard.Path : null);
    }
}
