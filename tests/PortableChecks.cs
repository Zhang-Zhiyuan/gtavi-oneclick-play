using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using LarpManager;

internal static partial class VodkaChecks
{
    // Keep exercising existing portable installs even after LMB switched to a setup wizard.
    static GitHubAsset PortableFixture(string key) => key == "lmb" ? VodkaRuntime.LmbPortable : VodkaRuntime.Baseline(key)!;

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
            Emu = new() { VodkaResolution = "2560x1440", VodkaFrames = "fsr2", VodkaInput = "auto" },
            Tequila = new() { VodkaResolution = "2560x1440", VodkaFrames = "fsr2", VodkaInput = "mnk" }
        };
        Directory.CreateDirectory(prefs.InstallRoot);
        prefs.Store(root);
        var win = new MainWindow(prefs, service, false, root, [Old]);
        T UI<T>(string name) where T:class => (T)win.FindName(name);
        var engines = UI<ComboBox>("EngineBox");
        Check(engines.Items.Count == 9 && engines.SelectedIndex == 1, "nine choices retain the saved VODKA selection");
        var lazy = UI<CheckBox>("VodkaLazy");
        lazy.IsChecked = true;
        lazy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Preferences.Load(root).VodkaLazyPipelines && UI<StackPanel>("VodkaLazyPanel").Visibility==Visibility.Visible,
            "VODKA selective warmup is opt-in and persists");
        UI<CheckBox>("FollowLarpKeys").IsChecked = false;
        UI<CheckBox>("VodkaGuide").IsChecked = false;
        foreach (var (index,key,leaf) in new[]{(6,"lmb","LMB"), (7,"tequila","TEQUILA"), (8,"emu","EMU-XBOX"), (6,"lmb","LMB")})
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
            var setup = UI<Button>("AnachronicSetupButton");
            Check((setup.Visibility==Visibility.Visible)==(key=="lmb") && !setup.IsEnabled &&
                (key!="lmb" || UI<TextBlock>("RuntimeSummary").Text.Contains("65 GB")),
                key + " preparation and disk requirement are only shown for the native setup");
            var runtime = new VodkaRuntime(saved.Profile(key).VodkaRoot, service.Feed, key);
            var fixture = PortableFixture(key);
            var sample = new VodkaBuild(fixture.Tag,Guid.NewGuid().ToString("N"),fixture.Sha256,key=="lmb");
            string prefix = key=="lmb" ? "LARP_" : key=="emu" ? "XBOX_" : "TEQUILA_";
            var cmd = runtime.Command(sample,game,"series-x","1920x1080",key=="lmb"?"community2":"fsr2",Old,"mnk",lazyPipelines:true);
            Check(!cmd.Environment.ContainsKey(prefix+"LAZY_PIPELINES") &&
                !runtime.Command(sample,game,"series-s","auto","off",Old).Environment.ContainsKey(prefix+"PREWARM_TIER"),
                key+" keeps the engine default unless opted in");
            if (key is "tequila" or "emu")
            {
                Check(UI<Button>("InstallButton").Content.ToString()=="导入便携 ZIP" &&
                    UI<Button>("RuntimePage").Visibility==Visibility.Collapsed,key+" unavailable release uses local package actions");
                Check(VodkaRuntime.AdjacentArchive(key,pin with {Name="../untrusted.zip"},root)==null,
                    key+" adjacent detection rejects a noncanonical archive name");
            }
            if (key=="emu")
            {
                Check(cmd.FileName.EndsWith(@"runner\bin\emu-xbox.exe") && cmd.Environment["XBOX_CAPTION_FPS"]=="1" &&
                    runtime.BindingsVariable=="XBOX_CONTROLS_INI" && cmd.Environment["XBOX_LOG"]!.Contains("xbox_gpu::host") &&
                    VodkaRuntime.SupportsTrainer(sample,key) && !VodkaRuntime.SupportsTrainer(sample),
                    "EMU-XBOX has its own host, log and trainer version checks");
                string trainerRoot = Path.Combine(root,"old-emu");
                LocalFiles.Text(Path.Combine(StoryTrainer.Folder(trainerRoot),"enabled"),"1");
                var unsupported = sample with { Tag="v0.0.3" };
                var oldCommand = runtime.Command(unsupported,game,"series-s","auto","off",Old);
                using var mount = runtime.PreparePortable(trainerRoot,unsupported,oldCommand);
                Check(mount == null && !oldCommand.Environment.ContainsKey(StoryTrainer.LaunchVariable),
                    "an unsupported portable runner skips an enabled trainer even if the plugin needs repair");
                var amd=runtime.Command(sample,game,"series-s","auto","fsr2",new GraphicsCard("AMD Radeon RX 7900 XT",GpuPlatform.Amd)).Environment;
                Check(amd["XBOX_FRAME_GENERATOR"]=="fsr" && amd["XBOX_REFLEX"]=="off","EMU-XBOX Radeon launch is independent of VODKA minimum version");
            }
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
                !cmd.Environment.ContainsKey(prefix+"PREWARM_TIER"),key+" hides unsupported prewarm overrides");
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
        ForkChoices(engines, root, win);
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
        PortableInputFlags(Path.Combine(root, "key-tests"), service);
        ContinuedArchiveSelection(Path.Combine(root,"continued-zip"), game);
    }

    static void ContinuedArchiveSelection(string home, string game)
    {
        var source = new Source { Restriction = System.Net.HttpStatusCode.UnavailableForLegalReasons };
        using var http = new HttpClient(source);
        var runtime = new VodkaRuntime(Path.Combine(home,"continued"),new GitHubReleases(http),"continued");
        string larp = Path.Combine(home,"larp");
        var pin = VodkaRuntime.Baseline("continued")!;
        string file = Path.Combine(home,"optional",pin.Name);
        LocalFiles.Text(file,"new");
        var offer = pin with { Tag="v9.8.7", Bytes=3, Sha256=LocalFiles.Hash(file) };
        Check(VodkaRuntime.AdjacentArchive("continued",offer,home)==file && VodkaRuntime.MatchesArchive(file,offer),
            "a newer Continued package with the unchanged filename is reusable offline");
        foreach (string stale in new[]{"old","truncated"})
        {
            LocalFiles.Text(file,stale);
            Reject(()=>runtime.Install(offer,larp,game,Old,new Quiet(),default,file).GetAwaiter().GetResult(),
                "an explicitly selected stale Continued archive is rejected");
            Check(source.Requests==0 && runtime.Installed()==null,"manual import never falls back to downloading");
            try
            {
                runtime.Install(offer,larp,game,Old,new Quiet(),default,adjacentArchive:file).GetAwaiter().GetResult();
                throw new Exception("unexpected deployment from stale Continued archive");
            }
            catch (HttpRequestException ex) when (ex.StatusCode==System.Net.HttpStatusCode.UnavailableForLegalReasons)
            {
                Check(source.Requests==1 && runtime.Installed()==null && File.ReadAllText(file)==stale,
                    "unmatched optional Continued archive is ignored and preserved for length "+stale.Length);
            }
            source.Requests=0;
        }
    }

    static void PortableInputFlags(string root, Releases service)
    {
        string larp = Path.Combine(root, "Larp"), source = Path.Combine(larp, "controls.ini");
        const string disabled = "enabled = 0\nmove_right = R\n  Enabled = OfF  ; 键鼠\r\nenabled = # blank\r\n";
        string expected = disabled.Replace("OfF","1");
        LocalFiles.Text(source, disabled);
        foreach (var key in new[] { "lmb", "tequila", "emu", "clancy" })
        {
            var runtime = new VodkaRuntime(Path.Combine(root,key), service.Feed, key);
            string independent = VodkaBindings.ApplyLocked(larp, runtime, "auto", false);
            Check(!File.Exists(independent), key+" preserves the engine default until an independent file exists");
            LocalFiles.Text(independent, disabled);
            string copy = VodkaBindings.ApplyLocked(larp, runtime, "pad", true);
            VodkaBindings.ApplyLocked(larp, runtime, "pad", false);
            Check(!File.Exists(copy) && File.ReadAllText(independent)==disabled, key+" pad mode never changes key files");
            VodkaBindings.ApplyLocked(larp, runtime, "mnk", true);
            Check(File.ReadAllText(copy)==VodkaBindings.Header+"\n"+expected &&
                File.ReadAllText(independent)==disabled && File.ReadAllText(source)==disabled &&
                VodkaBindings.Plan(larp, runtime, "auto", true).Text==null,
                key+" restores only the effective enabled flag in the synchronized copy");
            VodkaBindings.ApplyLocked(larp, runtime, "auto", false);
            Check(File.ReadAllText(independent)==expected && File.ReadAllText(source)==disabled,
                key+" re-enables a disabled independent profile at launch");
        }
    }

    // Optional release smoke test. Takes only the ZIP directory; all writes,
    // including the shared profile junctions, are confined to the test root.
    internal static void Packages(string home, string packages)
    {
        using var offline = new HttpClient(new OfflinePackageHandler(packages));
        var service = new Releases(home, offline);
        var quiet = new Quiet();
        string larp = Path.Combine(home,"Larp"), game = Path.Combine(home,"Game");
        Directory.CreateDirectory(larp);
        Directory.CreateDirectory(game);
        LocalFiles.Text(Path.Combine(larp, LocalFiles.PrivateFolder, "manager.json"), "{}");
        LocalFiles.Text(Path.Combine(larp,"controls.ini"), "profile = custom\nmove_up = Y\n");
        var linked = new List<string>();
        try
        {
            foreach (string key in new[] { "lmb","tequila","emu" })
            {
                var runtime = new VodkaRuntime(Path.Combine(home,key),service.Feed,key);
                var pin = PortableFixture(key);
                var archive = Path.Combine(packages,pin.Name);
                var adjacent = Path.Combine(home,"optional",pin.Name);
                LocalFiles.Text(adjacent,"not a package");
                Check(VodkaRuntime.AdjacentArchive(key,pin,home)==adjacent,key+" detects an adjacent candidate");
                Reject(()=>runtime.Install(pin,larp,game,Old,quiet,default,adjacent).GetAwaiter().GetResult(),
                    key+" invalid adjacent file cannot activate an installation");
                runtime.Install(pin,larp,game,Old,quiet,default,adjacentArchive:archive).GetAwaiter().GetResult();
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
                settings.Profile(key).VodkaFollowLarpKeys=false;
                settings.Profile(key).VodkaInput="mnk";
                string independent=VodkaBindings.PathFor(runtime,false);
                if (key is "tequila" or "emu")
                {
                    string runner=Path.Combine(runtime.BuildPath(active),@"runner\controls.ini");
                    string saved=LocalFiles.Hash(runner);
                    Check(!File.Exists(independent) && VodkaBindings.Plan(larp,runtime,"auto",false).Text==File.ReadAllText(runner),
                        key+" seeds the independent layout from the actual runner file without writing on preview");
                    VodkaBindings.ApplyLocked(larp,runtime,"auto",false);
                    Check(File.ReadAllText(independent)==File.ReadAllText(runner) && LocalFiles.Hash(runner)==saved,
                        key+" F10 uses a persistent copy instead of editing the installed runner");
                }
                File.WriteAllText(independent,"enabled = false\r\nmove_up = W\r\n", System.Text.Encoding.BigEndianUnicode);
                string original=LocalFiles.Hash(independent);
                Reject(()=>VodkaProfile.Store(runtime,settings,home,before,before,new Dictionary<string,string>(),
                    ()=>throw new IOException("profile busy")),key+" propagates a failed profile commit");
                Check(LocalFiles.Hash(independent)==original,key+" a failed save restores the original key file");
                VodkaProfile.Store(runtime,settings,home,before,before,new Dictionary<string,string>(),null);
                Check(File.ReadAllText(independent)=="enabled = 1\r\nmove_up = W\r\n" &&
                    File.ReadAllBytes(independent).AsSpan().StartsWith(System.Text.Encoding.BigEndianUnicode.GetPreamble()),
                    key+" saving direct mouse mode preserves the independent profile encoding");
                string customHash=LocalFiles.Hash(independent);
                VodkaBindings.PreserveRunnerKeysLocked(runtime,active);
                Check(LocalFiles.Hash(independent)==customHash,key+" migration respects existing independent keys");
                runtime.Install(pin,larp,game,Old,quiet,default,archive).GetAwaiter().GetResult();
                Check(runtime.Installed()!.Id==active.Id,key+" verifies without reinstalling");
                var cmd=runtime.Command(active,game,"series-s","1280x720",key=="lmb"?"community2":"fsr2",Old);
                using var mods = runtime.PreparePortable(larp,active,cmd);
                Check(File.Exists(cmd.FileName) && (key!="lmb"||File.Exists(cmd.Environment["LARP_MFG_UNLOCKER_DLL"])),
                    key+" prepares verified dependencies");
                if (key is "tequila" or "emu")
                {
                    File.Delete(independent);
                    LocalFiles.Text(Path.Combine(runtime.BuildPath(active),@"runner\controls.ini"),"move_left = N\n");
                }
                File.WriteAllText(runtime.Executable(active),"integrity-test");
                if (key is "tequila" or "emu")
                {
                    var source=new Source { Offline=true };
                    using var http=new HttpClient(source);
                    var local=new VodkaRuntime(runtime.Root,new GitHubReleases(http),key);
                    Reject(()=>local.Install(pin,larp,game,Old,quiet,default).GetAwaiter().GetResult(),
                        key+" damaged files require a local archive");
                    Check(source.Requests==0 && local.Installed()?.Id==active.Id,key+" offline repair never contacts a renamed project");
                }
                runtime.Install(pin,larp,game,Old,quiet,default,archive).GetAwaiter().GetResult();
                Check(runtime.Installed()!.Id!=active.Id && runtime.Ready(runtime.Installed()),key+" repairs the damaged executable");
                if (key is "tequila" or "emu")
                    Check(File.ReadAllText(independent)=="move_left = N\n" &&
                        File.ReadAllText(Path.Combine(runtime.BuildPath(active),@"runner\controls.ini"))=="move_left = N\n",
                        key+" repair preserves legacy F10 edits in place and migrates them to independent keys");
            }
        }
        finally
        {
            foreach(string path in linked)
                if(new DirectoryInfo(path).LinkTarget==NativeSaves.Profile(larp)) Directory.Delete(path,false);
        }
    }
}
