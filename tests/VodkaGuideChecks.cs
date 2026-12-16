using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LarpManager;

internal static partial class VodkaChecks
{
    static void GuideChecks(string home)
    {
        static string Value(VodkaKeyGuide g, string label) =>
            g.Sections.SelectMany(section=>section.Rows).Single(row=>row.Name==label).Keys;
        static string Prompt(VodkaKeyGuide g, string label) =>
            g.Sections.SelectMany(section=>section.Rows).Single(row=>row.Name==label).Prompt;
        static IEnumerable<string> VisibleText(DependencyObject node)
        {
            if (node is TextBlock text) yield return text.Text;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                foreach (var line in VisibleText(VisualTreeHelper.GetChild(node,i))) yield return line;
        }
        var profile=VodkaBindings.Convert(null,null,"mnk");
        var guide=new VodkaKeyGuide(profile);
        Check(guide.Sections.Length==4 && guide.Sections.All(s=>s.Rows.Length==9) && !guide.F2Bound,
            "all four sections are available without taking a bound key");
        Check(Value(guide,"吊臂 · 左杆上下")=="SHIFT  ·  CTRL" && Value(guide,"油门 / 刹车")=="W/X  ·  S/Z" &&
            Value(guide,"剧情接管 · 左杆上下")=="W  ·  S" &&
            Value(guide,"临时恢复左杆")=="ALT + W  ·  ALT + S", "driving does not advertise W/S as left stick without the modifier");
        Check(Value(guide,"菜单确认 A / 返回 B")=="空格/Enter  ·  CTRL/退格" &&
            Value(guide,"奔跑 LS / 回看 RS")=="SHIFT  ·  C" && Value(guide,"跳跃 A / 蹲下 B")=="空格/Enter  ·  CTRL/退格",
            "menu and default on-foot actions show their respective preferred keys");
        Check(Value(guide,"手刹 / 喇叭")=="空格  ·  G" && Value(guide,"车内低头 B / 动作 X")=="退格  ·  B/鼠标中键" &&
            Value(guide,"船只跳跃 X")=="B/鼠标中键", "land and boat literal buttons exclude consumed modifiers");
        Check(Value(guide,"点火 · 双杆向内")=="D + J" && Value(guide,"右杆  ↑ ← ↓ →")=="I  J  K  L" &&
            Value(guide,"车载菜单 · 长按")=="←/3" && Value(guide,"十字键 ← / → 同伴")=="←/3  ·  →/4" && Value(guide,"快速导航切镜头")=="↓ + B",
            "ignition, stick directions and quick navigation reflect this profile");
        Check(Value(guide,"手机或车内互动 ↑")=="↑/T/1" && Value(guide,"按住 ↓ 快速导航")=="↓/2",
            "vehicle interaction is up, quick navigation down and partner menu right");
        Check(Value(guide,"飞行时 RB")=="NUM0" && Value(guide,"左右偏航")=="Q  ·  E" &&
            Value(guide,"压低 / 抬高机头")=="NUM8  ·  NUM5", "pilot keys take account of Q/E being consumed");
        Check(Value(guide,"推力增加 / 减少")=="W  ·  S" && Value(guide,"推力备选 RT / LT")=="鼠标左键/X  ·  鼠标右键/Z" &&
            Value(guide,"起落架 · 按下左杆")=="G/SHIFT", "pilot has both trigger and movement throttle plus literal LS gear");
        Check(Value(guide,"车内 RB")=="鼠标左键/Q/NUM0" && Value(guide,"飞行时 Y")=="F" &&
            Value(guide,"Y 互动")=="F/E", "land RB includes mouse RT, only F is available for Y when E yaws");
        Check(Prompt(guide,"点火 · 双杆向内")=="D + M←" && Prompt(guide,"右杆  ↑ ← ↓ →")=="M↑ M← M↓ M→" &&
            guide.Summary().Contains("〔D + M←〕 → D + J"), "right stick keeps mouse artwork despite keyboard axes");
        Check(Prompt(guide,"吊臂 · 左杆上下")=="WS" && Prompt(guide,"压低 / 抬高机头")=="WS" &&
            Prompt(guide,"剧情接管 · 左杆上下")=="WS", "one vertical stick icon has three different uses");
        Check(Prompt(guide,"菜单确认 A / 返回 B")=="Space · Ctrl" && Prompt(guide,"车内低头 B / 动作 X")=="⌫ · B" &&
            Prompt(guide,"手刹 / 喇叭")=="Space · G", "menu and driving icons use different button labels");
        Check(Prompt(guide,"车内 RB")=="LMB" && Prompt(guide,"飞行时 RB")=="Q" &&
            Prompt(guide,"左右偏航")=="B · Ctrl" && Prompt(guide,"起落架 · 按下左杆")=="Shift",
            "land and aircraft use different prompt sources with the same profile");
        var edited=new VodkaKeyGuide(profile.Replace("MoveRight = D","MoveRight = K").Replace("LookLeft = J","LookLeft = O"),guide);
        Check(edited.Summary().Contains("〔D + M←〕 → K + O") && edited.Note.Contains("本局改过键") &&
            !new VodkaKeyGuide(profile+"\n# idle\nSensitivity=0.02",guide).Note.Contains("本局改过键"),
            "startup icon and current binding are kept separately, ignoring non-key edits");
        var labelFallback=new VodkaKeyGuide("A=WheelUp,Semicolon,Enter\nB=0xA3\nLT=0x05\nRT=0x06\nMoveUp=I\nMoveDown=K\n");
        Check(Prompt(labelFallback,"菜单确认 A / 返回 B")=="↵ · Ctrl" &&
            Prompt(labelFallback,"LT  /  RT")=="M4 · M5" && Prompt(labelFallback,"吊臂 · 左杆上下")=="IK",
            "draw only the first supported label, respecting hex keys, modifiers and custom movement");
        var sprintOnly=new VodkaKeyGuide("A=none\nSprint=LShift\nSprintMode=tap\nB=R\n");
        Check(Prompt(sprintOnly,"菜单确认 A / 返回 B")=="Shift · R" &&
            Value(sprintOnly,"菜单确认 A / 返回 B")=="未绑定  ·  R", "sprint label is not a usable menu action");
        var aliases=new VodkaKeyGuide("A=WheelUp,0x0E\nY=Apostrophe\nLS=V\nHorn=none\n");
        Check(Value(aliases,"手柄 A / B")=="滚轮上  ·  未绑定" && Value(aliases,"菜单确认 A / 返回 B")=="未绑定  ·  未绑定" && Value(aliases,"Y 互动")=="'" &&
            Value(aliases,"手刹 / 喇叭")=="空格  ·  V", "wheel aliases and remaining stick click when no horn is bound");
        var occupiedDrive=new VodkaKeyGuide("MoveUp=U\nMoveDown=D\nLT=Mouse2, Z, V\nRT=Mouse1, N, P\nHorn=N\nHandbrake=Z\nVehicleAim=V\nDpadLeft=Shift,Z,N,Left\nA=Mouse3,Enter\n");
        Check(Value(occupiedDrive,"油门 / 刹车")=="U/P  ·  D" && Value(occupiedDrive,"车载菜单 · 长按")=="←" &&
            Value(occupiedDrive,"菜单确认 A / 返回 B")=="Enter  ·  未绑定", "pedals, menu and D-pad exclude keys routed to other vehicle actions");
        Check(Value(new VodkaKeyGuide("MoveUp=Tab,W\nMoveDown=Enter\n"),"临时恢复左杆")=="ALT + W  ·  键位冲突",
            "manual stick guide avoids Alt+Tab and Alt+Enter, just like the input handler");
        var pilot=new VodkaKeyGuide("MoveUp=W\nMoveDown=S\nY=W,F,E\nLS=Ctrl\nAircraftGear=G\nAircraftPitchForward=Shift\nAircraftPitchBack=LCtrl\n");
        Check(Value(pilot,"飞行时 Y")=="F" && Value(pilot,"起落架 · 按下左杆")=="G/RCTRL",
            "throttle and yaw consume Y aliases and pitch consumes only one modifier side");
        var custom=VodkaBindings.Convert("profile=custom\nkeyboard_driving=1\nrb=Q\na=SPACE\nx=B\nflight_fire=Space, Num0\nview=0x60\nright_stick_drag=MOUSE5\n",null,"mnk");
        Check(custom.Contains("\nRB = Q\n") && !custom.Contains("RB = Q, NUM0"), "flight alternate respects hex-bound Num0");
        var absent=VodkaBindings.Convert("keyboard_driving=1\nrb=none\nx=B\nflight_fire=Num0\nright_stick_drag=MOUSE5\n",null,"mnk");
        Check(absent.Contains("\nRB = none\n"), "explicit unbound RB receives no aircraft alternate");
        var hexYaw="keyboard_driving=1\nrb=0x51\nx=0x20\nflight_fire=Num0\nright_stick_drag=MOUSE5\n";
        Check(Value(new VodkaKeyGuide(VodkaBindings.Convert(hexYaw+"a=Space",null,"mnk")),"飞行时 RB")=="NUM0" &&
            Value(new VodkaKeyGuide(VodkaBindings.Convert(hexYaw+"a=Shift",null,"mnk")),"飞行时 RB")=="空格",
            "pilot alternate checks exclusive Space on X and normalizes hex yaw before reserving a key");
        var independent=new VodkaKeyGuide("A=Shift,Enter\nX=Space,X\nB=R,Backspace\nLS=Ctrl\nY=F\nRB=Q,Mouse5\n" +
            "MoveUp=W\nMoveDown=S\nMoveRight=0x44\nLookLeft=0x4A\nHorn=N\nDpadDown=Down\nNativeActions=off\n");
        Check(Value(independent,"飞行时 RB")=="侧键 2/空格" && Value(independent,"车内低头 B / 动作 X")=="R/退格  ·  X" &&
            Value(independent,"船只跳跃 X")=="空格/X" && Value(independent,"上下车 Y / 车灯").Contains("原生操作已关"),
            "independent default X, handbrake and flight fallback stay distinct");
        Check(Prompt(independent,"飞行时 RB")=="Space" && Prompt(independent,"左右偏航")=="Q · R",
            "the stock Space and Q pilot icons swap only when the input path swaps them");
        Check(Value(independent,"点火 · 双杆向内")=="D + J" && Value(independent,"压低 / 抬高机头")=="SHIFT  ·  CTRL",
            "legacy pitch handling and virtual keys");
        var partial=new VodkaKeyGuide("MoveUp=I\nMoveDown=K\nAircraftPitchForward=Num8\nLT=Z\nRT=X\nRightStickMouse=none");
        Check(Value(partial,"推力增加 / 减少")=="X  ·  Z" && Value(partial,"压低 / 抬高机头")=="I  ·  K" &&
            Value(partial,"临时恢复左杆")=="未绑定", "unreachable pitch pair uses trigger throttle and stick pitch");
        var off=new VodkaKeyGuide("keyboard_driving = off\nLookLeft=J\nMoveRight=J\nMenu=0x71\n");
        Check(off.F2Bound && !off.Summary().Contains("SHIFT") && !off.Summary().Contains("D + J") &&
            off.Summary().Contains("键位冲突"), "disabled driving, duplicate stick key and occupied F2 are explicit");
        var rebind=new VodkaKeyGuide("MoveRight=K\nLookLeft=none\nMoveRight=L\nLookLeft=O\nDpadRight=Right\nY=E\n");
        Check(Value(rebind,"点火 · 双杆向内")=="K + O", "repeated actions append instead of overwriting earlier keys");

        var view=VodkaGuidePanel.Create(guide,"跟随 LARP");
        foreach(var (w,h,dpi) in new[]{(640,360,144u),(1280,720,144u),(1920,1080,120u),(3440,1440,144u),(3840,2160,192u)})
        {
            VodkaGuidePanel.Fit(view,w,h,dpi);
            view.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            var size=view.DesiredSize;
            Check(size.Width>0 && size.Width*dpi/96<=w && size.Height*dpi/96<=h && size.Width/size.Height is >1.4 and <1.7,
                $"guide fits {w}x{h} at {dpi} DPI");
        }
        string file=Path.Combine(home,"test-keys.ini");
        File.WriteAllText(file,profile);
        var log=new List<string>();
        var game=new Window { Width=900,Height=620,ShowInTaskbar=false,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual };
        var hud=new HardwareHud(file);
        try
        {
            game.Show();
            var hwnd=new WindowInteropHelper(game).Handle;
            var hardwareView=hud.Content;
            HardwareSensors? monitor=null;
            int reads=0;
            void Poll(bool down, bool active=true)
            {
                hud.Update(hwnd, active ? Environment.ProcessId : int.MaxValue, monitor, false, file, log.Add, ()=>{reads++;return down;});
                game.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            }
            Poll(true,false);
            Check(reads==0 && !hud.IsVisible,"background apps are ignored before polling the shortcut");
            Poll(true);
            Check(!hud.IsVisible,"held F2 does not open on focus transfer");
            Poll(false); Poll(true); Poll(true);
            Check(hud.IsVisible && hud.Opacity==1 && !hud.ShowActivated && !hud.IsHitTestVisible && !hud.Focusable,
                "F2 opens non-activating click-through guide with hardware monitoring off");
            var old=hud.Content;
            Poll(false); Poll(true);
            Check(!hud.IsVisible,"F2 closes the guide");
            File.WriteAllText(file,"MoveRight=K\nLookLeft=O\n");
            Poll(false); Poll(true);
            Check(hud.IsVisible && hud.Content!=old && File.ReadAllText(file).Contains("LookLeft=O"),
                "opening again reads current bindings without rewriting");
            var shown=VisibleText((DependencyObject)hud.Content).ToArray();
            Check(shown.Contains("D + M←") && shown.Contains("K + O") && !shown.Contains("D + J") &&
                shown.Any(s=>s.Contains("本局改过键")), "the reopened F2 panel pairs old artwork with the newly bound keys");
            Poll(false,false); Poll(true);
            Check(!hud.IsVisible,"losing focus hides the guide and requires a fresh press");
            File.WriteAllText(file,"X=0x71\n");
            Poll(false); Poll(true);
            Check(!hud.IsVisible && log.Any(s=>s.Contains("F2")),"F2 assigned to a game action never opens guide");
            File.WriteAllText(file,"X=NonsenseKey\n");
            Poll(false); Poll(true);
            Check(hud.IsVisible && log.Any(s=>s.Contains("无法识别的键名")),"invalid key names are not advertised as usable");
            Poll(false); Poll(true);
            File.Delete(file);
            Poll(false); Poll(true);
            Check(hud.IsVisible && log.Any(s=>s.Contains("无法读取")) && !File.Exists(file),
                "missing bindings give a read-only explanation without obsolete mappings");
            Poll(false,false);
            File.WriteAllText(file,profile);
            using var sensors=new HardwareSensors();
            monitor=sensors;
            Poll(false);
            Check(hud.IsVisible && hud.Content==hardwareView,"the hardware view returns when focus is restored");
            Poll(true); Poll(true);
            Check(hud.IsVisible && hud.Opacity==1 && hud.Content!=hardwareView,"guide temporarily replaces the hardware view");
            Poll(false); Poll(true);
            Check(hud.IsVisible && hud.Opacity==1 && hud.Content==hardwareView,"F2 restores the hardware view immediately");
            Poll(false,false);
            Check(!hud.IsVisible,"switching out also hides the restored hardware view");
        }
        finally { hud.Close(); game.Close(); }
    }
}
