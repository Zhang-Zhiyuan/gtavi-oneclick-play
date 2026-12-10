using System.Text.RegularExpressions;

namespace LarpManager;

internal enum GraphicsTier { Entry, Balanced, Quality, Ultra }

internal sealed record GraphicsPreset(GraphicsTier Tier, string Label, string Resolution, string UpscaleQuality,
    string ConsoleMode, string Budget, string Texture, string Shadows, string Effects, bool DynamicShadows, bool DistantShadows)
{
    internal static readonly GraphicsPreset[] All =
    [
        new(GraphicsTier.Entry, "轻量 · 1080p", "1920x1080", "balanced", "series-s", "1500", "2 levels down", "low", "low", false, false),
        new(GraphicsTier.Balanced, "均衡 · 1080p", "1920x1080", "quality", "series-s", "2500", "1 level down", "low", "medium", false, false),
        new(GraphicsTier.Quality, "清晰 · 1440p", "2560x1440", "quality", "series-s", "default", "full", "medium", "high", true, false),
        new(GraphicsTier.Ultra, "高画质 · 4K", "3840x2160", "quality", "series-x", "default", "full", "high", "high", true, true)
    ];

    internal IReadOnlyDictionary<string,string> Details { get; } = new Dictionary<string,string>
    {
        ["texture_detail"]=Texture, ["rt_directional_shadows"]=Shadows, ["rt_local_shadows"]=Shadows,
        ["bvh_quality"]=Shadows, ["global_illumination_quality"]=Effects, ["reflection_quality"]=Effects,
        ["volumetrics_quality"]=Effects, ["rt_dynamic_shadows"]=DynamicShadows ? "on" : "off",
        ["rt_lod_light_shadows"]=DistantShadows ? "on" : "off"
    };

    internal Picture CreatePicture(GraphicsCard? card, string fps)
    {
        bool rtx = card?.Platform == GpuPlatform.Nvidia && Hardware.SupportsDlss(card.Name);
        bool dlssFg = rtx && Hardware.SupportsDlssFg(card!.Name);
        // Leave interpolation off on the latency-oriented presets and on unverified hardware.
        bool interpolate = Tier == GraphicsTier.Ultra && card != null && card.DedicatedVideoBytes >= (8UL << 30) &&
            (rtx || card.Platform == GpuPlatform.Amd);
        return new(Resolution, rtx ? "dlss" : "fsr", UpscaleQuality, interpolate ? "2x" : "off",
            interpolate && dlssFg ? "dlss" : "fsr", "0.2", rtx ? "on" : "off", "off", fps, Budget);
    }

    internal static GraphicsPreset? Recommend(GraphicsCard? card)
    {
        if (card == null) return null;
        var model = ModelCeiling(card);
        if (card.DedicatedVideoBytes == 0 && model == null) return null;
        double gib = card.DedicatedVideoBytes / (double)(1UL << 30);
        var memory = gib switch { 0 => GraphicsTier.Balanced, < 7.5 => GraphicsTier.Entry,
            < 10.5 => GraphicsTier.Balanced, < 15.5 => GraphicsTier.Quality, _ => GraphicsTier.Ultra };
        var tier = (GraphicsTier)Math.Min((int)memory,(int)(model ?? GraphicsTier.Balanced));
        return All.Single(p => p.Tier == tier);
    }

    // Use the retail model as a conservative ceiling, including on cards fitted with extra VRAM.
    static GraphicsTier? ModelCeiling(GraphicsCard card)
    {
        string model = card.Name.ToUpperInvariant();
        if (card.Platform == GpuPlatform.Nvidia)
        {
            var match = Regex.Match(model, @"\bRTX\s*([2-5])0([5-9])0(?=\b|TI|SUPER)");
            if (!match.Success) return model.Contains("GTX") ? GraphicsTier.Entry : null;
            int generation = match.Groups[1].Value[0]-'0', rank = match.Groups[2].Value[0]-'0';
            bool ti=Regex.IsMatch(model,@"(?:\d|\s)TI(?:\b|SUPER)");
            var tier = rank switch
            {
                5 => GraphicsTier.Entry,
                6 when generation >= 4 && ti => GraphicsTier.Quality,
                6 => GraphicsTier.Balanced,
                7 when generation >= 5 && ti => GraphicsTier.Ultra,
                >= 8 when generation >= 4 || (generation == 3 && rank == 9) => GraphicsTier.Ultra,
                _ => GraphicsTier.Quality
            };
            return model.Contains("LAPTOP") && tier == GraphicsTier.Ultra ? GraphicsTier.Quality : tier;
        }
        var rx = Regex.Match(model, @"\bRX\s*([5679]\d{3})([MS])?(?=\b|XT|GRE)");
        if (!rx.Success) return Regex.IsMatch(model, @"\b(?:RADEON\s+\d{3,4}M|VEGA)\b") ? GraphicsTier.Entry : null;
        int chip = int.Parse(rx.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        var amd = (chip/1000, chip%1000) switch
        {
            (9, >= 70) when model.Contains("XT") => GraphicsTier.Ultra,
            (9, >= 60) => GraphicsTier.Quality,
            (7, >= 900) when model.Contains("XT") => GraphicsTier.Ultra,
            (7 or 6, >= 700) => GraphicsTier.Quality,
            (7 or 6, >= 600) => GraphicsTier.Balanced,
            _ => GraphicsTier.Entry
        };
        return rx.Groups[2].Success && amd == GraphicsTier.Ultra ? GraphicsTier.Quality : amd;
    }
}
