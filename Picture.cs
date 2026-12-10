using System.Globalization;
using System.Text.RegularExpressions;

namespace LarpManager;

public sealed record Picture(string Resolution, string Upscaler, string Quality, string FrameGeneration,
    string Generator, string Sharpening, string Reflex, string Blur, string Fps)
{
    public static Picture Recommended => new("2560x1440","dlss","quality","off","fsr","0.2","on","off","30");
    public Picture ForPlatform(GpuPlatform? platform) => platform==GpuPlatform.Amd
        ? this with { Upscaler=Upscaler=="dlss"?"fsr":Upscaler, Generator=Generator=="dlss"?"fsr":Generator, Reflex="off" }
        : this;
    public static Picture Load(string root)
    {
        var path=Path.Combine(root,LocalFiles.Picture);
        if(!File.Exists(path)) return Recommended;
        var values=IniFile.Read(path,"picture");
        string Get(string key) => values.GetValueOrDefault(key,"default");
        var fps=IniFile.Read(Path.Combine(root,"options.ini"),"").GetValueOrDefault("frame_rate","60");
        return new(Get("resolution"),Get("upscaler"),Get("upscaler_mode"),Get("frame_generation"),
            Get("frame_generator"),Get("upscaler_sharpening"),Get("reflex"),Get("motion_blur"),fps);
    }
    public void Validate()
    {
        if (FrameGeneration is not ("off" or "default") && Upscaler=="off")
            throw new InvalidOperationException("插帧需要启用 DLSS 或 FSR 超分。");
        if(Fps is not ("30" or "40" or "60")) throw new InvalidOperationException("请选择有效的帧率上限。");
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
            ["frame_generation"]=FrameGeneration,["frame_generator"]=Generator,["upscaler_sharpening"]=Sharpening,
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
        string? nextOptions = IniFile.Render(options, ("", new() { ["frame_rate"] = Fps }));
        var written = new Stack<(string Path, byte[]? Previous)>();
        try
        {
            foreach (var (path, next) in new[] { (options, nextOptions), (settings, nextPicture) })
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
