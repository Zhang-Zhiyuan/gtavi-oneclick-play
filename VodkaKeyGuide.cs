using System.Globalization;

namespace LarpManager;

// The controller picture and the action key can differ by seat. Resolve the
// keyboard side from the same file passed to VODKA, including independent F10 edits.
internal sealed class VodkaKeyGuide
{
    internal record Section(string Title, params (string Name, string Keys)[] Rows);
    internal readonly Section[] Sections;
    internal readonly string Note;
    internal readonly bool F2Bound;
    readonly Dictionary<string, string[]> keys = new(StringComparer.OrdinalIgnoreCase);
    static readonly string[] Buttons = ["A","B","X","Y","LS","RS","LB","RB","Menu","View","DpadUp","DpadDown","DpadLeft","DpadRight"];
    static readonly string[] Axes = ["LT","RT","MoveUp","MoveDown","MoveLeft","MoveRight","LookUp","LookDown","LookLeft","LookRight","Focus","RightStickMouse"];
    static readonly string[] Singles = ["Horn","Handbrake","Headlights","RightStickMouse","AircraftYawLeft","AircraftYawRight","AircraftGear","QuickThrow","SwitchShoulder","Dive","VehicleAim"];
    static readonly string[] Multiple = [.. Buttons, .. Axes, "Sprint","AircraftPitchForward","AircraftPitchBack"];

    internal static string Canonical(string key)
    {
        if (!key.StartsWith("0x",StringComparison.OrdinalIgnoreCase) ||
            !byte.TryParse(key.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vk))
            return key.ToUpperInvariant();
        return vk switch
        {
            1=>"MOUSE1", 2=>"MOUSE2", 4=>"MOUSE3", 5=>"MOUSE4", 6=>"MOUSE5",
            8=>"BACKSPACE", 9=>"TAB", 13=>"ENTER", 14=>"WHEELUP", 15=>"WHEELDOWN",
            16=>"SHIFT", 17=>"CTRL", 18=>"ALT", 20=>"CAPSLOCK",
            27=>"ESC", 32=>"SPACE", 33=>"PAGEUP", 34=>"PAGEDOWN", 35=>"END", 36=>"HOME",
            37=>"LEFT", 38=>"UP", 39=>"RIGHT", 40=>"DOWN", 45=>"INSERT", 46=>"DELETE",
            0xA0=>"LSHIFT", 0xA1=>"RSHIFT", 0xA2=>"LCTRL", 0xA3=>"RCTRL", 0xA4=>"LALT", 0xA5=>"RALT",
            >= 0x60 and <= 0x69=>$"NUM{vk-0x60}", >= 0x70 and <= 0x7B=>$"F{vk-0x6F}",
            0xBA=>"SEMICOLON",0xBB=>"EQUALS",0xBC=>"COMMA",0xBD=>"MINUS",0xBE=>"PERIOD",0xBF=>"SLASH",
            0xC0=>"GRAVE",0xDB=>"LBRACKET",0xDC=>"BACKSLASH",0xDD=>"RBRACKET",0xDE=>"QUOTE",
            >= 0x41 and <= 0x5A or >= 0x30 and <= 0x39 => ((char)vk).ToString(),
            _ => $"0x{vk:X2}"
        };
    }
    internal static string[] Physical(string key)
    {
        string value = Canonical(key);
        return value is "SHIFT" or "CTRL" or "ALT" ? ["L"+value, "R"+value] : [value];
    }
    internal static bool Reserved(string key) => Canonical(key) is "F5" or "F6" or "F7" or "F8" or "F9" or "F10" or "LBRACKET" or "RBRACKET";
    // Given that a yaw key takes RB, the pilot can use Space only when
    // VODKA sees it on X alone. Use canonical virtual keys for both INIs.
    internal static bool PilotSpaceAvailable(Func<string,string[]> get) =>
        get("X").Contains("SPACE") && !get("AircraftYawLeft").Contains("SPACE") &&
        !get("AircraftYawRight").Contains("SPACE") && !Buttons.Any(b=>b!="X" && get(b).Contains("SPACE"));
    static string Label(string key) => key switch
    {
        "MOUSE1"=>"鼠标左键","MOUSE2"=>"鼠标右键","MOUSE3"=>"鼠标中键","MOUSE4"=>"侧键 1","MOUSE5"=>"侧键 2",
        "SPACE"=>"空格", "BACKSPACE"=>"退格", "ENTER"=>"Enter", "UP"=>"↑","DOWN"=>"↓","LEFT"=>"←","RIGHT"=>"→",
        "WHEELUP"=>"滚轮上","WHEELDOWN"=>"滚轮下","0x6A"=>"Num *","0x6B"=>"Num +","0x6D"=>"Num -","0x6E"=>"Num .","0x6F"=>"Num /",
        "CAPSLOCK"=>"Caps Lock", "SEMICOLON"=>";","EQUALS"=>"=","COMMA"=>",","MINUS"=>"-","PERIOD"=>".","SLASH"=>"/",
        "LBRACKET"=>"[","RBRACKET"=>"]","BACKSLASH"=>"\\","QUOTE"=>"'",
        _=>key
    };
    static string Name(string id) => id.Replace("_","").ToLowerInvariant() switch
    {
        "yawleft"=>"AircraftYawLeft", "yawright"=>"AircraftYawRight", "landinggear"=>"AircraftGear", var s=>s
    };

