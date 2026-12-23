using System.Globalization;

namespace LarpManager;

// The controller picture and the action key can differ by seat. Resolve the
// keyboard side from the same file passed to VODKA, including independent F10 edits.
internal sealed class VodkaKeyGuide
{
    internal record Row(string Name, string Keys, string Prompt = "—");
    internal record Section(string Title, params Row[] Rows);
    internal readonly Section[] Sections;
    internal readonly string Note;
    internal readonly bool F2Bound;
    readonly Dictionary<string, string[]> keys = new(StringComparer.OrdinalIgnoreCase);
    readonly bool sprintUsesA = true;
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
    internal static bool IsMouse(string key) => key is "MOUSE1" or "MOUSE2" or "MOUSE3" or "MOUSE4" or "MOUSE5";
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
    // prompts.rs::labels_for uses the first key with a drawable label, not
    // necessarily the first binding. Keep these separate from our readable names.
    static string Cap(IEnumerable<string> values)
    {
        foreach (string key in values)
        {
            string? text=key switch
            {
                "MOUSE1"=>"LMB", "MOUSE2"=>"RMB", "MOUSE3"=>"MMB", "MOUSE4"=>"M4", "MOUSE5"=>"M5",
                "BACKSPACE"=>"⌫","TAB"=>"Tab","ENTER"=>"↵","SPACE"=>"Space","ESC"=>"Esc","CAPSLOCK"=>"Caps",
                "SHIFT" or "LSHIFT" or "RSHIFT"=>"Shift", "CTRL" or "LCTRL" or "RCTRL"=>"Ctrl",
                "ALT" or "LALT" or "RALT"=>"Alt", "PAGEUP"=>"PgUp", "PAGEDOWN"=>"PgDn", "HOME"=>"Home",
                "END"=>"End", "INSERT"=>"Ins", "DELETE"=>"Del", "UP" or "DOWN" or "LEFT" or "RIGHT"=>Label(key),
                _ when key.Length==1 || (key.StartsWith('F') && char.IsDigit(key[1])) => key,
                _ when key.StartsWith("NUM",StringComparison.Ordinal) => "Num"+key[3..],
                _=>null
            };
            if (text!=null) return text;
        }
        return "—";
    }
    // A movement-only sprint key is a last-resort A label, not a menu key.
    string Cap(string id) => Cap(id=="A" && sprintUsesA ? Get(id).Concat(Get("Sprint")) : Get(id));
    string Caps(string first,string second) => Cap(first)+" · "+Cap(second);
    string StickCap(params string[] directions)
    {
        string[] parts=directions.Select(Cap).ToArray();
        return parts.Contains("—") ? "—" : string.Join(parts.All(s=>s.Length==1) ? "" : " ",parts);
    }
    // Mouse and wheel events cannot confirm/cancel through the menu pad.
    // Keep usable keys in the same order as the game.
    string MenuKey(string id) => Show(Get(id).Where(k => !IsMouse(k) && k is not ("WHEELUP" or "WHEELDOWN")));
    string Chord(string first, string second, params string[] excluded)
    {
        foreach (var a in Get(first))
            foreach (var b in Get(second))
                if (!excluded.Contains(a) && !excluded.Contains(b) && !Physical(a).Intersect(Physical(b)).Any())
                    return Label(a)+" + "+Label(b);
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

    internal VodkaKeyGuide(string text, VodkaKeyGuide? atLaunch = null)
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
                case "sprintmode": sprintUsesA = raw.ToLowerInvariant() is "tap" or "tapa" or "holda"; continue;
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
        keys.TryAdd("VehicleAim",["MOUSE2"]);
        keys.TryAdd("AircraftGear",["G"]);
        keys.TryAdd("AircraftYawLeft",["Q"]);
        keys.TryAdd("AircraftYawRight",["E"]);
        if (!keys.ContainsKey("AircraftPitchForward") && !keys.ContainsKey("AircraftPitchBack"))
        {
            keys["AircraftPitchForward"]=["SHIFT"];
            keys["AircraftPitchBack"]=["CTRL"];
        }
        F2Bound=keys.Values.Any(v => v.Contains("F2"));
        // VODKA builds its keyboard artwork once at startup. F10 edits affect
        // input immediately, but the cached icons may still name the old keys.
        var caps = atLaunch ?? this;
        bool changed = atLaunch != null && (keys.Count != caps.keys.Count ||
            keys.Any(p=>!caps.keys.TryGetValue(p.Key,out var old) || !old.SequenceEqual(p.Value)));
        Row Button(string title,string id) => new(title,All(id),caps.Cap(id));
        Row ButtonsRow(string title,string a,string b) => new(title,Pair(a,b),caps.Caps(a,b));
        string vertical=caps.StickCap("MoveUp","MoveDown");
        bool synced = !automatic && text.TrimStart('\uFEFF').StartsWith(VodkaBindings.Header, StringComparison.Ordinal);
        var control = new Section(synced ? "步行 · 默认手柄布局" : "步行与互动",
            new("移动  ↑ ← ↓ →", string.Join("  ", new[]{"MoveUp","MoveLeft","MoveDown","MoveRight"}.Select(All)),
                caps.StickCap("MoveUp","MoveLeft","MoveDown","MoveRight")),
            ButtonsRow(synced ? "冲刺 LS / 回看 RS" : "按下左杆 / 右杆","LS","RS"),
            ButtonsRow(synced ? "跳跃 A / 蹲下 B" : "手柄 A / B","A","B"),
            Button(synced ? "近战 X" : "X 动作","X"), Button("Y 互动","Y"),
            ButtonsRow("LB  /  RB","LB","RB"), ButtonsRow("LT  /  RT","LT","RT"),
            new("双杆按下",All("Focus"),caps.Cap("LS")+" + "+caps.Cap("RS")),
            new("菜单确认 A / 返回 B",MenuKey("A")+"  ·  "+MenuKey("B"),caps.Caps("A","B")));
        var ignition = new Row("点火 · 双杆向内",Chord("MoveRight","LookLeft"),caps.Cap("MoveRight")+" + M←");
        var menu = new Section("菜单、手机与摇杆",
            ButtonsRow("暂停 / 地图 View","Menu","View"),Button("手机或车内互动 ↑","DpadUp"),Button("按住 ↓ 快速导航","DpadDown"),
            ButtonsRow("十字键 ← / → 同伴","DpadLeft","DpadRight"),
            driving ? new Row("车载菜单 · 长按",DriveButton("DpadLeft",false),caps.Cap("DpadLeft")) : ignition,
            new("快速导航切镜头",Chord("DpadDown","X"),caps.Cap("DpadDown")+" + "+caps.Cap("X")),
            // bound_keys_of omits all four right stick directions, even if
            // LookLeft et al. have keyboard bindings. M← is a mouse direction.
            new("右杆  ↑ ← ↓ →",string.Join("  ", new[]{"LookUp","LookLeft","LookDown","LookRight"}.Select(All)),"M↑ M← M↓ M→"),
            new("右杆鼠标控制",Get("RightStickMouse").Length==0 ? "未绑定" : "按住 "+All("RightStickMouse"),"Mouse"),
            new("剧情接管 · 左杆上下",Pair("MoveUp","MoveDown"),vertical));
        var lights = native ? All("Headlights") : "原生操作已关";
        var drive = driving ? new Section("普通驾驶与吊臂",
            ignition,
            new("油门 / 刹车",Pedal("MoveUp","RT",native)+"  ·  "+Pedal("MoveDown","LT",native),caps.Caps("MoveUp","MoveDown")),
            ButtonsRow("左转 / 右转","MoveLeft","MoveRight"),
            new("吊臂 · 左杆上下",Lean(),vertical), new("临时恢复左杆",ManualStick(),vertical),
            new("手刹 / 喇叭",All("Handbrake")+"  ·  "+(Get("Horn").Length==0 ? DriveButton("LS",false) : All("Horn")),
                caps.Cap("Handbrake")+" · "+(caps.Get("Horn").Length==0 ? caps.DriveCap("LS") : caps.Cap("Horn"))),
            new("上下车 Y / 车灯",DriveButton("Y",false)+"  ·  "+lights,caps.Cap("Y")+" · —"),
            new("车内低头 B / 动作 X",DriveButton("B",false)+"  ·  "+DriveButton("X",false),caps.DriveCap("B")+" · "+caps.DriveCap("X")),
            new("车内 RB",DriveButton("RB",false),caps.DriveCap("RB")))
            : new Section("已关闭键盘驾驶",ButtonsRow("左杆上下","MoveUp","MoveDown"),ButtonsRow("左杆左右","MoveLeft","MoveRight"),
                ButtonsRow("LT  /  RT","LT","RT"),Button("上下车 Y","Y"),new("车灯",lights));
        Sections=[drive,control,driving ? Flight(caps) : new Section("手柄直映",ButtonsRow("按下左杆 / 右杆","LS","RS"),
            new("驾驶、船只和飞机","按手柄原布局操作"),new("启用键盘驾驶","F10 → Controls")),menu];
        Note = changed ? "本局改过键，游戏可能仍显示启动时的图标。请按右栏的当前按键操作，下次启动会刷新图标。"
            : automatic ? "自动布局可能调整动作。F10 改键后重新打开本页查看当前按键。"
            : "M← 表示鼠标向左。用键盘点火时保持鼠标静止。"+(driving ? "F5 切换步行和驾驶键位。使用小键盘请开启 Num Lock。" : "");
    }

