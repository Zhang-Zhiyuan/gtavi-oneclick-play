using System.Windows;
using System.Windows.Controls;
using LarpManager;

internal static partial class VodkaChecks
{
    static void EngineChoices(string home, string game, Releases service)
    {
        var root = Path.Combine(home, "multi");
        Directory.CreateDirectory(root);
        var prefs = new Preferences
        {
            Engine = "vodka", InstallRoot = Path.Combine(root, "Larp"), GameDir = game,
            VodkaRoot = Path.Combine(root, "custom-vodka"), VodkaConsole = "series-x", VodkaResolution = "1920x1080",
            VodkaFrames = "community2", VodkaInput = "auto",
            Lmb = new() { VodkaResolution = "1280x720", VodkaFrames = "community3", VodkaInput = "pad" },
            Tequila = new() { VodkaResolution = "2560x1440", VodkaFrames = "fsr2", VodkaInput = "mnk" }
        };
        Directory.CreateDirectory(prefs.InstallRoot);
        prefs.Store(root);
        var win = new MainWindow(prefs, service, false, root, [Old]);
        T UI<T>(string name) where T:class => (T)win.FindName(name);
        var engines = UI<ComboBox>("EngineBox");
        Check(engines.Items.Count == 4 && engines.SelectedIndex == 1, "four choices retain the saved VODKA selection");
        var lazy = UI<CheckBox>("VodkaLazy");
        lazy.IsChecked = true;
        lazy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Preferences.Load(root).VodkaLazyPipelines && UI<StackPanel>("VodkaLazyPanel").Visibility==Visibility.Visible,
            "VODKA selective warmup is opt-in and persists");
        UI<CheckBox>("FollowLarpKeys").IsChecked = false;
        UI<CheckBox>("VodkaGuide").IsChecked = false;
        foreach (var (index,key,leaf) in new[]{(2,"lmb","LMB"), (3,"tequila","TEQUILA"), (2,"lmb","LMB")})
        {
            engines.SelectedIndex = index;
            var saved = Preferences.Load(root);
            var pin = VodkaRuntime.Baseline(key)!;
            Check(saved.Engine == key && saved.Profile(key).VodkaRoot == Path.Combine(root,leaf) &&
                saved.VodkaRoot == prefs.VodkaRoot && saved.VodkaFrames == "community2" &&
                saved.VodkaFollowLarpKeys && saved.Lmb.VodkaResolution != saved.Tequila.VodkaResolution,
                key + " switching keeps independent settings and roots");
            Check(UI<TextBlock>("OnlineVersion").Text == pin.Tag && UI<TextBlock>("EngineCaption").Text.EndsWith(leaf) &&
                UI<Button>("VodkaOfflineButton").Visibility == Visibility.Collapsed &&
                UI<Button>("VodkaZipButton").IsEnabled && UI<Button>("InstallButton").IsEnabled &&
                !UI<Button>("PlayButton").IsEnabled && UI<CheckBox>("VodkaGuide").Visibility == Visibility.Collapsed,
                key + " UI has the correct fallback, ZIP, deployment and launch state");
            Check(UI<ComboBox>("Resolution").Text.Contains(key == "lmb" ? "1280" : "2560"),
                key + " draft restores the correct resolution");
            var runtime = new VodkaRuntime(saved.Profile(key).VodkaRoot, service.Feed, key);
            var sample = new VodkaBuild(pin.Tag,Guid.NewGuid().ToString("N"),pin.Sha256,key=="lmb");
            string prefix = key=="lmb" ? "LARP_" : "TEQUILA_";
            var cmd = runtime.Command(sample,game,"series-x","1920x1080",key=="lmb"?"community2":"fsr2",Old,"mnk",lazyPipelines:true);
            Check(!cmd.Environment.ContainsKey(prefix+"LAZY_PIPELINES") &&
                !runtime.Command(sample,game,"series-s","auto","off",Old).Environment.ContainsKey(prefix+"PREWARM_TIER"),
                key+" keeps the engine default unless opted in");
            if (key=="lmb")
            {
                Check(UI<StackPanel>("VodkaLazyPanel").Visibility==Visibility.Visible &&
                    lazy.Content.ToString()!.StartsWith("LMB") && lazy.IsChecked == saved.Lmb.VodkaLazyPipelines &&
                    cmd.Environment["LARP_PREWARM_TIER"]=="off", "LMB uses its own native prewarm setting");
                lazy.IsChecked=true;
                lazy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var chosen=Preferences.Load(root);
                Check(chosen.Lmb.VodkaLazyPipelines && chosen.VodkaLazyPipelines && !chosen.Tequila.VodkaLazyPipelines,
                    "LMB opt-in persists separately from VODKA");
            }
            else Check(UI<StackPanel>("VodkaLazyPanel").Visibility==Visibility.Collapsed &&
                !cmd.Environment.ContainsKey("TEQUILA_PREWARM_TIER"),"TEQUILA hides unsupported prewarm overrides");
            Check(cmd.Environment[prefix+"GAME_DIR"]==game && cmd.Environment[prefix+"DATA_DIR"]==runtime.Data &&
                cmd.Environment[prefix+"CACHE_DIR"]==runtime.Cache && cmd.Environment[prefix+"RESOLUTION"]=="1920x1080" &&
                cmd.Environment[prefix+"FRAME_GENERATION"]=="2x" && cmd.Environment.ContainsKey(prefix+"MFG_UNLOCKER_DLL")== (key=="lmb") &&
                cmd.Environment[prefix+"MOUSE_CAMERA"]=="direct" && (key!="tequila" || cmd.Environment["TEQUILA_CAPTION_FPS"]=="1") &&
                cmd.ArgumentList.Contains("series-x"), key+" native launch environment");
            string wide=key=="lmb" ? "5120x2160" : "3840x1200";
            var sizes=UI<ComboBox>("Resolution").Items.Cast<object>().Select(i=>i.GetType().GetProperty("Value")?.GetValue(i) as string).ToArray();
            Check(sizes.Contains(wide) && sizes.Contains("5120x1440") && !sizes.Contains("3840x2400") &&
                !sizes.Contains("ultrawide"), key+" offers only supported native dimensions without LarpCity installed");
            var stale=VodkaProfile.Load(root,new EnginePreferences{VodkaResolution="3840x2400"},Old,key);
            Check(stale.Resolution=="auto" && !runtime.Command(sample,game,"series-s","ultrawide","off",Old)
                .Environment.ContainsKey(prefix+"ULTRAWIDE"),key+" ignores stale VODKA resolution overrides");
            var low=runtime.Command(sample,game,"series-s",wide,"off",Old,fps:"20").Environment;
            Check(VodkaProfile.LaunchRate(key,"20") && low[prefix+"FRAME_RATE"]=="20" &&
                low[prefix+"RESOLUTION"]==wide,key+" uses engine overrides for 20 FPS and wide resolution");
            Reject(()=>VodkaProfile.Validate(stale with {Resolution="3840x2400"}, key),key+" rejects unavailable output sizes on save");
            foreach (var card in new[] { Ada, Blackwell })
            {
                var env=runtime.Command(sample,game,"series-s","auto","community2",card,"pad").Environment;
                Check(!env.ContainsKey(prefix+"MFG_UNLOCKER_DLL") && env[prefix+"MFG_UNLOCKER"]=="0" &&
                    env[prefix+"FG_BACKEND"]=="ngx" && env[prefix+"CONTROLS"]=="pad", key+" official-only FG for "+card.Name);
            }
            Reject(()=>VodkaRuntime.Offer(key,pin with{Sha256=new string('a',64)}),key+" refuses substituted bytes");
            Reject(()=>VodkaRuntime.Offer(key,pin with{Name="patch.zip"}),key+" refuses patch installers");
            Reject(()=>VodkaRuntime.Offer(key,pin with{Preview=true}),key+" refuses prereleases");
        }
        lazy.IsChecked=false;
        lazy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        engines.SelectedIndex=0;
        engines.SelectedIndex=1;
        Check(lazy.IsChecked==true && !Preferences.Load(root).Lmb.VodkaLazyPipelines,"clearing LMB opt-in leaves VODKA enabled");
        string diskRoot=Path.Combine(home,"native-cap");
        LocalFiles.Text(Path.Combine(diskRoot,LocalFiles.Picture),"[picture]\nframe_rate = 120\n");
        Check(VodkaProfile.Load(diskRoot,new EnginePreferences(),Old).Fps=="120" &&
            VodkaProfile.Load(diskRoot,new EnginePreferences { VodkaFps="144" },Old).Fps=="144",
            "read the engine's native high cap without overriding a launcher preference");
        Check(UI<CheckBox>("FollowLarpKeys").IsChecked == false && UI<CheckBox>("VodkaGuide").IsChecked == false &&
            UI<Button>("VodkaOfflineButton").Visibility == Visibility.Visible &&
            UI<TextBlock>("OnlineVersion").Text == (Releases.BundledVodka?.Tag ?? "待检查"), "returning to VODKA restores both unsaved controls and source");
        win.Close();
    }

    // Optional release smoke test. Takes only the ZIP directory; all writes,
    // including the shared profile junctions, are confined to the test root.
    internal static void Packages(string home, string packages)
    {
        var service = new Releases(home);
        var quiet = new Quiet();
        string larp = Path.Combine(home,"Larp"), game = Path.Combine(home,"Game");
        Directory.CreateDirectory(larp);
        Directory.CreateDirectory(game);
        LocalFiles.Text(Path.Combine(larp, LocalFiles.PrivateFolder, "manager.json"), "{}");
        LocalFiles.Text(Path.Combine(larp,"controls.ini"), "profile = custom\nmove_up = Y\n");
        var linked = new List<string>();
        try
        {
            foreach (string key in new[] { "lmb","tequila" })
            {
                var runtime = new VodkaRuntime(Path.Combine(home,key),service.Feed,key);
                var pin = VodkaRuntime.Baseline(key)!;
                var archive = Path.Combine(packages,pin.Name);
                runtime.Install(pin,larp,game,Old,quiet,default,archive).GetAwaiter().GetResult();
                var active = runtime.Installed()!;
                Check(runtime.Ready(active) && LocalFiles.Hash(archive)==active.ArchiveHash, key+" deploys the real archive");
                Check(!new VodkaRuntime(runtime.Root,service.Feed).Managed, key+" refuses another engine's marker");
                SharedSaves.Connect(larp,runtime,game,default);
                string profile=NativeSaves.Profile(runtime.Root);
                linked.Add(profile);
                Check(new DirectoryInfo(profile).LinkTarget==NativeSaves.Profile(larp),key+" links the shared save only");
                var file = VodkaBindings.ApplyLocked(larp,runtime,"auto",true);
                Check(File.ReadAllText(file).Contains("move_up = Y") && Path.GetFileName(file)=="oneclick-larp-controls.ini",
                    key+" uses the existing LarpCity controls format");
                var before=VodkaProfile.Load(runtime.Root,new EnginePreferences(),Old,key);
                var settings=new Preferences{InstallRoot=larp,GameDir=game,Engine=key};
                VodkaProfile.Store(runtime,settings,home,before,before with {Blur="off"}, new Dictionary<string,string>(),null);
                Check(VodkaProfile.Values(runtime.Root).GetValueOrDefault("motion_blur")=="off",key+" writes independent picture settings");
                runtime.Install(pin,larp,game,Old,quiet,default,archive).GetAwaiter().GetResult();
                Check(runtime.Installed()!.Id==active.Id,key+" verifies without reinstalling");
                var cmd=runtime.Command(active,game,"series-s","1280x720",key=="lmb"?"community2":"fsr2",Old);
                using var mods = runtime.PreparePortable(larp,active,cmd);
                Check(File.Exists(cmd.FileName) && (key!="lmb"||File.Exists(cmd.Environment["LARP_MFG_UNLOCKER_DLL"])),
                    key+" prepares verified dependencies");
                File.WriteAllText(runtime.Executable(active),"integrity-test");
                runtime.Install(pin,larp,game,Old,quiet,default,archive).GetAwaiter().GetResult();
                Check(runtime.Installed()!.Id!=active.Id && runtime.Ready(runtime.Installed()),key+" repairs the damaged executable");
            }
        }
        finally
        {
            foreach(string path in linked)
                if(new DirectoryInfo(path).LinkTarget==NativeSaves.Profile(larp)) Directory.Delete(path,false);
        }
    }
}