    string[] Get(string id) => keys.TryGetValue(id, out var values) ? values : [];
    static string Show(IEnumerable<string> values)
    {
        string label = string.Join("/", values.Select(Label));
        return label.Length == 0 ? "未绑定" : label;
    }
    string All(string id) => Show(Get(id));
    string Pair(string first,string second) => All(first) + "  ·  " + All(second);
    string Chord(string first, string second)
    {
        foreach (var a in Get(first))
            foreach (var b in Get(second))
                if (!Physical(a).Intersect(Physical(b)).Any()) return Label(a)+" + "+Label(b);
        return Get(first).Length != 0 && Get(second).Length != 0 ? "键位冲突" : "未绑定";
    }
    static bool Flag(string value) => value.ToLowerInvariant() switch
    {
        "true" or "yes" or "1" or "on" => true,
        "false" or "no" or "0" or "off" => false,
        _ => throw new InvalidDataException("键位开关值无效，请通过 F10 重新保存。")
    };
    static string ParseKey(string key) => key.ToUpperInvariant() switch
    {
        "WHEELUP" => "WHEELUP", "WHEELDOWN" => "WHEELDOWN", "APOSTROPHE" => "QUOTE",
        _ => Canonical(VodkaBindings.Key(key) ?? throw new InvalidDataException("发现无法识别的键名，请通过 F10 重新保存。"))
    };