    string Pedal(string move, string trigger, bool native)
    {
        // In ordinary driving only non-mouse trigger keys also act as pedals.
        var other = Get(trigger).Where(k => !IsMouse(k) && !Get("Horn").Contains(k) &&
            !Get("Handbrake").Contains(k) && !(native && trigger=="LT" && Get("VehicleAim").Contains(k)));
        return Show(Get(move).Concat(other).Distinct());
    }

    string Lean()
    {
        var used = Get("Horn").Concat(Get("Handbrake")).SelectMany(Physical).ToHashSet();
        string Available(string key) => Physical(key).Any(used.Contains) ? Show(Physical(key).Where(v=>!used.Contains(v))) : key;
        return Available("SHIFT")+"  ·  "+Available("CTRL");
    }
    string ManualStick()
    {
        // VODKA exempts Enter and Tab from manual stick control (Alt+Enter/Tab).
        if (Get("RightStickMouse").Length == 0) return "未绑定";
        string Direction(string id) => Chord("RightStickMouse", id, "ENTER", "TAB");
        return Direction("MoveUp")+"  ·  "+Direction("MoveDown");
    }
    IEnumerable<string> DriveKeys(string id,bool boat)
    {
        // Mouse RT is routed to RB in a vehicle. Other RT keys accelerate.
        IEnumerable<string> values=Get(id);
        if (id=="RB") values=Get("RT").Where(IsMouse).Concat(values);
        return values.Distinct().Where(k =>
            !Physical(k).Any(p=>p is "LSHIFT" or "RSHIFT" or "LCTRL" or "RCTRL")
            && !Get("Horn").Contains(k) && (boat || !Get("Handbrake").Contains(k)));
    }
    string DriveButton(string id,bool boat) => Show(DriveKeys(id,boat));
    string DriveCap(string id)
    {
        string cap=Cap(DriveKeys(id,false));
        return cap=="—" ? Cap(id) : cap;
    }

