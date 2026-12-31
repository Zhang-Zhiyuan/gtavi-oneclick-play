using System.Globalization;
using System.Text.RegularExpressions;

namespace LarpManager;

public sealed record Picture(string Resolution, string Upscaler, string Quality, string FrameGeneration,
    string Generator, string Sharpening, string Reflex, string Blur, string Fps, string StreamBudget = "default")
{
    internal static readonly string[] Resolutions =
        ["1280x720", "1280x800", "1664x936", "1920x1080", "1920x1200", "2560x1440",
         "2560x1600", "2880x1800", "3440x1440", "3840x1200", "3840x2160", "5120x1440"];

    internal static bool SupportsResolution(string? version, string resolution) => resolution switch
    {
        "3840x1200" => version != null && ReleaseInfo.CompareVersions(version, "v1.3.1") >= 0,
        "1280x800" or "1920x1200" or "2560x1600" or "2880x1800" =>
            version != null && ReleaseInfo.CompareVersions(version, "v1.4-rc.3") >= 0,
        _ => true
    };

    // In settings.ini LARP accepts either the menu text or the engine value.
    // For frame generation that number counts *additional* frames, unlike the
    // multiplier supplied through LARP_FRAME_GENERATION on the command line.
    static readonly Dictionary<string, string[]> Choices = new()
    {
        ["frame_generation"] = ["off", "2x", "3x", "4x", "5x", "6x"],
        ["frame_generator"] = ["dlss", "fsr", "mvfg", "ditto"],
        ["upscaler"] = ["off", "dlss", "fsr", "dittosr"],
        ["upscaler_mode"] = ["native", "ultra quality", "quality", "balanced", "performance", "ultra performance"],
        ["upscaler_sharpening"] = ["off", "0.1", "0.2", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8", "0.9", "1"],
        ["reflex"] = ["off", "on", "boost"],
        ["motion_blur"] = ["off", "on"],
        ["resolution"] = Resolutions
    };
    static readonly double[] ScaleFactors = [1, 0.77, 2.0 / 3, 0.58, 0.5, 1.0 / 3];
    static Picture()
    {
        // The detail controls put "default" first, followed by the engine's
        // numeric choices in order, starting at zero.
        foreach (var detail in GraphicsDetail.Options)
            Choices.Add(detail.Key, detail.Choices.Skip(1).Select(choice => choice.Value).ToArray());
    }

    static bool ValidOption(string value) =>
        !string.IsNullOrWhiteSpace(value) && value.IndexOfAny(['\r','\n',';','#','=','|']) < 0;

    static bool IgnoreFileValue(string root, string key, string raw, string? parsed)
    {
        if (key == "resolution" && parsed != null && LocalFiles.BuildVersion(root) is string version)
            return !SupportsResolution(version, parsed);
        if (parsed != null || !Choices.ContainsKey(key)) return false;
        // A malformed file entry must not become a valid command-line
        // multiplier or enable the launcher's private community provider.
        if (key == "frame_generation" && Hardware.NativeDlssMode(raw, 6) != "off") return true;
        if (key == "frame_generator" && raw == CommunityDlssg.Provider) return true;
        return !ValidOption(raw);
    }

    internal static Dictionary<string,string> ReadSettings(string root, HashSet<string>? ignored = null)
    {
        var settings = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var (key, raw) in IniFile.GameEntries(Path.Combine(root, LocalFiles.Picture), IniFile.SupportsQuotedSettings(root)))
        {
            var value = KnownValue(key, raw);
            if (IgnoreFileValue(root, key, raw, value))
            {
                ignored?.Add(key);
                continue;
            }
            // Keep unknown choices from newer versions visible, without
            // overriding an earlier recognized entry.
            if (value != null) settings[key] = value;
            else if (!settings.TryAdd(key, raw)) ignored?.Add(key);
        }
        return settings;
    }

    static string? KnownValue(string key, string raw)
    {
        if (!Choices.TryGetValue(key, out var options)) return null;
        var value = raw.ToLowerInvariant();
        if (value == "default") return value;
        if (key == "resolution")
            value = value.Trim() switch
            {
                "4k" or "2160p" => "3840x2160", "1440p" => "2560x1440",
                "1080p" => "1920x1080", "936p" => "1664x936", "720p" => "1280x720", _ => value.Trim()
            };
        if (options.Contains(value)) return value;
        if (raw != raw.Trim() || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;
        for (int i = 0; i < options.Length; i++)
        {
            double expected = key switch
            {
                "frame_generator" => i + 1,
                "upscaler_mode" => ScaleFactors[i],
                "upscaler_sharpening" => i / 10.0,
                "resolution" => PackedSize(options[i]),
                _ => i
            };
            if (Math.Abs(number - expected) < 0.0001) return options[i];
        }
        return null;
    }

    static int PackedSize(string resolution)
    {
        var size = resolution.Split('x');
        return int.Parse(size[0], CultureInfo.InvariantCulture) * 65536 + int.Parse(size[1], CultureInfo.InvariantCulture);
    }

    public static Picture Recommended => new("2560x1440","dlss","quality","off","fsr","0.2","on","off","30");
    public Picture ForPlatform(GpuPlatform? platform, GraphicsCard? card=null)
    {
        bool amd=platform==GpuPlatform.Amd;
        int nativeLimit = !amd && card is {Platform:GpuPlatform.Nvidia} ? Hardware.NativeDlssLimit(card.Name) : 0;
        if (nativeLimit > 0)
            return this with { Generator="dlss", FrameGeneration=Hardware.NativeDlssMode(FrameGeneration, nativeLimit) };
        bool noDlss=amd || (card!=null && !Hardware.SupportsDlss(card.Name));
        bool replaceFg=Generator switch {
            CommunityDlssg.Provider => amd || card == null || !Hardware.SupportsCommunityDlssFg(card.Name),
            "dlss" => amd || (card!=null && !Hardware.SupportsDlssFg(card.Name)),
            _ => false
        };
        return this with {
            Upscaler=Upscaler=="dlss" && noDlss ? "fsr" : Upscaler,
            Generator=replaceFg ? "fsr" : Generator,
            FrameGeneration=(replaceFg || Generator=="fsr") && FrameGeneration is "3x" or "4x" or "5x" or "6x" ? "2x" : FrameGeneration,
            Reflex=amd ? "off" : Reflex
        };
    }
    public static Picture Load(string root)
    {
        var path=Path.Combine(root,LocalFiles.Picture);
        var options=Path.Combine(root,"options.ini");
        var startup=IniFile.Read(options,"");
        var fps=FrameRates.Read(root,startup, File.Exists(options) || File.Exists(path) ? "60" : Recommended.Fps);
        var budget=startup.GetValueOrDefault("stream_budget","default");
        if(!File.Exists(path)) return Recommended with { Fps=fps, StreamBudget=budget };
        var values=ReadSettings(root);
        string Get(string key) => values.GetValueOrDefault(key,"default");
        string mode = Get("frame_generation"), generator = Get("frame_generator");
        if (generator == "dlss" && mode is not ("off" or "default") && CommunityDlssg.Selected(root))
            generator = CommunityDlssg.Provider;
        return new(Get("resolution"),Get("upscaler"),Get("upscaler_mode"),mode,
            generator,Get("upscaler_sharpening"),Get("reflex"),Get("motion_blur"),fps,budget);
    }
    internal static bool ValidStreamBudget(string value) => value=="default" ||
        (int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int mb) && mb is >= 1 and <= 1048576 && value[0]!='0');
    public void Validate()
    {
        if (Generator == CommunityDlssg.Provider && FrameGeneration is not ("off" or "default") &&
            (!CommunityDlssg.Modes.Contains(FrameGeneration) || Upscaler is not ("dlss" or "fsr")))
            throw new InvalidOperationException("社区 DLSS 插帧需要选择有效倍率，并启用 DLSS 或 FSR 超分。");
        if (FrameGeneration is not ("off" or "default") && Upscaler=="off")
            throw new InvalidOperationException("插帧需要启用 DLSS 或 FSR 超分。");
        if(!FrameRates.Valid(Fps)) throw new InvalidOperationException("基础帧率可选 30、40、60，或输入 61 到 1000 的整数。");
        if(!ValidStreamBudget(StreamBudget)) throw new InvalidOperationException("请选择有效的纹理与几何流送预算。");
        if (new[]{Resolution,Upscaler,Quality,FrameGeneration,Generator,Sharpening,Reflex,Blur}.Any(v=>!ValidOption(v)))
            throw new InvalidDataException("画面选项含有无效值。");
    }
    // Caller holds the installation lock; every write preserves other keys and comments.
    public void Store(string root, IReadOnlyDictionary<string, string>? detailEdits = null, Action? saveLanguage = null) =>
        Store(root, detailEdits, saveLanguage, []);

    internal void Store(string root, IReadOnlyDictionary<string, string>? detailEdits, Action? saveLanguage,
        IReadOnlyList<(string Path, string? Text)> launchFiles, string? input = null)
    {
        Validate();
        var settings=Path.Combine(root,LocalFiles.Picture);
        var options=Path.Combine(root,"options.ini");
        var pictureValues = new Dictionary<string, string>
        {
            ["resolution"]=Resolution,["upscaler"]=Upscaler,["upscaler_mode"]=Quality,
            ["frame_generation"]=FrameGeneration,["frame_generator"]=Generator == CommunityDlssg.Provider ? "dlss" : Generator,["upscaler_sharpening"]=Sharpening,
            ["reflex"]=Reflex,["motion_blur"]=Blur
        };
        var experimental = new Dictionary<string, string>();
        if (detailEdits != null)
        {
            foreach (var (key, value) in detailEdits)
            {
                var setting = GraphicsDetail.Options.FirstOrDefault(option => option.Key == key);
                if (setting == null || !setting.Choices.Any(choice => choice.Value == value))
                    throw new InvalidDataException("不支持的画面细节选项：" + key);
                var section = setting.Section == "picture" ? pictureValues : experimental;
                section[key] = value;
            }
        }
        // Saving an unrelated edit on a downgraded runtime must not erase an
        // option the next upgrade can use. Explicit changes still replace it.
        var ignored = new HashSet<string>(StringComparer.Ordinal);
        var effective = ReadSettings(root, ignored);
        foreach (string key in ignored)
            if (pictureValues.TryGetValue(key, out var value) && value == effective.GetValueOrDefault(key, "default"))
                pictureValues.Remove(key);
        string? nextPicture = IniFile.RenderGameSettings(settings, IniFile.SupportsQuotedSettings(root),
            ("picture", pictureValues), ("untested", experimental));
        // The official .cmd launchers reject high rates in options.ini.
        bool high = FrameRates.IsHigh(Fps);
        var managerRate = FrameRates.OverridePath(root);
        string? nextOptions = IniFile.Render(options, ("", new() { ["frame_rate"] = high ? "60" : Fps, ["stream_budget"] = StreamBudget }));
        string? nextRate = high || File.Exists(managerRate)
            ? IniFile.Render(managerRate, ("", new() { ["frame_rate"] = high ? Fps : "default" })) : null;
        bool community = Generator == CommunityDlssg.Provider && CommunityDlssg.Modes.Contains(FrameGeneration);
        var providerPath = CommunityDlssg.Preference(root);
        string? nextProvider = community || File.Exists(providerPath)
            ? IniFile.Render(providerPath, ("", new() { ["provider"] = community ? CommunityDlssg.Provider : "default" })) : null;
        // Commit the profile revision last. Earlier files are reversible if any
        // destination is in use or the game's language profile fails validation.
        (string Path, string? Text)[] changes = [(options, nextOptions), (managerRate, nextRate),
            (providerPath, nextProvider), (settings, nextPicture), ..launchFiles];
        Commit(changes, saveLanguage, input is "auto" or "mnk" ? LarpControls.Find(root) : null);
    }

    internal static void Commit(IReadOnlyList<(string Path, string? Text)> changes, Action? saveLanguage, string? enableKeyboardAt = null)
    {
        var written = new Stack<(string Path, byte[]? Previous)>();
        try
        {
            foreach (var (path, next) in changes)
            {
                if (next == null) continue;
                LocalFiles.NoLinks(path);
                byte[]? old = File.Exists(path) ? File.ReadAllBytes(path) : null;
                if (old != null && old.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(next))) continue;
                LocalFiles.Text(path, next);
                written.Push((path, old));
            }
            if (enableKeyboardAt != null && LarpControls.Enable(enableKeyboardAt) is {} previousKeys)
                written.Push((enableKeyboardAt, previousKeys));
            saveLanguage?.Invoke();
        }
        catch
        {
            foreach (var (path, previous) in written)
            {
                if (previous == null) File.Delete(path);
                else LocalFiles.AtomicWrite(path, f => f.Write(previous));
            }
            throw;
        }
    }
}