    internal VodkaKeyGuide(string text)
    {
        bool driving=true, native=true, automatic=true;
        foreach (var line in text.TrimStart('\uFEFF').Split('\n'))
        {
            string pair = line.Split('#',2)[0].Trim();
            int eq = pair.IndexOf('=');
            if (eq < 1 || pair[0]=='[') continue;
            string id = Name(pair[..eq].Trim()), raw = pair[(eq+1)..].Trim();
            switch (id)
            {
                case "keyboarddriving": driving = Flag(raw); continue;
                case "nativeactions": native = Flag(raw); continue;
                case "autopadlayout": automatic = Flag(raw); continue;
            }
            bool single=Singles.Contains(id,StringComparer.OrdinalIgnoreCase);
            if (!single && !Multiple.Contains(id,StringComparer.OrdinalIgnoreCase)) continue;
            string[] values = raw.ToLowerInvariant() is "" or "none" or "off" or "unbound" ? [] :
                raw.Split(',',StringSplitOptions.TrimEntries).Select(ParseKey).Distinct().ToArray();
            keys[id] = single ? values.Take(1).ToArray() : Get(id).Concat(values).Distinct().ToArray();
        }
        if (keys.Count == 0) throw new InvalidDataException("尚未读取到 VODKA 键位。请在 F10 中保存后再试。");
        keys.TryAdd("RightStickMouse",["ALT"]);
        keys.TryAdd("Focus",["CAPSLOCK"]);
        keys.TryAdd("Handbrake",["SPACE"]);
        keys.TryAdd("Headlights",["H"]);
        keys.TryAdd("Horn",keys.Values.Any(v=>v.Contains("N")) ? [] : ["N"]);
        keys.TryAdd("AircraftGear",["G"]);
        keys.TryAdd("AircraftYawLeft",["Q"]);
        keys.TryAdd("AircraftYawRight",["E"]);
        if (!keys.ContainsKey("AircraftPitchForward") && !keys.ContainsKey("AircraftPitchBack"))
        {
            keys["AircraftPitchForward"]=["SHIFT"];
            keys["AircraftPitchBack"]=["CTRL"];
        }
        F2Bound=keys.Values.Any(v => v.Contains("F2"));
        var control = new Section("步行与互动",
            ("移动  ↑ ← ↓ →", string.Join("  ", new[]{"MoveUp","MoveLeft","MoveDown","MoveRight"}.Select(All))),
            ("A 确认 / B 返回", Pair("A","B")), ("X 动作",All("X")), ("Y 互动",All("Y")),
            ("LB  /  RB",Pair("LB","RB")), ("LT  /  RT",Pair("LT","RT")),
            ("按下左杆 / 右杆",Pair("LS","RS")), ("双杆按下",All("Focus")));
        var menu = new Section("菜单、手机与摇杆",
            ("暂停 / 地图 View",Pair("Menu","View")),("手机或车内互动 ↑",All("DpadUp")),("按住 ↓ 快速导航",All("DpadDown")),
            ("长按 ← 车载菜单 / → 同伴",Pair("DpadLeft","DpadRight")),
            ("右杆  ↑ ← ↓ →",string.Join("  ", new[]{"LookUp","LookLeft","LookDown","LookRight"}.Select(All))),
            ("右杆鼠标控制",Get("RightStickMouse").Length==0 ? "未绑定" : "按住 "+All("RightStickMouse")),
            ("点火 · 双杆向内",Chord("MoveRight","LookLeft")),
            ("快速导航切镜头",Chord("DpadDown","X")));
        var lights = native ? All("Headlights") : "原生操作已关";
        var drive = driving ? new Section("普通驾驶与吊臂",
            ("油门 / 刹车",Pair("MoveUp","MoveDown")), ("左转 / 右转",Pair("MoveLeft","MoveRight")),
            ("吊臂 · 左杆上下",Lean()), ("临时恢复左杆",ManualStick()),
            ("手刹 / 喇叭",All("Handbrake")+"  ·  "+(Get("Horn").Length==0 ? DriveButton("LS",false) : All("Horn"))),
            ("上下车 Y / 车灯",DriveButton("Y",false)+"  ·  "+lights),
            ("车内低头 B / 动作 X",DriveButton("B",false)+"  ·  "+DriveButton("X",false)),
            ("车内 RB",DriveButton("RB",false)))
            : new Section("已关闭键盘驾驶",("左杆上下",Pair("MoveUp","MoveDown")),("左杆左右",Pair("MoveLeft","MoveRight")),
                ("LT  /  RT",Pair("LT","RT")),("上下车 Y",All("Y")),("车灯",lights));
        Sections=[drive,control,driving ? Flight() : new Section("手柄直映",("按下左杆 / 右杆",Pair("LS","RS")),
            ("驾驶、船只和飞机","按手柄原布局操作"),("启用键盘驾驶","F10 → Controls")),menu];
        Note = automatic ? "按基础手柄键对照。自动布局可能调整动作，F10 改键后重新打开本页。"
            : "同一组内用 / 分隔备选键。点火时保持鼠标静止，小游戏接管摇杆时用移动键。";
    }

