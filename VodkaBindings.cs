using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

// LARP names its inputs after actions from a different pad layout. Match the
// buttons emitted by build_bindings, not the English names of the actions.
internal static class VodkaBindings
{
    internal const string Header = "# GTAVI OneClick - LARP keyboard profile";
    // F10 Reset replaces even our header. Check the complete layout, including
    // comments and ordered names. Newer builds renamed the Controls tab.
    static bool IsResetLayout(string text)
    {
        string layout = Regex.Replace(text.ReplaceLineEndings("\n"), @"(?m)^([A-Za-z][A-Za-z0-9_]*) = [^#\r\n]+$", "$1 =");
        return System.Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(layout))) is
            "001009D725332007A09305F33E96CE2F876EB65D08CD1924106F15F9BBD325E9" or // F10 → Controls
            "94784CF22EF961864C0757B72B787C66245CF191DC65A28A887F92B7ACAA12BC";   // F10 → Key bindings
    }

    internal static string PathFor(VodkaRuntime runtime, bool follow) =>
        Path.Combine(runtime.Data, runtime.UsesControlsIni
            ? follow ? "oneclick-larp-controls.ini" : "controls.ini"
            : follow ? "oneclick-larp-bindings.ini" : "bindings.ini");

    internal static string? Read(string path, bool strictUtf8 = false)
    {
        LocalFiles.NoLinks(path);
        if (Directory.Exists(path)) throw new IOException("键位文件路径被目录占用。" + path);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 512 * 1024) throw new IOException("键位文件异常过大，已保留原文件。" + path);
        // VODKA edits its own bindings as UTF-8. Keep its BOM when changing
        // flags and never round-trip invalid bytes through replacement chars.
        if (strictUtf8)
        {
            try { return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)); }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException("VODKA 独立键位需要 UTF-8 编码，已保留原文件。" + path, ex);
            }
        }
        // LARP also accepts UTF-16 with a BOM and legacy comments.
        return File.ReadAllText(path, Encoding.UTF8);
    }

    static Dictionary<string, string> Parse(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in text.Split('\n'))
        {
            string pair = line.Split(['#',';'], 2)[0].Trim();
            int eq = pair.IndexOf('=');
            if (eq < 1 || pair.StartsWith('[')) continue;
            string value = pair[(eq + 1)..].Trim();
            if (value.Length > 0) result[pair[..eq].Trim().TrimStart('\uFEFF')] = value;
        }
        return result;
    }

    internal static string? Key(string key)
    {
        string s = key.ToUpperInvariant();
        if (s.Length == 1 && char.IsAsciiLetterOrDigit(s[0])) return s;
        if (s.StartsWith("0X", StringComparison.Ordinal) &&
            byte.TryParse(s.AsSpan(2), NumberStyles.AllowHexSpecifier, null, out byte vk) && vk is > 0 and < 255)
            return $"0x{vk:X2}";
        if (Regex.IsMatch(s, @"^(?:F(?:[1-9]|1[012])|NUM(?:PAD)?[0-9])\z")) return s.Replace("NUMPAD","NUM");
        return s switch
        {
            "LEFTMOUSE" or "LMB" => "MOUSE1", "RIGHTMOUSE" or "RMB" => "MOUSE2", "MMB" => "MOUSE3",
            "XBUTTON1" => "MOUSE4", "XBUTTON2" => "MOUSE5", "RETURN" => "ENTER", "BACK" => "BACKSPACE",
            "SPACEBAR" => "SPACE", "ESCAPE" => "ESC", "CAPS" => "CAPSLOCK", "CONTROL" => "CTRL",
            "LEFT_SHIFT" or "LEFTSHIFT" => "LSHIFT", "RIGHT_SHIFT" or "RIGHTSHIFT" => "RSHIFT",
            "LEFT_CTRL" or "LEFTCTRL" or "LCONTROL" => "LCTRL", "RIGHT_CTRL" or "RIGHTCTRL" or "RCONTROL" => "RCTRL",
            "LEFT_ALT" or "LEFTALT" or "LMENU" => "LALT", "RIGHT_ALT" or "RIGHTALT" or "RMENU" => "RALT",
            "MENU" => "ALT", "ARROW_UP" => "UP", "ARROW_DOWN" => "DOWN", "ARROW_RIGHT" => "RIGHT", "ARROW_LEFT" => "LEFT",
            "PGUP" => "PAGEUP", "PGDN" => "PAGEDOWN", "DEL" => "DELETE", "INS" => "INSERT",
            "NUMMULTIPLY" or "NUMPADMULTIPLY" or "NUM*" => "0x6A",
            "NUMADD" or "NUMPADADD" or "NUMPLUS" or "NUM+" => "0x6B",
            "NUMSUBTRACT" or "NUMPADSUBTRACT" or "NUMMINUS" or "NUM-" => "0x6D",
            "NUMDECIMAL" or "NUMPADDECIMAL" or "NUM." => "0x6E", "NUMDIVIDE" or "NUMPADDIVIDE" or "NUM/" => "0x6F",
            "-" => "MINUS", "=" or "PLUS" => "EQUALS", "." or "DOT" => "PERIOD", "/" => "SLASH",
            "[" => "LBRACKET", "]" => "RBRACKET", "\\" => "BACKSLASH", "TILDE" or "\u0060" => "GRAVE", "'" => "QUOTE",
            "MOUSE1" or "MOUSE2" or "MOUSE3" or "MOUSE4" or "MOUSE5" or "SPACE" or "SHIFT" or "LSHIFT" or "RSHIFT"
            or "CTRL" or "LCTRL" or "RCTRL" or "ALT" or "LALT" or "RALT" or "TAB" or "ENTER" or "ESC" or "BACKSPACE"
            or "UP" or "DOWN" or "LEFT" or "RIGHT" or "CAPSLOCK" or "INSERT" or "DELETE" or "HOME" or "END"
            or "PAGEUP" or "PAGEDOWN" or "MINUS" or "EQUALS" or "COMMA" or "PERIOD" or "SLASH" or "SEMICOLON"
            or "LBRACKET" or "RBRACKET" or "BACKSLASH" or "GRAVE" or "QUOTE" => s,
            _ => null
        };
    }

    static string[] Keys(string? value, string fallback)
    {
        if (value?.ToLowerInvariant() is "none" or "unbound" or "off") return [];
        var parsed = (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(Key).OfType<string>().Distinct().ToArray();
        return parsed.Length != 0 || fallback.Length == 0 ? parsed : [fallback];
    }

    internal static string Convert(string? controls, string? native, string input, bool forVodka=true)
    {
        var source = Parse(controls ?? "");
        var preset = source.GetValueOrDefault("profile")?.ToLowerInvariant();
        bool classic = preset is not ("modern" or "default" or "custom") &&
            source.Keys.All(k => k.ToLowerInvariant() is "profile" or "enabled" or "sensitivity" or "mouse_sensitivity"
                or "ads_sensitivity" or "invert_y" or "wheel_invert" or "lmb_melee" or "keyboard_driving"
                or "vehicle_auto_center" or "walk_scale" or "stick_drag_range" or "flight_mouse");
        if (controls == null || classic)
        {
            using var reader = new StreamReader(typeof(VodkaBindings).Assembly.GetManifestResourceStream("LarpManager.keyboard.ini")!);
            foreach (var (k,v) in Parse(reader.ReadToEnd())) source.TryAdd(k,v);
            if (controls != null)
            {
                // Options-only controls.ini loads LARP's Classic preset. It differs
                // from the launcher's default profile in the following bindings.
                source["jump"] = "B";
                source["cover"] = "Q, MOUSE3";
                source["view"] = "V, M";
                source["flight_yaw_left"] = "A, NUM7";
                source["flight_yaw_right"] = "D, NUM9";
                source["flight_pitch_down"] = "NUM8, I";
                source["flight_pitch_up"] = "NUM5, K";
            }
        }
        var local = Parse(native ?? "");
        string[] Bind(string fallback, params string[] names)
        {
            foreach (string name in names)
            {
                if (!source.TryGetValue(name, out var value)) continue;
                if (value.ToLowerInvariant() is "none" or "unbound") return [];
                var parsed = Keys(value, "");
                if (parsed.Length > 0) return parsed;
            }
            return fallback.Length > 0 ? [fallback] : [];
        }
        string One(string fallback, params string[] names) => Bind(fallback, names).FirstOrDefault() ?? "none";
        static string List(params IEnumerable<string>[] groups)
        {
            var result = string.Join(", ", groups.SelectMany(g => g).Distinct());
            return result.Length > 0 ? result : "none";
        }
        // LARP's trigger_for_seat adds the default mouse button only for
        // keyboard bindings. A custom side button replaces that fallback.
        string Trigger(string mouse, string fallback, params string[] names)
        {
            var binding = Bind(fallback, names).FirstOrDefault();
            if (binding == null) return mouse;
            return VodkaKeyGuide.IsMouse(VodkaKeyGuide.Canonical(binding)) ? binding : List([mouse, binding]);
        }
        string Flag(string name, string fallback = "1") => local.GetValueOrDefault(name)?.ToLowerInvariant() switch
        {
            "true" or "on" or "yes" or "1" => "1", "false" or "off" or "no" or "0" => "0", _ => fallback
        };
        string Sensitivity(string name, string fallback)
        {
            var value = local.GetValueOrDefault(name);
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && float.IsFinite(n) && n > 0 ? value! : fallback;
        }

        var keys = new Dictionary<string,string>
        {
            ["Enabled"] = "1", ["AutoPadLayout"] = "0", ["Sprint"] = "none",
            ["MoveUp"] = List(Bind("W","moveup","move_up")), ["MoveDown"] = List(Bind("S","movedown","move_down")),
            ["MoveLeft"] = List(Bind("A","moveleft","move_left")), ["MoveRight"] = List(Bind("D","moveright","move_right")),
            ["A"] = List(Bind("SHIFT","a","sprint"), Bind("ENTER","confirm")),
            ["B"] = List(Bind("R","b","reload"), Bind("BACKSPACE","cancel")),
            ["X"] = List(Bind("SPACE","x","jump"), Bind("","melee")),
            ["Y"] = List(Bind("F","y","enter_vehicle")),
            ["LS"] = List(Bind("CTRL","ls","crouch")), ["RS"] = List(Bind("C","rs","look_behind")),
            ["LB"] = List(Bind("TAB","lb","weapon_wheel")), ["RB"] = List(Bind("Q","rb","cover")),
            ["LT"] = Trigger("MOUSE2","Z","lt","aim_key"),
            ["RT"] = Trigger("MOUSE1","X","rt","shoot_key"),
            ["Menu"] = List(Bind("ESC","menu","start"), Bind("P","pause"), Bind("M","map")),
            ["View"] = List(Bind("V","view","back","select")),
            ["DpadUp"] = List(Bind("UP","dpadup","dpad_up"), ["1"]),
            ["DpadDown"] = List(Bind("DOWN","dpaddown","dpad_down"), ["2"]),
            ["DpadLeft"] = List(Bind("LEFT","dpadleft","dpad_left"), ["3"]),
            ["DpadRight"] = List(Bind("E","interact"), Bind("RIGHT","dpadright","dpad_right"), ["4"]),
            ["Focus"] = List(Bind("CAPSLOCK","focus")),
            ["RightStickMouse"] = One("ALT","rightstickmouse","right_stick_mouse"),
            ["LookUp"] = List(Bind("I","rightstickup","right_stick_up")),
            ["LookDown"] = List(Bind("K","rightstickdown","right_stick_down")),
            ["LookLeft"] = List(Bind("J","rightstickleft","right_stick_left")),
            ["LookRight"] = List(Bind("L","rightstickright","right_stick_right")),
            ["KeyboardDriving"] = source.GetValueOrDefault("keyboard_driving")?.ToLowerInvariant() switch
            {
                "1" or "on" or "true" => "1", null when classic || preset == "classic" => "1", _ => "0"
            },
            ["Handbrake"] = One("SPACE","handbrake"), ["Horn"] = One("","horn"), ["Headlights"] = One("","headlights"),
            ["AircraftYawLeft"] = One("Q","flight_yaw_left","flightyawleft"),
            ["AircraftYawRight"] = One("E","flight_yaw_right","flightyawright"),
            ["AircraftGear"] = One("G","flight_gear","flightgear")
        };
        // Menu input drops mouse button presses. Keep the launcher's middle
        // click for X, but put its usable keyboard alternative on the cap.
        if (forVodka && keys["X"] == "MOUSE3, B") keys["X"] = "B, MOUSE3";

        // VODKA consumes MoveUp/Down as throttle and rejects pitch bindings
        // already in use. Prefer LARP's free alternatives, normally Num8/Num5.
        var used = new HashSet<string>();
        // A generic modifier overlaps either side. Treat hexadecimal VK names
        // for letters and modifiers the same as the names written by F10.
        static string[] Physical(string key) => VodkaKeyGuide.Physical(key);
        // The pilot's yaw buttons do not suppress stick axes. Classic's
        // A/D would roll and yaw at the same time. Prefer its Num7/9.
        if (forVodka && keys["KeyboardDriving"] == "1")
        {
            var axes = new HashSet<string>(new[] { "MoveUp","MoveDown","MoveLeft","MoveRight",
                "LookUp","LookDown","LookLeft","LookRight","RightStickMouse","Focus" }
                .SelectMany(name => keys[name].Split(", ")).SelectMany(Physical));
            foreach (var side in new[] { "Left", "Right" })
            {
                string name = "AircraftYaw" + side;
                string suffix = side.ToLowerInvariant();
                var candidates = Bind("", "flight_yaw_" + suffix, "flightyaw" + suffix);
                if (axes.Overlaps(Physical(keys[name])) && candidates.FirstOrDefault(k =>
                        !axes.Overlaps(Physical(k)) && !VodkaKeyGuide.Reserved(k)) is { } alternative)
                    keys[name] = alternative;
                axes.UnionWith(Physical(keys[name]));
            }
        }
        bool Reserve(string key)
        {
            var physical = Physical(key);
            if (used.Overlaps(physical)) return false;
            used.UnionWith(physical);
            return true;
        }
        foreach (var (name, value) in keys)
            if (name is not ("KeyboardDriving" or "Enabled" or "AutoPadLayout"))
                foreach (var key in value.Split(", ")) used.UnionWith(Physical(key));
        // The dedicated mouse drag buttons and walk keys suppress LARP's
        // fallback clicks, even though VODKA has no equivalent drag binding.
        foreach (string action in new[] { "walk", "left_stick_drag", "right_stick_drag" })
            foreach (var key in Bind("", action)) used.UnionWith(Physical(key));
        void AddAlternate(string action, string key)
        {
            if (!Reserve(key)) return;
            keys[action] = keys[action] == "none" ? key : keys[action] + ", " + key;
        }
        // VODKA has no vehicle-only alias. Never bind Q to both RB and
        // D-pad left if LARP also uses it for cover. Accept free alternatives.
        foreach (var key in Bind("", "radio_wheel")) AddAlternate("DpadLeft", key);
        // LARP maps unclaimed mouse buttons to RS, LB and RB. For example
        // Mouse3 must not trigger a stick click if it is already bound to X.
        AddAlternate("RS", "MOUSE3");
        AddAlternate("LB", "MOUSE4");
        AddAlternate("RB", "MOUSE5");
        string Pitch(string a, string b, string fallback) => List(Bind(fallback,a,b).Where(k => !VodkaKeyGuide.Reserved(k) && Reserve(k)));
        keys["AircraftPitchForward"] = Pitch("flight_pitch_down","flightpitchdown","NUM8");
        keys["AircraftPitchBack"] = Pitch("flight_pitch_up","flightpitchup","NUM5");
        // Q is taken by yaw in the pilot seat. VODKA's Space fallback
        // requires Space to be X only, whereas this layout binds it to A.
        // Retain the player's first free flight alternate, never a second
        // action on an occupied key or a new key on an explicit unbind.
        string[] CanonicalKeys(string id) => keys[id].Split(", ").Select(VodkaKeyGuide.Canonical).ToArray();
        var yaw = CanonicalKeys("AircraftYawLeft").Concat(CanonicalKeys("AircraftYawRight")).ToHashSet();
        if (forVodka && keys["KeyboardDriving"] == "1" && keys["RB"] != "none" &&
            CanonicalKeys("RB").All(yaw.Contains) && !VodkaKeyGuide.PilotSpaceAvailable(CanonicalKeys))
        {
            foreach (string key in Bind("", "flight_fire","flightfire"))
            {
                if (VodkaKeyGuide.Reserved(key) || used.Overlaps(Physical(key))) continue;
                AddAlternate("RB", key);
                break;
            }
        }
        var vehicleAim = Keys(local.GetValueOrDefault("VehicleAim"),"MOUSE2").FirstOrDefault();
        keys["VehicleAim"] = vehicleAim == null ? "none" : Reserve(vehicleAim) ? vehicleAim : "MOUSE2";
        // Keep VODKA-only actions only when they won't steal a LARP key.
        foreach (var (name,fallback) in new[] { ("QuickThrow","G"), ("SwitchShoulder","X"), ("Dive","CTRL") })
        {
            var key = Keys(local.GetValueOrDefault(name),fallback).FirstOrDefault();
            keys[name] = key != null && Reserve(key) ? key : "none";
        }
        keys["NativeActions"] = Flag("NativeActions");
        keys["WheelWeaponSwitch"] = Flag("WheelWeaponSwitch");
        keys["Sensitivity"] = Sensitivity("Sensitivity","0.135");
        keys["AimSensitivity"] = Sensitivity("AimSensitivity","0.0015");
        keys["NativeAim"] = input == "mnk" ? "1" : Flag("NativeAim");
        keys["InvertY"] = Flag("InvertY","0");
        keys["MenuMouse"] = Flag("MenuMouse");
        keys["VehicleAutoCenter"] = local.GetValueOrDefault("VehicleAutoCenter")?.ToLowerInvariant() switch
        {
            "on" or "1" or "true" => "on", "off" or "0" or "false" => "off", _ => "auto"
        };
        return Header + "\n# Edit LARP controls.ini or disable keyboard sync in the launcher.\n"
            + string.Join("\n", keys.Select(k => $"{k.Key} = {k.Value}")) + "\n";
    }

    static string? Source(string larp) => LarpControls.Find(larp) is {} path ? Read(path) : null;

    // These hosts use the first existing controls.ini for both loading and
    // F10 edits. Older launches could therefore edit a versioned runner file
    // even though the environment pointed at a still-missing independent file.
    static string? RunnerKeys(VodkaRuntime runtime, VodkaBuild build)
    {
        if (runtime.Engine is not ("tequila" or "emu")) return null;
        string path = LocalFiles.Inside(runtime.BuildPath(build), "runner/controls.ini");
        LocalFiles.NoLinks(path);
        return new FileInfo(path) is { Exists:true, Length: <= 512 * 1024 } ? path : null;
    }

    internal static void PreserveRunnerKeysLocked(VodkaRuntime runtime, VodkaBuild old)
    {
        if (runtime.Engine is not ("tequila" or "emu")) return;
        string path = PathFor(runtime, false);
        LocalFiles.NoLinks(path);
        if (File.Exists(path) || Directory.Exists(path) || RunnerKeys(runtime, old) is not {} source) return;
        Directory.CreateDirectory(runtime.Data);
        File.Copy(source, path, overwrite:false);
    }

    // Read the exact plan that would be used by the next launch. Opening the
    // panel must not write files or reload bindings in a running game.
    internal static string Preview(string larp, VodkaRuntime? runtime, string input, bool follow)
    {
        if (input == "pad") return "仅手柄模式不使用键鼠映射。";
        string? text;
        if (runtime == null || runtime.UsesControlsIni)
        {
            string? source = runtime == null || follow ? Source(larp) : Read(PathFor(runtime, false));
            if (runtime != null && source == null)
            {
                if (!follow && runtime.Installed() is {} build && RunnerKeys(runtime, build) is {} path)
                    source = Read(path);
                source ??= "profile = classic\n";
            }
            text = Convert(source, null, input, forVodka:false);
        }
        else
        {
            var plan = Plan(larp, runtime, input, follow);
            text = plan.Text ?? Read(plan.Path);
        }
        if (string.IsNullOrWhiteSpace(text)) return "尚无独立键位文件。首次启动后可在 F10 → Key bindings（旧版为 Controls）查看。";
        if (runtime is { UsesControlsIni:false }) return new VodkaKeyGuide(text).Summary();
        var keys = Parse(text);
        string KeyText(string id, bool first = false)
        {
            var raw = keys.GetValueOrDefault(id);
            if (raw == null) return "未指定";
            if (raw.ToLowerInvariant() is "none" or "unbound" or "off") return "未绑定";
            var list = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string Friendly(string key) => key.ToUpperInvariant() switch
            {
                "MOUSE1" => "鼠标左键", "MOUSE2" => "鼠标右键", "MOUSE3" => "鼠标中键",
                "MOUSE4" => "鼠标侧键 1", "MOUSE5" => "鼠标侧键 2",
                "SPACE" => "空格", "UP" => "↑", "DOWN" => "↓", "LEFT" => "←", "RIGHT" => "→",
                _ => key.ToUpperInvariant()
            };
            return string.Join("/", (first ? list.Take(1) : list).Select(Friendly));
        }
        string Row(params string[] names) => string.Join("　", names.Select(n => n + "  " + KeyText(n)));
        var rows = new List<string>
        {
            Row("A", "B", "X", "Y"),
            Row("LB", "RB", "LT", "RT"),
            Row("LS", "RS", "Menu", "View"),
            $"十字键 ↑ {KeyText("DpadUp")}　↓ {KeyText("DpadDown")}　← {KeyText("DpadLeft")}　→ {KeyText("DpadRight")}",
            $"左摇杆 ↑ {KeyText("MoveUp")}　← {KeyText("MoveLeft")}　↓ {KeyText("MoveDown")}　→ {KeyText("MoveRight")}",
            $"右摇杆 ↑ {KeyText("LookUp")}　← {KeyText("LookLeft")}　↓ {KeyText("LookDown")}　→ {KeyText("LookRight")}",
        };
        if (keys.GetValueOrDefault("MoveRight") is { } right && !Unbound(right) &&
            keys.GetValueOrDefault("LookLeft") is { } left && !Unbound(left))
            rows.Add($"双摇杆向内点火　{KeyText("MoveRight", true)} + {KeyText("LookLeft", true)}");
        if (keys.GetValueOrDefault("KeyboardDriving")?.ToLowerInvariant() is "1" or "true" or "on")
        {
            rows.Add($"驾驶　手刹 {KeyText("Handbrake")}　喇叭 {KeyText("Horn")}　车灯 {KeyText("Headlights")}");
        }
        return string.Join("\n", rows);
        static bool Unbound(string value) => value.ToLowerInvariant() is "none" or "off" or "unbound";
    }

    internal static (string Path, string? Text) Plan(string larp, VodkaRuntime runtime, string input, bool follow)
    {
        string path = PathFor(runtime, follow);
        if (input == "pad") return (path, null);
        if (!follow)
        {
            if (!runtime.UsesControlsIni) return (path, VodkaProfile.InputFlags(path, input));
            LocalFiles.NoLinks(path);
            if (!File.Exists(path) && runtime.Installed() is {} build && RunnerKeys(runtime, build) is {} runner &&
                Read(runner) is {} text) return (path, LarpControls.EnabledCopy(text));
            return (path, null);
        }
        string? prior = Read(path);
        if (prior != null && !prior.StartsWith(Header + "\n", StringComparison.Ordinal) &&
            !prior.StartsWith(Header + "\r\n", StringComparison.Ordinal) &&
            !IsResetLayout(prior))
            throw new IOException("同步文件名已被占用，已保留原文件。请关闭「跟随 LARP 键位」或移开 " + path);
        // LARP strips inherited overrides and searches these locations in order.
        // A present but empty file explicitly selects Classic and stops the search.
        string? source = Source(larp);
        string next = runtime.UsesControlsIni
            ? Header + "\n" + LarpControls.EnabledCopy(source ?? "profile = classic\n")
            : Convert(source, prior ?? Read(PathFor(runtime, false)), input);
        return (path, next == prior ? null : next);
    }

    // Also called inside the worker's installation locks, immediately before launch.
    internal static string ApplyLocked(string larp, VodkaRuntime runtime, string input, bool follow)
    {
        var plan = Plan(larp, runtime, input, follow);
        if (plan.Text != null) LocalFiles.Text(plan.Path, plan.Text);
        else if (runtime.UsesControlsIni && !follow && input is ("auto" or "mnk") && File.Exists(plan.Path))
            LarpControls.Enable(plan.Path);
        return plan.Path;
    }

    internal static void Refresh(Preferences prefs, VodkaRuntime runtime, string? input = null)
    {
        var profile = prefs.Profile(runtime.Engine);
        input ??= profile.VodkaInput ?? prefs.Input;
        if (!profile.VodkaFollowLarpKeys || input == "pad") return;
        runtime.ValidateLocation(prefs.InstallRoot, prefs.GameDir);
        using var larpLock = LocalFiles.Lock(prefs.InstallRoot);
        using var vodkaLock = runtime.Lock();
        LocalFiles.RequireStopped(prefs.InstallRoot);
        runtime.RequireStopped();
        ApplyLocked(prefs.InstallRoot, runtime, input, true);
    }
}
