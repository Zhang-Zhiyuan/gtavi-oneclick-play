using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using LarpManager;

internal static partial class VodkaChecks
{
    static void GuideChecks(string home)
    {
        static string Value(VodkaKeyGuide g, string label) =>
            g.Sections.SelectMany(section=>section.Rows).Single(row=>row.Name==label).Keys;
        var profile=VodkaBindings.Convert(null,null,"mnk");
        var guide=new VodkaKeyGuide(profile);
        Check(guide.Sections.Length==4 && guide.Sections.All(s=>s.Rows.Length==8) && !guide.F2Bound,
            "all four sections are available without taking a bound key");
        Check(Value(guide,"吊臂 · 左杆上下")=="SHIFT  ·  CTRL" && Value(guide,"油门 / 刹车")=="W  ·  S" &&
            Value(guide,"临时恢复左杆")=="ALT + W  ·  ALT + S", "driving does not advertise W/S as left stick without the modifier");
        Check(Value(guide,"手刹 / 喇叭")=="空格  ·  G" && Value(guide,"车内低头 B / 动作 X")=="退格  ·  B/鼠标中键" &&
            Value(guide,"船只跳跃 X")=="B/鼠标中键", "land and boat literal buttons exclude consumed modifiers");
        Check(Value(guide,"点火 · 双杆向内")=="D + J" && Value(guide,"右杆  ↑ ← ↓ →")=="I  J  K  L" &&
            Value(guide,"长按 ← 车载菜单 / → 同伴")=="←/3  ·  →/4" && Value(guide,"快速导航切镜头")=="↓ + B",
            "ignition, stick directions and quick navigation reflect this profile");
        Check(Value(guide,"手机或车内互动 ↑")=="↑/T/1" && Value(guide,"按住 ↓ 快速导航")=="↓/2",
            "vehicle interaction is up, quick navigation down and partner menu right");
        Check(Value(guide,"飞行时 RB")=="NUM0" && Value(guide,"左右偏航")=="Q  ·  E" &&
            Value(guide,"压低 / 抬高机头")=="NUM8  ·  NUM5", "pilot keys take account of Q/E being consumed");
        Check(Value(guide,"车内 RB")=="鼠标左键/Q/NUM0" && Value(guide,"飞行时 Y")=="F" &&
            Value(guide,"Y 互动")=="F/E", "land RB includes mouse RT, only F is available for Y when E yaws");
        var aliases=new VodkaKeyGuide("A=WheelUp,0x0E\nY=Apostrophe\nLS=V\nHorn=none\n");
        Check(Value(aliases,"A 确认 / B 返回")=="滚轮上  ·  未绑定" && Value(aliases,"Y 互动")=="'" &&
            Value(aliases,"手刹 / 喇叭")=="空格  ·  V", "wheel aliases and remaining stick click when no horn is bound");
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
        var hud=new HardwareHud();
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