    string Lean()
    {
        var used = Get("Horn").Concat(Get("Handbrake")).SelectMany(Physical).ToHashSet();
        string Available(string key) => Physical(key).Any(used.Contains) ? Show(Physical(key).Where(v=>!used.Contains(v))) : key;
        return Available("SHIFT")+"  ·  "+Available("CTRL");
    }
    string ManualStick() => Get("RightStickMouse").Length==0 ? "未绑定" :
        Chord("RightStickMouse","MoveUp")+"  ·  "+Chord("RightStickMouse","MoveDown");
    string DriveButton(string id,bool boat)
    {
        // Mouse RT is routed to RB in a vehicle. Other RT keys accelerate.
        IEnumerable<string> values=Get(id);
        if (id=="RB") values=Get("RT").Where(k=>k.StartsWith("MOUSE",StringComparison.Ordinal)).Concat(values);
        return Show(values.Distinct().Where(k =>
            !Physical(k).Any(p=>p is "LSHIFT" or "RSHIFT" or "LCTRL" or "RCTRL")
            && !Get("Horn").Contains(k) && (boat || !Get("Handbrake").Contains(k))));
    }

    Section Flight()
    {
        // VODKA discards both pitch directions when either is unreachable.
        var yaw = Get("AircraftYawLeft").Concat(Get("AircraftYawRight")).ToHashSet();
        var axes = Axes.SelectMany(Get).Concat(yaw).SelectMany(Physical).ToHashSet();
        bool Free(string k) => !Reserved(k) && !axes.Overlaps(Physical(k));
        bool Conflicts(string k,string id) => Get(id).SelectMany(Physical).Intersect(Physical(k)).Any();
        var gear=Get("AircraftGear").Where(k=>Free(k) && !Buttons.Any(id=>id!="LS" && Conflicts(k,id))).ToArray();
        string[] Pitch(string id,string opposite) => Get(id).Where(k => Free(k) && !Conflicts(k,opposite) &&
            !gear.SelectMany(Physical).Intersect(Physical(k)).Any() && !Buttons.Any(b => Conflicts(k,b) &&
                !(b=="A" && Physical(k).Any(v=>v.EndsWith("SHIFT",StringComparison.Ordinal))) &&
                !(b=="LS" && gear.Length>0 && Physical(k).Any(v=>v.EndsWith("CTRL",StringComparison.Ordinal))))).ToArray();
        var forward=Pitch("AircraftPitchForward","AircraftPitchBack");
        var back=Pitch("AircraftPitchBack","AircraftPitchForward");
        bool split=forward.Length>0 && back.Length>0;
        var rb=Get("RB").Where(k=>!yaw.Contains(k)).ToList();
        if (Get("RB").Any(yaw.Contains) && PilotSpaceAvailable(Get)) rb.Add("SPACE");
        return new Section("船只与飞行驾驶席",
            ("船只跳跃 X",DriveButton("X",true)),
            ("推力增加 / 减少",split ? Pair("MoveUp","MoveDown") : Pair("RT","LT")),
            ("压低 / 抬高机头",split ? Show(forward)+"  ·  "+Show(back) : Pair("MoveUp","MoveDown")),
            ("左右横滚",Pair("MoveLeft","MoveRight")), ("左右偏航",Pair("AircraftYawLeft","AircraftYawRight")),
            ("起落架",Show(gear)),("飞行时 Y",Show(Get("Y").Where(k=>!yaw.Contains(k)))),
            ("飞行时 RB",Show(rb.Distinct())));
    }

    internal string Summary() => string.Join("\n\n",Sections.Select(s =>
        s.Title+"\n"+string.Join("\n",s.Rows.Chunk(2).Select(pair =>
            string.Join("　　 ",pair.Select(r=>r.Name+"  "+r.Keys)))))) + "\n" +
        (F2Bound ? "F2 已绑定给游戏，键位对照快捷键暂停使用。" : Note);
}
