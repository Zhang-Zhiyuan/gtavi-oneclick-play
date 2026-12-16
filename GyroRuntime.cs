using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;

namespace LarpManager;

public sealed record GyroOptions
{
    public int Mode { get; init; }
    public int Gain { get; init; } = 100;
    public int Vertical { get; init; } = 80;
    public int Compensation { get; init; } = 14;
    public int Damping { get; init; } = 1;
    public int Horizontal { get; init; }
    public bool InvertX { get; init; }
    public bool InvertY { get; init; }

    internal GyroOptions Normalize() => this with
    {
        Mode = Mode is >= 0 and <= 3 ? Mode : 0,
        Gain = Gain is 50 or 75 or 100 or 125 or 150 or 200 ? Gain : 100,
        Vertical = Vertical is 50 or 65 or 80 or 100 or 125 or 150 ? Vertical : 80,
        Compensation = Compensation is 0 or 8 or 14 or 18 or 22 or 26 or 30 ? Compensation : 14,
        Damping = Damping is >= 0 and <= 2 ? Damping : 1,
        Horizontal = Horizontal is >= 0 and <= 2 ? Horizontal : 0
    };

    internal string Encode()
    {
        var p = Normalize();
        int flags = (p.InvertX ? 1 : 0) | (p.InvertY ? 2 : 0);
        return p.Mode == 0 ? "" : FormattableString.Invariant(
            $"{p.Mode},{p.Gain},{p.Vertical},{p.Compensation},{p.Damping},{p.Horizontal},{flags}");
    }

    internal static GyroOptions Decode(string? text)
    {
        if (text is not { Length: > 0 and <= 32 } || text.Split(',') is not { Length: 7 } parts) return new();
        Span<int> n = stackalloc int[7];
        for (int i = 0; i < n.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return new();
        var p = new GyroOptions { Mode = n[0], Gain = n[1], Vertical = n[2], Compensation = n[3],
            Damping = n[4], Horizontal = n[5], InvertX = (n[6] & 1) != 0, InvertY = (n[6] & 2) != 0 };
        return p.Encode() == text ? p : new();
    }
}

internal static class GyroRuntime
{
    internal const string Request = "ONECLICK_GYRO_REQUEST";
    internal const string Variable = "ONECLICK_GYRO";
    internal const string ProbeVariable = "ONECLICK_GYRO_PROBE";

    // Only a build that includes the private backend can enable motion.
    // A previous installation may still have an extracted DLL on disk.
    internal static bool Available { get; } =
        typeof(GyroRuntime).Assembly.GetManifestResourceInfo("LarpManager.gyro.dll") != null;

    static byte[] Resource(string name)
    {
        using var stream = typeof(GyroRuntime).Assembly.GetManifestResourceStream("LarpManager.gyro." + name)
            ?? throw new InvalidDataException("缺少体感组件 " + name);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    // The launcher owns this immutable directory. Engine installs, rollbacks
    // and repairs never need to patch or restore their original SDL libraries.
    internal static string Ensure(string? home = null)
    {
        string hash = System.Text.Encoding.ASCII.GetString(Resource("sha256")).Trim();
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) throw new InvalidDataException("体感组件校验信息无效。");
        string folder = Path.Combine(home ?? LocalFiles.UserFolder, "gyro", hash);
        string dll = Path.Combine(folder, "SDL3.dll");
        string notice = Path.Combine(folder, "NOTICE.txt");
        LocalFiles.NoLinks(dll);
        LocalFiles.NoLinks(notice);
        if (!File.Exists(notice)) LocalFiles.AtomicWrite(notice, f => f.Write(Resource("NOTICE.txt")));
        if (!File.Exists(dll))
        {
            var data = Resource("dll");
            if (Convert.ToHexString(SHA256.HashData(data)) != hash) throw new InvalidDataException("内置体感组件校验失败。");
            LocalFiles.AtomicWrite(dll, f => f.Write(data));
        }
        using var file = File.OpenRead(dll);
        if (Convert.ToHexString(SHA256.HashData(file)) != hash)
            throw new InvalidDataException($"体感组件校验失败。可先关闭体感瞄准，或移走此文件后重试。{dll}");
        return dll;
    }

    static void ClearOverrides(ProcessStartInfo start)
    {
        var env = start.Environment;
        env.Remove(Variable);
        env.Remove(ProbeVariable);
        env.Remove(Request);
        env.Remove("LARP_SDL_PATH");
        env.Remove("LARP_DS_SDL");
    }

    internal static void SetRequest(ProcessStartInfo worker, GyroOptions? settings)
    {
        ClearOverrides(worker);
        if (!Available) return;
        if (settings?.Encode() is { Length: > 0 } text) worker.Environment[Request] = text;
    }

    internal static string? Configure(ProcessStartInfo start, bool vodka, string? home = null)
    {
        var env = start.Environment;
        env.TryGetValue(Request, out var request);
        ClearOverrides(start);
        if (!Available) return null;
        var options = GyroOptions.Decode(request);
        if (options.Mode == 0) return null;

        string dll = Ensure(home);
        env[Variable] = options.Encode();
        env["LARP_SDL_PATH"] = Path.GetDirectoryName(dll);
        if (vodka) env["LARP_DS_SDL"] = "1";
        return $"手柄体感 · {options.Encode()} · {dll}";
    }
}
