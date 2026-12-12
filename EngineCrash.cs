using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed record EngineCrash(DateTimeOffset Time, int Pid, string Code, bool Gpu, bool FirstLaunchSignature)
{
    internal static string Log(string root) => Path.Combine(LocalFiles.BasePath(root), "data", NativeSaves.TitleId, "crashes.log");
    string Summary => (Gpu ? "显卡设备异常" : "引擎异常") + (Code == "" ? "" : " " + Code);
    internal string Description(bool vodka = false) => $"{Time.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ·  {Summary}。" +
        (vodka && FirstLaunchSignature ? "曾在 VODKA 新目录首启时遇到此异常。可先在原目录重试当前版本，无需重新部署。" :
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
        var header = Regex.Match(tail[start..], @"\Aunix time ([0-9]{1,12}), process ([0-9]{1,10})\r?\nlarp: (unhandled exception|host GPU failure:)([^\r\n]*)");
        if (!header.Success || !long.TryParse(header.Groups[1].Value, out long unix) || unix > 253402300799 ||
            !int.TryParse(header.Groups[2].Value, out int pid) || pid <= 0) return null;
        bool gpu = header.Groups[3].Value.StartsWith("host", StringComparison.Ordinal);
        var code = Regex.Match(header.Groups[4].Value, @"\b0x([0-9a-fA-F]{8})\b");
        if (!gpu && !code.Success) return null;
        // Only offer this specific workaround for the title build and offset
        // reproduced on a fresh VODKA path. The exception code alone is generic.
        bool firstLaunch = !gpu && header.Groups[4].Value.Contains(
            "0x80000003 at larp-image-b99f876b74d4a77f.dll+0x19f4f58", StringComparison.OrdinalIgnoreCase);
        return new(DateTimeOffset.FromUnixTimeSeconds(unix), pid, code.Success ? "0x" + code.Groups[1].Value.ToUpperInvariant() : "", gpu, firstLaunch);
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
