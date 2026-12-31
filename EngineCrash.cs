using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed record EngineCrash(DateTimeOffset Time, int Pid, string Code, bool Gpu, string? TitleOffset)
{
    internal static string Log(string root) => Path.Combine(LocalFiles.BasePath(root), "data", NativeSaves.TitleId, "crashes.log");
    string Summary => (Gpu ? "显卡设备异常" : "引擎异常") + (Code == "" ? "" : " " + Code);
    // The first site was reproduced locally. The rest follow VODKA v0.6.3
    // launcher/src-tauri/src/process.rs (diagnose_run), limited to this title build.
    internal bool FirstLaunchSignature => Code == "0x80000003" && TitleOffset == "19f4f58";
    string? VodkaHint => FirstLaunchSignature ? "曾在 VODKA 新目录首启时遇到此异常。可在原目录重试一次，无需重新部署。若仍失败，请校验引擎文件。" :
        (Code, TitleOffset) switch
    {
        ("0x80000003", "3e42541") => @"请检查游戏本体目录中的 data\ttdb\graphics\ttdb_graphics.ttpf 是否完整。",
        ("0x80000003", "2237178" or "2237320") => "请检查游戏本体目录中的 appdata0.rpf 是否完整。",
        ("0x80000003", "1ce6e13" or "29defb1") => "请检查游戏本体的 .rpf 资源包是否完整。",
        ("0x80000003", "2219650") => "如果使用 Series S 和原生画质或 DLAA，可尝试超分质量或性能档。",
        ("0x80000003" or "0xC0000005", "2215c35" or "23cf683") => "可能出现长时间卡顿或编译超时。请保留着色器缓存，退出后重试。",
        _ => null
    };
    internal string Description(bool vodka = false) => $"{Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ·  {Summary}。" +
        (vodka && VodkaHint is {} hint ? hint :
        Gpu ? "可先关闭插帧或降低纹理占用后重试。" :
        "这条记录不能单独确定原因。若反复出现，请先校验引擎文件。");

    internal static EngineCrash? Latest(string root)
    {
        string path = Log(root);
        LocalFiles.NoLinks(path);
        if (!File.Exists(path)) return null;
        // Only inspect the last record. A partial write must never attribute
        // an older crash to a new session or show raw engine output in the UI.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        int size = (int)Math.Min(file.Length, 64 * 1024);
        file.Position = file.Length - size;
        byte[] buffer = new byte[size];
        file.ReadExactly(buffer);
        string tail = Encoding.UTF8.GetString(buffer);
        int start = tail.LastIndexOf("\nunix time ", StringComparison.Ordinal) + 1;
        var header = Regex.Match(tail[start..], @"\Aunix time ([0-9]{1,12}), process ([0-9]{1,10})\r?\n(?:larp|tequila|xbox|emu-xbox|clancy|vodka-continued|vodka-reborn|anachronic): (unhandled exception|host GPU failure:)([^\r\n]*)");
        if (!header.Success || !long.TryParse(header.Groups[1].Value, out long unix) || unix > 253402300799 ||
            !int.TryParse(header.Groups[2].Value, out int pid) || pid <= 0) return null;
        bool gpu = header.Groups[3].Value.StartsWith("host", StringComparison.Ordinal);
        var code = Regex.Match(header.Groups[4].Value, @"\b0x([0-9a-fA-F]{8})\b");
        if (!gpu && !code.Success) return null;
        // Match the complete fault site in the header only, never a caller in the stack.
        var site = gpu ? null : Regex.Match(header.Groups[4].Value,
            @"\A\s*0x[0-9a-f]{8} at larp-image-b99f876b74d4a77f\.dll\+0x([0-9a-f]{1,8})(?=\s|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return new(DateTimeOffset.FromUnixTimeSeconds(unix), pid, code.Success ? "0x" + code.Groups[1].Value.ToUpperInvariant() : "", gpu,
            site is { Success: true } ? site.Groups[1].Value.ToLowerInvariant() : null);
    }

    internal static string ExitCode(int code) => code < 0 ? $"0x{code:X8}" : code.ToString(CultureInfo.InvariantCulture);

    // Only the manual diagnostics button searches prior sessions. An exit
    // code alone is not a crash signature and must never trigger a repair hint.
    internal static string LatestReport(string root, bool vodka) => LatestReport(root, vodka ? "VODKA" : "LarpCity");

    internal static string LatestReport(string root, string engine)
    {
        bool vodka = engine == "VODKA";
        if (Latest(root) is {} crash) return $"{engine} 最近记录于 {crash.Description(vodka)}";
        string folder=Path.Combine(LocalFiles.BasePath(root),"logs");
        LocalFiles.NoLinks(folder);
        if (Directory.Exists(folder))
        {
            var paths=Directory.EnumerateFiles(folder,"manager-*.log").Where(path=>
                Regex.IsMatch(Path.GetFileName(path),@"\Amanager-\d{8}-\d{6}-[0-9a-f]{8}\.log\z"))
                .OrderDescending(StringComparer.Ordinal).Take(12);
            foreach (var path in paths)
            {
                try
                {
                    if (ReadExit(path,engine) is {} exit)
                        return $"{engine} 在 {exit.Time.ToLocalTime():yyyy-MM-dd HH:mm:ss} 退出，退出码 {ExitCode(exit.Code)}。" +
                            $"引擎未记录具体原因。请查看运行日志 {Path.GetFileName(path)}。";
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return $"未找到可识别的 {engine} 异常记录。";
    }

    static (DateTimeOffset Time,int Code)? ReadExit(string path,string engine)
    {
        LocalFiles.NoLinks(path);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        long length=file.Length;
        var head=new byte[(int)Math.Min(4096,length)];
        file.ReadExactly(head);
        var session=Regex.Match(Encoding.UTF8.GetString(head),
            @"(?m)^(\S{20,35})  ((?:VODKA|Vodka Continued|Vodka Reborn|Anachronic|Clancy|LMB|TEQUILA|EMU-XBOX) )?v[0-9A-Za-z.\-]{1,80}(?: Native| Legacy)?  series-[sx]  (?:auto|pad|mnk)  PID [0-9]{1,10}\r?\n");
        if (!session.Success || session.Groups[2].Value != (engine == "LarpCity" ? "" : engine + " ") ||
            !DateTimeOffset.TryParseExact(session.Groups[1].Value,"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start))return null;
        var tail=new byte[(int)Math.Min(128,length)];
        file.Position=length-tail.Length;
        file.ReadExactly(tail);
        var final=Regex.Match(Encoding.UTF8.GetString(tail),@"\n(\S{20,35})  exit (-?[0-9]{1,10})\r?\n\z");
        if (!final.Success || !int.TryParse(final.Groups[2].Value,out int code) || code==0 ||
            !DateTimeOffset.TryParseExact(final.Groups[1].Value,"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end) ||
            end<start || end>DateTimeOffset.UtcNow)return null;
        return (end,code);
    }

    internal static EngineCrash? ForSession(string? root, int pid, DateTimeOffset started)
    {
        try
        {
            if (root != null && started != default && Latest(root) is {} last && last.Pid == pid &&
                last.Time.ToUnixTimeSeconds() >= started.ToUnixTimeSeconds() && last.Time <= DateTimeOffset.UtcNow)
                return last;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    internal static IOException Exit(string message, string? root, int pid, DateTimeOffset started, bool vodka = false) =>
        new(ForSession(root, pid, started) is {} last ? message + " " + last.Description(vodka) : message);
}
