using System.Globalization;
using System.Text.RegularExpressions;

namespace LarpManager;

public sealed record Picture(string Resolution, string Upscaler, string Quality, string FrameGeneration,
    string Generator, string Sharpening, string Reflex, string Blur, string Fps, string StreamBudget = "default")
{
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
            FrameGeneration=replaceFg && FrameGeneration is not ("default" or "off") ? "2x" : FrameGeneration,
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
        var values=IniFile.Read(path,"picture");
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
        if (new[]{Resolution,Upscaler,Quality,FrameGeneration,Generator,Sharpening,Reflex,Blur}.Any(v=>string.IsNullOrWhiteSpace(v)||v.IndexOfAny(['\r','\n',';','#','='])>=0))
            throw new InvalidDataException("画面选项含有无效值。");
    }
    // Caller holds the installation lock; every write preserves other keys and comments.
    public void Store(string root, IReadOnlyDictionary<string, string>? detailEdits = null, Action? saveLanguage = null)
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
        string? nextPicture = IniFile.Render(settings, ("picture", pictureValues), ("untested", experimental));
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
        var written = new Stack<(string Path, byte[]? Previous)>();
        try
        {
            foreach (var (path, next) in new[] { (options, nextOptions), (managerRate, nextRate), (providerPath, nextProvider), (settings, nextPicture) })
            {
                if (next == null) continue;
                byte[]? old = File.Exists(path) ? File.ReadAllBytes(path) : null;
                LocalFiles.Text(path, next);
                written.Push((path, old));
            }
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
    public static Dictionary<string,string> Read(string file,string scope)
    {
        var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(!File.Exists(file))return map;
        string current="";
        foreach(var line in File.ReadLines(file))
        {
            var t=line.Trim(); if(t.StartsWith('[')&&t.EndsWith(']')){current=t[1..^1];continue;}
            var m=Assignment.Match(line);
            if(current.Equals(scope,StringComparison.OrdinalIgnoreCase)&&m.Success)map[m.Groups[2].Value]=m.Groups[4].Value.Trim();
        }
        return map;
    }
    public static string? Render(string file, params (string Scope, Dictionary<string,string> Values)[] changes)
    {
        var prior=File.Exists(file)?File.ReadAllText(file):"";
        string next = prior;
        foreach (var (scope, values) in changes)
            if (values.Count > 0) next = Merge(next, scope, values);
        return next == prior ? null : next;
    }
    static string Merge(string prior,string scope,Dictionary<string,string> values)
    {
        var eol=prior.Contains("\r\n")?"\r\n":"\n";
        var lines=prior.Replace("\r\n","\n").Split('\n').ToList();
        if(lines.Count>0 && lines[^1]=="")lines.RemoveAt(lines.Count-1);
        string current=""; bool found=scope==""; int insertion=lines.Count;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<lines.Count;i++)
        {
            var t=lines[i].Trim();
            if(t.StartsWith('[')&&t.EndsWith(']'))
            {
                if(current.Equals(scope,StringComparison.OrdinalIgnoreCase)) insertion=i;
                current=t[1..^1]; if(current.Equals(scope,StringComparison.OrdinalIgnoreCase)){found=true;insertion=lines.Count;} continue;
            }
            if(!current.Equals(scope,StringComparison.OrdinalIgnoreCase))continue;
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