    Section Flight(VodkaKeyGuide caps)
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
        // FlightControls consumes the throttle, pitch and gear keys first.
        // A direct LS key, if still available, also clicks the left stick.
        var taken = gear.SelectMany(Physical).ToHashSet();
        if (split)
            taken.UnionWith(Get("MoveUp").Concat(Get("MoveDown")).Concat(forward).Concat(back).SelectMany(Physical));
        IEnumerable<string> Remaining(string id)
        {
            foreach (string key in Get(id))
            {
                if (yaw.Contains(key)) continue;
                var sides = Physical(key);
                if (!sides.Any(taken.Contains)) yield return key;
                else foreach (var side in sides.Where(k=>!taken.Contains(k))) yield return side;
            }
        }
        var rb=Remaining("RB").ToList();
        bool fallback=Get("RB").Any(yaw.Contains) && PilotSpaceAvailable(Get);
        if (fallback) rb.Add("SPACE");
        // The pilot's X and RB caps trade places only for the original
        // Space-on-X layout and a primary RB key consumed by left yaw.
        bool swap=fallback && Get("X").FirstOrDefault()=="SPACE" &&
            Get("RB").FirstOrDefault()==Get("AircraftYawLeft").FirstOrDefault();
        string yawLeft=caps.Cap(swap ? "RB" : "X");
        string airRb=caps.Cap(swap ? "X" : "RB");
        string triggers=Show(Remaining("RT"))+"  ·  "+Show(Remaining("LT"));
        return new Section("船只与飞行驾驶席",
            new("船只跳跃 X",DriveButton("X",true),caps.DriveCap("X")),
            new("推力增加 / 减少",split ? Pair("MoveUp","MoveDown") : triggers,caps.Caps("RT","LT")),
            split ? new Row("推力备选 RT / LT",triggers,caps.Caps("RT","LT")) : new Row("俯仰独立键","未成对，使用前后键"),
            new("压低 / 抬高机头",split ? Show(forward)+"  ·  "+Show(back) : Pair("MoveUp","MoveDown"),caps.StickCap("MoveUp","MoveDown")),
            new("左右横滚",Pair("MoveLeft","MoveRight"),caps.StickCap("MoveLeft","MoveRight")),
            new("左右偏航",Pair("AircraftYawLeft","AircraftYawRight"),yawLeft+" · "+caps.Cap("B")),
            new("起落架 · 按下左杆",Show(gear.Concat(Remaining("LS")).Distinct()),caps.Cap("LS")),
            new("飞行时 Y",Show(Remaining("Y")),caps.Cap("Y")),
            new("飞行时 RB",Show(rb.Distinct()),airRb));
    }

    internal const string Legend = "常见键鼠提示 → 当前按键　　/ 表示任选其一，+ 表示同时按，· 分隔不同动作";
    internal string Summary() => Legend+"\n\n"+string.Join("\n\n",Sections.Select(s =>
        s.Title+"\n"+string.Join("\n",s.Rows.Select(r=>r.Name+"　"+(r.Prompt=="—" ? "" : "〔"+r.Prompt+"〕 → ")+r.Keys)))) + "\n" +
        (F2Bound ? "F2 已绑定给游戏，键位对照快捷键暂停使用。" : Note);
}
