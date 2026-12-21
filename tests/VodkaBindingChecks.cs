using LarpManager;

internal static partial class VodkaChecks
{
    static void KeyboardParity(Preferences sync, VodkaRuntime runtime)
    {
        string source = Path.Combine(sync.InstallRoot,"controls.ini");
        string profile = VodkaBindings.PathFor(runtime,true), native = VodkaBindings.PathFor(runtime,false);
        byte[] independent = File.ReadAllBytes(native);
        static Dictionary<string,string> Read(string text) => text.Split('\n')
            .Where(s => !s.StartsWith('#') && s.Contains('=')).Select(s => s.Split('=',2))
            .ToDictionary(pair=>pair[0].Trim(),pair=>pair[1].Trim(),StringComparer.OrdinalIgnoreCase);
        var stock = Read(VodkaBindings.Convert(null,null,"auto"));
        Check(stock["AutoPadLayout"]=="0" && stock["A"]=="SPACE, ENTER" && stock["B"]=="CTRL, BACKSPACE" &&
            stock["LS"]=="SHIFT" && stock["X"]=="B, MOUSE3" && stock["Sprint"]=="none", "literal LARP buttons with a menu-usable X cap and no double translation");
        Check(stock["Y"]=="F, E" && stock["DpadRight"]=="RIGHT, 4" && stock["View"]=="M, V" &&
            stock["DpadUp"]=="UP, T, 1" && stock["Menu"]=="ESC, P", "E maps only to Y and phone, menu and view shortcuts follow the default layout");
        Check(stock["MoveRight"]=="D" && stock["LookLeft"]=="J" && stock["LookUp"]=="I" && stock["LookDown"]=="K" &&
            stock["LookRight"]=="L" && stock["Handbrake"]=="SPACE" && stock["Horn"]=="G" && stock["Headlights"]=="H",
            "vehicle ignition and four right-stick keys, horn, lights and handbrake");
        Check(stock["LT"]=="MOUSE2, Z" && stock["RT"]=="MOUSE1, X" && stock["QuickThrow"]=="none" &&
            stock["SwitchShoulder"]=="none" && stock["Dive"]=="none", "stock VODKA shortcuts cannot consume shared keyboard actions");
        var side = Read(VodkaBindings.Convert("lt=XBUTTON1, Z\nshoot_key=0x06\n",null,"mnk"));
        Check(side["LT"]=="MOUSE4" && side["RT"]=="0x06" && !side["LB"].Contains("MOUSE4") && !side["RB"].Contains("MOUSE5"),
            "side-button triggers replace the standard mouse buttons without double-mapping the bumpers");
        var hard = Read(VodkaBindings.Convert("lt=none\nrt=RMB\n",null,"mnk"));
        Check(hard["LT"]=="MOUSE2" && hard["RT"]=="MOUSE2",
            "an unbound keyboard trigger retains the hard mouse fallback while a remapped one does not");
        Check(stock["AircraftPitchForward"]=="NUM8" && stock["AircraftPitchBack"]=="NUM5" &&
            stock["AircraftYawLeft"]=="Q" && stock["AircraftGear"]=="G", "aircraft pitch alternatives avoid keys taken by throttle");
        Check(stock["RS"]=="C" && stock["LB"]=="TAB" && stock["RB"]=="Q, NUM0" && stock["DpadLeft"]=="LEFT, 3",
            "launcher drag and melee stay exclusive, Num0 remains available when Q is taken by pilot yaw");
        var spare = Read(VodkaBindings.Convert("profile=modern\ninteract=U\nradio_wheel=Q, N\n", null, "auto"));
        Check(spare["RS"]=="C, MOUSE3" && spare["LB"]=="TAB, MOUSE4" && spare["RB"]=="Q, MOUSE5" &&
            spare["DpadLeft"]=="LEFT, 3, N" && spare["DpadRight"]=="U, RIGHT, 4",
            "LARP implicit mouse buttons, free radio alternate and first interaction cap");
        var occupied = Read(VodkaBindings.Convert("jump=0x04\nwalk=XBUTTON1\nright_stick_left=Mouse5\n", null, "auto"));
        Check(occupied["RS"]=="C" && occupied["LB"]=="TAB" && occupied["RB"]=="Q",
            "mouse aliases, walking and custom stick bindings suppress fallback clicks");
        var classic = Read(VodkaBindings.Convert("profile=classic\nsensitivity=1.3\n",null,"auto"));
        Check(classic["X"]=="B" && classic["RB"]=="Q, MOUSE3" && classic["View"]=="V, M" &&
            classic["AircraftYawLeft"]=="NUM7" && classic["AircraftYawRight"]=="NUM9", "classic preset avoids yaw and roll on A/D");
        var collision = Read(VodkaBindings.Convert("a=invalid\nsprint=F3\nflight_pitch_down=N\nwalk=G\n", "QuickThrow=N\n","auto"));
        Check(collision["A"]=="F3, ENTER" && collision["AircraftPitchForward"]=="N" && collision["QuickThrow"]=="none",
            "invalid alias falls through to LARP key and flight keys suppress conflicting native actions");
        var physical = Read(VodkaBindings.Convert("profile=custom\ncrouch=LSHIFT\nreload=LCTRL\nhorn=0x47\nflight_gear=none\nenter_vehicle=F, E\n",
            "VehicleAim=E\nQuickThrow=G\nDive=Ctrl\n","auto"));
        Check(physical["Dive"]=="none" && physical["QuickThrow"]=="none" && physical["VehicleAim"]=="MOUSE2" &&
            physical["Horn"]=="0x47" && physical["B"]=="LCTRL, BACKSPACE", "physical-key conflicts include side-specific modifiers, vehicle aim and hexadecimal aliases");
        var distinct = Read(VodkaBindings.Convert("crouch=LSHIFT\nreload=RCTRL\nkeyboard_driving=true\n","Dive=LCTRL\nVehicleAim=none\n","auto"));
        Check(distinct["Dive"]=="LCTRL" && distinct["VehicleAim"]=="none", "opposite modifier sides remain independent and an explicit opt-out is preserved");
        Check(stock["KeyboardDriving"]=="1" && classic["KeyboardDriving"]=="1" && distinct["KeyboardDriving"]=="1" &&
            physical["KeyboardDriving"]=="0" && Read(VodkaBindings.Convert("profile=modern\n", null,"auto"))["KeyboardDriving"]=="0",
            "classic and launcher defaults enable driving but custom and modern profiles respect LARP opt-in");
        var custom = Read(VodkaBindings.Convert(
            "PrOFiLe = custom\nUp = B\nMove_Up=Q\nMOVE_UP=R, q, R # duplicate\nsprint=V\na=U\nconfirm=unbound\n" +
            "jump=none\nmelee=Mmb, 0x41\nrightStickLeft=NumAdd\nhorn=Mouse4, N\nview=invalid, PgUp\nDpad_Up=none\n" +
            "interact=E\nenter_vehicle=F\nmenu=ESC\nmap=none\npause=none\nkeyboard_driving=off\n",
            "NativeAim = 0\nMenuMouse=0\nSensitivity=0.121\nAimSensitivity=0.002\nQuickThrow=F2\n","mnk"));
        Check(custom["MoveUp"]=="R, Q" && custom["A"]=="U" && custom["X"]=="MOUSE3, 0x41" &&
            custom["Horn"]=="MOUSE4" && custom["LookLeft"]=="0x6B" && custom["View"]=="PAGEUP",
            "source aliases, multiple keys, unbound, hex, comments and single-key actions");
        Check(custom["Menu"]=="ESC" && custom["DpadUp"]=="1" && custom["DpadRight"]=="E, RIGHT, 4" &&
            custom["KeyboardDriving"]=="0", "optional and hardcoded LARP inputs are translated independently");
        Check(custom["Sensitivity"]=="0.121" && custom["NativeAim"]=="1" && custom["MenuMouse"]=="0" &&
            custom["AimSensitivity"]=="0.002" && custom["QuickThrow"]=="F2", "independent camera units and conflict-free VODKA controls retained");

        string dataKeys = Path.Combine(sync.InstallRoot,"data","7952987A","controls.ini");
        string binKeys = Path.Combine(sync.InstallRoot,"bin","controls.ini");
        LocalFiles.Text(binKeys, "move_up=O\n");
        LocalFiles.Text(dataKeys, "move_up=U\n");
        LocalFiles.Text(source,"move_up=Y\n");
        string MappedUp() => Read(VodkaBindings.Plan(sync.InstallRoot,runtime,"auto",true).Text ?? File.ReadAllText(profile))["MoveUp"];
        Check(MappedUp()=="Y", "root controls take precedence over data and binary directories");
        LocalFiles.Text(source,"");
        Check(MappedUp()=="W", "empty root file is an intentional Classic layout, not a missing profile");
        File.Delete(source);
        Check(MappedUp()=="U" && File.ReadAllText(dataKeys)=="move_up=U\n", "read the title data folder before bin without changing it");
        File.Delete(dataKeys);
        Check(MappedUp()=="O" && File.ReadAllText(binKeys)=="move_up=O\n", "last fallback is the engine directory");
        File.Delete(binKeys);
        Check(MappedUp()=="W" && !File.Exists(source), "when all controls files are absent, use the launcher profile without creating an installation");

        File.Delete(profile);
        LocalFiles.Text(source, "move_left = J\nmove_right = K\nright_stick_left = O\n");
        string hash=LocalFiles.Hash(source);
        var preview = VodkaBindings.Preview(sync.InstallRoot, runtime, "mnk", true);
        var originalPreview = VodkaBindings.Preview(sync.InstallRoot, null, "auto", true);
        Check(preview.Contains("K + O") && originalPreview.Contains("K + O") && !preview.Contains("D + J") &&
              !File.Exists(profile) && LocalFiles.Hash(source)==hash, "preview follows both engines without writing either file");
        Check(VodkaBindings.Preview(sync.InstallRoot, runtime, "pad", true).Contains("仅手柄"),
            "controller-only mode does not present inactive keys");
        Check(VodkaBindings.ApplyLocked(sync.InstallRoot,runtime,"auto",true)==profile && Read(File.ReadAllText(profile))["MoveRight"]=="K" &&
            LocalFiles.Hash(source)==hash, "missing generated file rebuilt before launch without writing to LARP");
        string old = File.ReadAllText(profile);
        Check(VodkaBindings.Plan(sync.InstallRoot,runtime,"auto",true).Text==null, "no write for an unchanged map");
        LocalFiles.Text(source, "move_right=R\n");
        sync.VodkaInput="pad";
        VodkaBindings.Refresh(sync,runtime);
        Check(VodkaBindings.Plan(sync.InstallRoot,runtime,"pad",true).Text==null && File.ReadAllText(profile)==old,
            "pad-only mode does not rewrite a generated profile");
        sync.VodkaInput="auto";
        sync.VodkaFollowLarpKeys=false;
        VodkaBindings.Refresh(sync,runtime);
        Check(File.ReadAllText(profile)==old && VodkaBindings.Plan(sync.InstallRoot,runtime,"auto",false).Path==native,
            "opt-out selects the original VODKA file");
        sync.VodkaFollowLarpKeys=true;
        VodkaBindings.Refresh(sync,runtime);
        Check(Read(File.ReadAllText(profile))["MoveRight"]=="R" && File.ReadAllBytes(native).SequenceEqual(independent),
            "re-enabling sync picks up edits even when the engine version is unchanged");
        LocalFiles.Text(profile,File.ReadAllText(profile).Replace("MoveRight = R", "MoveRight = J").Replace("Sensitivity = 0.135", "Sensitivity = 0.214"));
        VodkaBindings.Refresh(sync,runtime);
        var afterEdit=Read(File.ReadAllText(profile));
        Check(afterEdit["MoveRight"]=="R" && afterEdit["Sensitivity"]=="0.214", "F10 edits keep VODKA sensitivity but the source still owns movement");
        // Use edited values to check ownership by layout, not by defaults.
        string resetLayout = "# Save to reload bindings while playing, or use F10 -> Key bindings.\n" +
            "# Restart to change Enabled, NativeAim, MenuMouse or prompt icons.\n" +
            "# Live hotkeys: F5 = on-foot mode, F6 = cursor lock, F8 = auto-center, [/] = AimSensitivity\n" +
            "Sensitivity = 0.235\nNativeAim = 1\nAimSensitivity = 0.0015\nInvertY = 0\nMenuMouse = 1\nPrompts = xbox\n" +
            "# Set to 0 when your on-foot bindings already match the game controller layout.\n" +
            "AutoPadLayout = 1\nKeyboardDriving = 1\nVehicleAutoCenter = auto\nNativeActions = 1\nWheelWeaponSwitch = 1\n" +
            string.Concat(("Headlights QuickThrow SwitchShoulder Dive VehicleAim Horn Handbrake AircraftYawLeft AircraftYawRight " +
                "AircraftPitchForward AircraftPitchBack AircraftGear Focus RightStickMouse MoveUp MoveDown MoveLeft MoveRight Sprint SprintMode " +
                "RT LT A B X Y LB RB LS RS Menu View DpadUp DpadDown DpadLeft DpadRight LookUp LookDown LookLeft LookRight")
                .Split(' ').Select(k=>k+" = "+(k=="SprintMode"?"tap":"none")+"\n"));
        foreach(var tab in new[]{"Controls","Key bindings"})
        {
            string reset=resetLayout.Replace("Key bindings.",tab+".").ReplaceLineEndings(tab=="Controls"?"\n":"\r\n");
            LocalFiles.Text(profile,reset);
            var planned=VodkaBindings.Plan(sync.InstallRoot,runtime,"auto",true);
            Check(planned.Text!=null && Read(planned.Text)["MoveRight"]=="R" && Read(planned.Text)["Sensitivity"]=="0.235" &&
                File.ReadAllText(profile)==reset,"F10 reset via "+tab+" keeps sensitivity and previews synced keys without writing");
            VodkaBindings.Refresh(sync,runtime);
            Check(File.ReadAllText(profile)==planned.Text && File.ReadAllBytes(native).SequenceEqual(independent),
                "sync after "+tab+" reset leaves independent bindings intact");
        }
        LocalFiles.Text(profile,resetLayout+"PersonalBinding = R\n");
        Reject(()=>VodkaBindings.Refresh(sync,runtime),"a similar template with an additional user field is never taken over");
        LocalFiles.Text(profile,"# user file\nMoveRight=X\n");
        Reject(()=>VodkaBindings.Refresh(sync,runtime), "an unrelated file at the generated path is not taken over");
        Check(File.ReadAllText(profile)=="# user file\nMoveRight=X\n", "foreign map remains intact");
    }
}
