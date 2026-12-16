using System.Diagnostics;
using System.Security.Cryptography;
using LarpManager;

internal static class GyroChecks
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Failed: " + message);
        Console.WriteLine("PASS " + message);
    }

    static void CheckSuspended(string home, GyroOptions p)
    {
        Check(!typeof(GyroRuntime).Assembly.GetManifestResourceNames().Any(n => n.StartsWith("LarpManager.gyro.")),
            "the standard launcher does not ship the private SDL backend");
        LocalFiles.Text(Preferences.FilePath(home), """{"Gyro":{"Mode":1,"Gain":150,"InvertX":true},"Input":"pad","ButtonPrompts":"xbox"}""");
        var prefs = Preferences.Load(home);
        Check(prefs is { Input:"pad", ButtonPrompts:"xbox", Gyro: { Mode:0, Gain:150, InvertX:true } },
            "an old LT profile is off, with tuning, controller mode and prompts preserved");
        prefs.Store(home);
        using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Preferences.FilePath(home)));
        Check(saved.RootElement.GetProperty("Gyro").GetProperty("Mode").GetInt32() == 0,
            "saving an upgraded profile persists the disabled mode");
        string[] keys = ["LARP_SDL_PATH", "LARP_DS_SDL", GyroRuntime.Request, GyroRuntime.Variable, GyroRuntime.ProbeVariable];
        foreach (bool vodka in new[] { false, true })
        {
            var start = new ProcessStartInfo();
            var env = start.Environment;
            env["LARP_PROMPTS"] = "xbox";
            env[vodka ? "LARP_MNK" : "LARP_CONTROLS"] = vodka ? "0" : "pad";
            foreach (var key in keys) env[key] = p.Encode();
            GyroRuntime.SetRequest(start, p);
            Check(!keys.Any(env.ContainsKey), $"worker ignores enabled gyro and inherited overrides, VODKA={vodka}");
            // A worker may also be launched directly with a valid request.
            foreach (var key in keys) env[key] = p.Encode();
            Check(GyroRuntime.Configure(start, vodka, home) == null && !keys.Any(env.ContainsKey) &&
                env["LARP_PROMPTS"] == "xbox" && (vodka ? env["LARP_MNK"] == "0" : env["LARP_CONTROLS"] == "pad") &&
                !Directory.Exists(Path.Combine(home, "gyro")), $"engine keeps normal controller input without gyro, VODKA={vodka}");
        }
    }

    internal static void Run(string home)
    {
        LocalFiles.Text(Preferences.FilePath(home), "{\"Input\":\"auto\"}");
        Check(Preferences.Load(home).Gyro == new GyroOptions(), "existing profiles start with gyro disabled");
        LocalFiles.Text(Preferences.FilePath(home), "{\"Gyro\":null,\"Input\":\"auto\"}");
        Check(Preferences.Load(home) is { Input: "auto", Gyro.Mode: 0 }, "null gyro profile handled without losing input");
        var bad = new GyroOptions { Mode = 123, Gain = -1, Damping = 6, Compensation = 99, Horizontal = 4, Vertical = 900 };
        Check(bad.Normalize() == new GyroOptions(), "reject unknown modes and invalid ranges");
        var p = new GyroOptions { Mode = 1 };
        Check(p.Encode() == "1,100,80,14,1,0,0", "recommended preset matches native parser");
        foreach (int mode in new[] { 1, 2, 3 })
        foreach (int flags in new[] { 0, 1, 2, 3 })
        {
            var custom = new GyroOptions { Mode = mode, Gain = 125, Damping = 2, Vertical = 65, Compensation = 22,
                Horizontal = 2, InvertX = (flags & 1) != 0, InvertY = (flags & 2) != 0 };
            Check(GyroOptions.Decode(custom.Encode()) == custom, $"mode {mode} flags {flags} round trip");
        }
        Check(new string?[] { null,"", "1", "1,100,80,14,1,0,0\n", "1,100,80,14,1,0,-1", "1,100,80,14,1,0,7",
            "4,100,80,14,1,0,0", "1,9999,80,14,1,0,0", "1,100,80,14,1,0,0,x", new string('9', 50) }
            .All(text => GyroOptions.Decode(text).Mode == 0), "malformed request never enables gyro");
        Check(GyroProbe.TestProfile(new GyroOptions { Gain=125 }) == new GyroOptions { Mode=1, Gain=125 } &&
            GyroProbe.TestProfile(p with { Mode=3 }).Mode == 3, "diagnostic uses selected gesture, preview-only LT when off");
        var off = new ProcessStartInfo();
        var env = off.Environment;
        foreach (string key in new[] { "LARP_SDL_PATH", "LARP_DS_SDL", GyroRuntime.Variable, GyroRuntime.Request, GyroRuntime.ProbeVariable }) env[key] = "inherited";
        GyroRuntime.SetRequest(off, null);
        Check(GyroRuntime.Configure(off, true, home) == null && !env.ContainsKey("LARP_SDL_PATH") &&
            !env.ContainsKey(GyroRuntime.Request) && !env.ContainsKey(GyroRuntime.Variable) && !env.ContainsKey(GyroRuntime.ProbeVariable) && !env.ContainsKey("LARP_DS_SDL") &&
            !Directory.Exists(Path.Combine(home, "gyro")), "disabled does not extract anything or inherit stale environment");
        var pad = new GyroProbe.Pad(0, "test");
        pad.Observe(0,0,0,0,0);
        Check(pad.Report(1).Contains("未提供"), "no IMU is not treated as ready");
        var stick = new GyroProbe.Pad(0, "XInput");
        stick.ReadStick(0, 22000, 0);
        stick.ReadStick(11467, 22000, 0);
        Check(stick.Report(1).Contains("未达到 35%") && !stick.Report(1).Contains("左扳机已响应"),
            "partial trigger input is distinct from no input and does not round up to activation");
        stick.ReadStick(11468, 0, 0);
        stick.ReadStick(7209, 80, 200);
        Check(stick.Report(1).Contains("左扳机已响应（峰值 35%）") &&
            stick.Live(1, 1).Contains("无陀螺仪数据"), "LT reports activation independently of gyro availability");
        Check(!stick.Report(1).Contains("有变化"), "idle noise and changes without LT are not mistaken for firmware mapping");
        stick.ReadStick(7208, -8000, 0);
        Check(!stick.Report(1).Contains("有变化"), "released LT does not include a later manual stick deflection");
        stick.ReadStick(32767, -8000, 0);
        Check(stick.Report(1).Contains("右摇杆有变化") && !stick.Report(1).Contains("已触发体感"),
            "XInput stick output is distinct from raw gyro");
        pad.Observe(1,1,0,0,0);
        pad.Observe(1,1,0,1,0);
        pad.Observe(1,2,float.NaN,0,0);
        Check(pad.Samples == 1 && pad.Report(2).Contains("中断"), "stale duplicate and invalid readings ignored");
        pad.Observe(1,3,0,0,0);
        pad.Observe(1,4,0,0,0);
        Check(pad.Report(5).Contains("转动手柄"), "idle readings are distinct from actual rotation");
        pad.Observe(2,6,0.5f,0,0);
        Check(pad.Report(7).Contains("转动有响应") && pad.Report(7).Contains("握姿") &&
            pad.Report(70_000_000).Contains("中断"), "live motion grip and stale diagnostics");
        Check(pad.Report(7).Contains("校准未完成") && !pad.Report(7).Contains("已触发体感"), "raw rotation cannot imply calibration or activation");
        pad.Preview(true,0,0);
        Check(pad.Report(7,2).Contains("轻点一次") && pad.Report(7,3).Contains("未检测到独立背键"), "probe identifies missing gesture");
        Check(pad.Live(7,1).Contains("35%") && pad.Live(7,2).Contains("轻点") && pad.Live(7,3).Contains("背键"),
            "calibrated live display shows the actual selected gesture");
        pad.ReadStick(32767,0,0);
        pad.Preview(true,-0.7f,0.12f);
        Check(pad.Live(7,1).Contains("左扳机 100%") && pad.Live(7,1).Contains("正在输出") &&
            !pad.Live(70_000_000,1).Contains("正在输出"), "live output requires a fresh stream");
        pad.ReadStick(0,0,0);
        pad.Preview(true,0,0);
        Check(pad.Live(7,1).Contains("左扳机 0%（峰值 100%）") && !pad.Live(7,1).Contains("正在输出") &&
            pad.Live(7,1).Contains("本次已触发"), "released LT clears live output without losing the successful peak");
        Check(pad.Report(7).Contains("已触发体感") && !pad.Report(70_000_000).Contains("已触发体感"), "only fresh output counts as motion");
        for (ulong tick = 0; tick < 3; tick++) pad.Observe(1,70_000_000 + tick,0,0,0);
        Check(pad.Report(70_000_003).Contains("校准未完成") && !pad.Report(70_000_003).Contains("已触发体感"),
            "a new sensor stream does not inherit peak output");
        pad.Observe(-1,0,0,0,0);
        Check(pad.Report(7).Contains("断开"), "unplug during probe");
        if (!GyroRuntime.Available)
        {
            CheckSuspended(home, p);
            return;
        }
        string dll = GyroRuntime.Ensure(home);
        string folder = Path.GetDirectoryName(dll)!;
        Check(Path.GetFileName(folder) == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(dll))) &&
            File.ReadAllText(Path.Combine(folder,"NOTICE.txt")).Contains("Modified SDL"), "private component and license deployed with matching digest");
        foreach (bool vodka in new[] { false, true })
        {
            var start = new ProcessStartInfo();
            start.Environment["LARP_MNK"] = "1";
            GyroRuntime.SetRequest(start,p);
            string? log = GyroRuntime.Configure(start, vodka, home);
            Check(log?.Contains(dll) == true && start.Environment[GyroRuntime.Variable] == p.Encode() &&
                !start.Environment.ContainsKey(GyroRuntime.Request) && start.Environment["LARP_SDL_PATH"] == folder &&
                start.Environment["LARP_MNK"] == "1" && start.Environment.ContainsKey("LARP_DS_SDL") == vodka,
                $"route motion backend and preserve keyboard, VODKA={vodka}");
        }
        File.WriteAllText(dll, "changed");
        bool rejected = false;
        try { GyroRuntime.Ensure(home); } catch (InvalidDataException) { rejected = true; }
        Check(rejected && File.ReadAllText(dll) == "changed", "modified runtime is never loaded or overwritten");
    }
}