public static class IniFile
{
    private static readonly Regex Assignment=new(@"^(\s*)([a-z0-9_]+)(\s*=\s*)([^;#]*?)(\s*(?:[;#].*)?)$",RegexOptions.IgnoreCase);
    // LARP 1.3.1 only closes a quote before a comment or at the end of the
    // line. A malformed quoted line still follows the previous plain syntax.
    static readonly Regex QuotedAssignment = new(
        @"^(\s*)([a-z0-9_]+)(\s*=\s*)(""(?<quoted>.*?)"")(?=\s*(?:[;#]|$))", RegexOptions.IgnoreCase);
    internal static bool SupportsQuotedSettings(string root) =>
        LocalFiles.BuildVersion(root) is string version && ReleaseInfo.CompareVersions(version, "v1.3.1-rc.4") >= 0;

    static Match ParseAssignment(string line, bool quotedValues)
    {
        if (quotedValues && QuotedAssignment.Match(line) is { Success: true } quoted) return quoted;
        return Assignment.Match(line);
    }
    public static Dictionary<string,string> Read(string file,string scope)
    {
        var map = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in Entries(file, scope)) map[key] = value;
        return map;
    }

    // LARP uses sections for grouping only. Its keys are case-sensitive even though
    // the settings menu accepts values in any case.
    internal static Dictionary<string,string> ReadGameSettings(string file, bool quotedValues = false)
    {
        var map = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var (key, value) in GameEntries(file, quotedValues)) map[key] = value;
        return map;
    }

    internal static IEnumerable<(string Key, string Value)> GameEntries(string file, bool quotedValues) =>
        Entries(file, null, quotedValues);
    static IEnumerable<(string Key, string Value)> Entries(string file, string? scope, bool quotedValues = false)
    {
        if (!File.Exists(file)) yield break;
        string current="";
        foreach(var line in File.ReadLines(file))
        {
            var t=line.Trim(); if(t.StartsWith('[')&&t.EndsWith(']')){current=t[1..^1];continue;}
            var m=ParseAssignment(line, quotedValues);
            if (m.Success && (scope == null || current.Equals(scope, StringComparison.OrdinalIgnoreCase)))
                yield return (m.Groups[2].Value, m.Groups["quoted"].Success ? m.Groups["quoted"].Value : m.Groups[4].Value.Trim());
        }
    }
    public static string? Render(string file, params (string Scope, Dictionary<string,string> Values)[] changes) =>
        Render(file, changes, gameSettings: false);
    internal static string? RenderGameSettings(string file, bool quotedValues, params (string Scope, Dictionary<string,string> Values)[] changes) =>
        Render(file, changes, gameSettings: true, quotedValues);
    static string? Render(string file, (string Scope, Dictionary<string,string> Values)[] changes, bool gameSettings, bool quotedValues = false)
    {
        var prior=File.Exists(file)?File.ReadAllText(file):"";
        string next = prior;
        foreach (var (scope, values) in changes)
            if (values.Count > 0) next = Merge(next, scope, values, gameSettings, quotedValues);
        return next == prior ? null : next;
    }
    // GetPrivateProfileIntW uses the first matching section and the first
    // occurrence of each key in it. Leave shadowed entries and comments alone.
    internal static string UpdateWindowsProfile(string prior, string scope, Dictionary<string,string> defaults,
        Func<string,string,bool> keep)
    {
        static string? Header(string line)
        {
            line = line.TrimStart();
            int end = line.IndexOf(']');
            return line.StartsWith('[') && end > 0 ? line[1..end].Trim() : null;
        }
        var eol = prior.Contains("\r\n") ? "\r\n" : "\n";
        var lines = prior.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines[^1] == "") lines.RemoveAt(lines.Count - 1);
        int header = lines.FindIndex(line => string.Equals(Header(line), scope, StringComparison.OrdinalIgnoreCase));
        if (header < 0) return Merge(prior, scope, defaults, gameSettings: false, quotedValues: false);
        var pending = new Dictionary<string,string>(defaults, StringComparer.OrdinalIgnoreCase);
        bool changed = false;
        int pos = header + 1;
        for (; pos < lines.Count && pending.Count > 0 && Header(lines[pos]) == null; pos++)
        {
            var match = Assignment.Match(lines[pos]);
            if (!match.Success) continue;
            var key = match.Groups[2].Value;
            if (!pending.Remove(key, out var value)) continue;
            var old = match.Groups[4];
            if (keep(key, old.Value.Trim())) continue;
            lines[pos] = lines[pos][..old.Index] + value + lines[pos][(old.Index + old.Length)..];
            changed = true;
        }
        if (!changed && pending.Count == 0) return prior;
        lines.InsertRange(pos, pending.Select(pair => pair.Key + " = " + pair.Value));
        return string.Join(eol, lines) + eol;
    }
    static string Merge(string prior,string scope,Dictionary<string,string> values, bool gameSettings, bool quotedValues)
    {
        var eol=prior.Contains("\r\n")?"\r\n":"\n";
        var lines=prior.Replace("\r\n","\n").Split('\n').ToList();
        if(lines.Count>0 && lines[^1]=="")lines.RemoveAt(lines.Count-1);
        string current=""; bool found=scope==""; int insertion=lines.Count;
        // F10 updates the last exact key wherever it occurs. Section names
        // determine the location of new keys only.
        if (gameSettings)
        {
            string Written(string value) => quotedValues && (value.StartsWith('"') || value != value.Trim() || value.IndexOfAny([';', '#']) >= 0)
                ? "\"" + value + "\"" : value;
            values = values.ToDictionary(pair => pair.Key, pair => Written(pair.Value), StringComparer.Ordinal);
            for (int i = lines.Count - 1; i >= 0 && values.Count > 0; i--)
            {
                var match = ParseAssignment(lines[i], quotedValues);
                if (!match.Success || !values.Remove(match.Groups[2].Value, out var value)) continue;
                var old = match.Groups[4];
                lines[i] = lines[i][..old.Index] + value + lines[i][(old.Index + old.Length)..];
            }
            if (values.Count == 0) return string.Join(eol, lines) + eol;
        }
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<lines.Count;i++)
        {
            var t=lines[i].Trim();
            if(t.StartsWith('[')&&t.EndsWith(']'))
            {
                if(current.Equals(scope,StringComparison.OrdinalIgnoreCase)) insertion=i;
                current=t[1..^1]; if(current.Equals(scope,StringComparison.OrdinalIgnoreCase)){found=true;insertion=lines.Count;} continue;
            }
            if(gameSettings || !current.Equals(scope,StringComparison.OrdinalIgnoreCase))continue;
            var m=Assignment.Match(lines[i]); if(!m.Success)continue;
            var key=m.Groups[2].Value.ToLowerInvariant();
            if(values.TryGetValue(key,out var value))
            { lines[i]=m.Groups[1].Value+m.Groups[2].Value+m.Groups[3].Value+value+m.Groups[5].Value; seen.Add(key); }
        }
        if(!found){if(lines.Count>0)lines.Add("");lines.Add("["+scope+"]");insertion=lines.Count;}
        lines.InsertRange(insertion,values.Where(v=>!seen.Contains(v.Key)).Select(v=>v.Key+" = "+v.Value));
        return string.Join(eol,lines)+eol;
    }
}
