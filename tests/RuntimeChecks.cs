using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using LarpManager;

internal static class RuntimeChecks
{
    sealed class Silent : IProgress<WorkProgress> { public void Report(WorkProgress value) { } }
    static readonly Silent Progress = new();
    static readonly CancellationToken Token = CancellationToken.None;
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception("Failed: "+name);
        Console.WriteLine("PASS "+name);
    }
    static JsonElement Release(string tag,bool preview,params ReleaseInfo[] assets) =>
        JsonSerializer.SerializeToElement(new {tag_name=tag,prerelease=preview,draft=false,published_at=DateTimeOffset.UtcNow,body="",
            assets=assets.Select(r=>new {name=r.Asset,id=r.AssetId,size=r.Bytes,digest="sha256:"+r.Sha256})});
    static void WaitUntil(Func<bool> done)
    {
        var frame=new DispatcherFrame();
        var watch=Stopwatch.StartNew();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
        timer.Tick+=(_,_)=>{if(done()||watch.Elapsed.TotalSeconds>90)frame.Continue=false;};
        timer.Start();Dispatcher.PushFrame(frame);timer.Stop();
        if(!done())throw new TimeoutException("The installation UI did not finish");
    }
    static void Ui(string home,string game,Releases service)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var root=Path.Combine(home,"ui-install");
        var prefs=new Preferences{InstallRoot=root,GameDir=game};
        GraphicsCard[] cards=[new("AMD Radeon RX 6600 XT",GpuPlatform.Amd,8UL<<30),new("NVIDIA GeForce RTX 4080",GpuPlatform.Nvidia,16UL<<30)];
        var win=new MainWindow(prefs,service,false,home,cards)
            {ShowInTaskbar=false,ShowActivated=false};
        T Field<T>(string name) where T:class => (T)win.FindName(name);
        bool Has(ComboBox box,string term)=>box.Items.Cast<object>().Any(o=>o.ToString()!.Contains(term));
        win.Show();
        HudRateChecks();
        var hint=Field<TextBlock>("KeyboardNote");
        var input=Field<ComboBox>("Input");
        Check(hint.Visibility==Visibility.Visible && hint.Text.Contains("D + J") && hint.Text.Contains("I、J、K、L") && hint.Text.Contains("吊臂") && hint.Text.Contains("W/S") && hint.Text.Contains("Shift / Ctrl"),
            "keyboard help shows the inward-stick chord, crane driver keys and all four right-stick directions");
        Check(!Field<Button>("TrainerInstall").IsEnabled && Field<Button>("TrainerToggle").Visibility == Visibility.Collapsed,
            "the story trainer awaits a compatible installed runtime");
        Check(Field<TextBlock>("TrainerMenuHint").Text.Contains("Home") &&
            Field<WrapPanel>("TrainerKeyControls").Visibility == Visibility.Collapsed,
            "the launcher shows the in-game shortcut before installation");
        input.SelectedIndex=1;
        Check(hint.Visibility==Visibility.Collapsed,"controller mode hides the keyboard-only hint");
        input.SelectedIndex=0;
        var mode = Field<ComboBox>("MonitorMode");
        var side = Field<ComboBox>("MonitorSide");
        Check(side.IsEnabled && side.Text == "右侧中段", "an existing configuration defaults to the right middle");
        side.SelectedIndex = 1;
        foreach (int i in new[] { 2, 3, 1, 0 })
        {
            mode.SelectedIndex = i;
            Check(side.IsEnabled == (i < 2) && side.Text == "左侧中段",
                "hardware position follows the monitor mode and retains the chosen side: " + mode.Text);
        }
        var scale=Field<ComboBox>("Upscaler");var framegen=Field<ComboBox>("FrameGen");var choice=Field<ComboBox>("PlatformBox");
        var offline=Field<Button>("OfflineButton");
        Check(win.FindName("CompatibilityButton")==null && win.FindName("PreviewButton")==null, "only stable offline deployment is offered");
        var presets=Field<ComboBox>("PresetBox");
        var recommended=Field<Button>("RecommendButton");
        Check(presets.SelectedItem?.ToString()=="均衡 · 1080p" && Field<TextBlock>("PresetNote").Text.Contains("均衡") &&
            Field<ComboBox>("Fps").Text=="60","new 8 GiB Radeon stages its recommended preset");
        Check(offline.IsEnabled && Field<TextBlock>("ChannelCaption").Text=="内置稳定版" &&
            Field<TextBlock>("OnlineVersion").Text=="v1.4.0-amd" &&
            scale.SelectedItem?.ToString()=="AMD FSR" && !Has(scale,"DLSS") && Has(framegen,"FSR") && !Has(framegen,"DLSS") &&
            !Field<ComboBox>("Reflex").IsEnabled,"offline first-run UI and Radeon graphics");
        choice.SelectedItem=choice.Items.Cast<object>().Single(o=>o.ToString()=="NVIDIA");
        Check(Has(scale,"DLSS") && Has(framegen,"DLSS") && Field<ComboBox>("Reflex").IsEnabled,"explicit override on hybrid system");
        recommended.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(presets.SelectedItem?.ToString()=="高画质 · 4K" && framegen.SelectedItem?.ToString()=="NVIDIA 官方 DLSS 2×" &&
            Field<TextBlock>("GpuLabel").Text.Contains("4080"),"manual target drives recommendation, selected GPU label and DLSS generation");
        choice.SelectedItem=choice.Items.Cast<object>().Single(o=>o.ToString()=="自动识别");
        Check(framegen.SelectedItem?.ToString()=="FSR 2×" && !Has(framegen,"DLSS"),"staged tier adapts to the newly selected vendor");
        recommended.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        offline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(()=>offline.IsEnabled);
        var status=Field<TextBlock>("StatusText").Text;
        Check(status.Contains("已部署") && LocalFiles.VersionAt(root)=="v1.4.0-amd" && Picture.Load(root).Upscaler=="fsr" &&
            Field<Button>("PlayButton").IsEnabled,"stable button deploys the offline AMD build and saves FSR defaults ("+status+")");
        Check(Has(Field<ComboBox>("Resolution"), "2560 × 1600"), "the stable Radeon build offers 16:10 resolutions");
        Check(Field<Button>("TrainerInstall").IsEnabled && Field<Button>("TrainerInstall").Content.ToString() == "安装并启用",
            "the AMD install exposes the optional story trainer through the launch tab");
        if (Releases.Packaged || Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_ZIP") != null)
        {
            using var http = !Releases.Packaged && Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_ZIP") is string zip
                ? new HttpClient(new ArchiveResponse(File.ReadAllBytes(zip))) : null;
            StoryTrainer.Install(root, Progress, Token, http).GetAwaiter().GetResult();
            var second = new MainWindow(prefs, service, false, home, cards) { ShowInTaskbar = false, ShowActivated = false };
            var key = (ComboBox)second.FindName("TrainerKeyBox");
            var apply = (Button)second.FindName("TrainerKeyApply");
            var menuHint = (TextBlock)second.FindName("TrainerMenuHint");
            Check(key.SelectedItem as string == "Home" && apply.IsEnabled, "an installed trainer exposes its current hotkey");
            key.SelectedItem = "End";
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => menuHint.Text.Contains("End"));
            Check(TrainerMenuKey.Effective(root) == "End", "applying a shortcut from the launch tab updates the game configuration");
            key.SelectedItem = "Page Up";
            var menuSettings = Path.Combine(StoryTrainer.Folder(root), "mods", "Kerosene", "settings.ini");
            File.AppendAllText(menuSettings, "\nmenu_key=Page Down\naddons_enabled=0\n");
            // Raise the ordinary WPF activation event without giving a fixture window desktop focus.
            void Activate() => typeof(Window).GetMethod("OnActivated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(second, [EventArgs.Empty]);
            Activate();
            Check(menuHint.Text.Contains("Page Down") && ((TextBlock)second.FindName("TrainerNote")).Text.Contains("扩展设置") &&
                (string?)key.SelectedItem == "Page Up", "returning from the game refreshes the real shortcut and addon state without reverting a pending selection");
            key.SelectedItem = "Page Down";
            using (File.Open(menuSettings, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Activate();
                Check(!apply.IsEnabled && key.SelectedItem == null && !menuHint.Text.Contains("Home"),
                    "an unreadable config never advertises an unverified Home shortcut");
            }
            Activate();
            Check(apply.IsEnabled && (string?)key.SelectedItem == "Page Down" && menuHint.Text.Contains("Page Down"),
                "closing the editor restores the effective shortcut on reactivation");
            var previousSettings = File.ReadAllBytes(menuSettings);
            try
            {
                var pad = (TextBlock)second.FindName("TrainerPadHint");
                var restore = (Button)second.FindName("TrainerPadEnable");
                var favoriteHint = (TextBlock)second.FindName("TrainerWeaponHint");
                var fill = (Button)second.FindName("TrainerFillFavorites");
                Check(pad.Text.Contains("RB + 十字键左") && pad.Text.Contains("150") &&
                    favoriteHint.Text.Contains("6/6") && favoriteHint.Text.Contains("发放武器") &&
                    fill.Visibility == Visibility.Collapsed && restore.Visibility == Visibility.Collapsed,
                    "the trainer displays real controller timing and distinguishes favorites from inventory");
                File.WriteAllText(menuSettings, "menu_key=Page Down\npad_input=0\nmenu_pad=LS+LB\npad_combo_window=230\nfavthing.2=weapon|B46F4EFE|My ES18\n");
                Activate();
                var sprint=(ComboBox)second.FindName("SprintTrigger");
                var sprintNote=(TextBlock)second.FindName("SprintNote");
                sprint.SelectedIndex=1;
                Check(sprintNote.Text.Contains("恢复修改器手柄输入") && !sprintNote.Text.Contains("0.12"),
                    "disabled pad input cannot advertise automatic sprint");
                Check(pad.Text.Contains("关闭") && restore.Visibility == Visibility.Visible && restore.IsEnabled &&
                    favoriteHint.Text.Contains("1/6") && fill.Visibility == Visibility.Visible && fill.IsEnabled,
                    "a partial collection and disabled gamepad offer only the relevant actions");
                key.SelectedItem = "Page Up";
                restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => restore.Visibility == Visibility.Collapsed);
                Check(sprintNote.Text.Contains("0.12") && !sprintNote.Text.Contains("恢复修改器手柄输入"),
                    "restoring pad input also restores the automatic sprint hint");
                sprint.SelectedIndex=0;
                Check(pad.Text.Contains("LB + LS") && pad.Text.Contains("230") && (string?)key.SelectedItem == "Page Up",
                    "restoring pad input refreshes the actual custom combination and preserves a pending menu key");
                fill.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => fill.Visibility == Visibility.Collapsed);
                Check(favoriteHint.Text.Contains("6/6") && File.ReadAllText(menuSettings).Contains("My ES18") &&
                    (string?)key.SelectedItem == "Page Up" && TrainerMenuKey.Effective(root) == "Page Down",
                    "fill button appends only missing favorites without applying or discarding a draft shortcut");
                key.SelectedItem = "Page Down";
                foreach (var existing in new[] { "F5", "F8" })
                {
                    string conflictingBinding = $"menu_key={existing}\n";
                    File.WriteAllText(menuSettings, conflictingBinding);
                    Activate();
                    Check(!key.Items.Contains(existing) && (string?)key.SelectedItem == "F4" &&
                        menuHint.Text.Contains("F4") && File.ReadAllText(menuSettings) == conflictingBinding,
                        $"Kerosene skips reserved {existing} and reports its effective F4 without rewriting the user's setting");
                }
                key.SelectedItem = "Home";
                Activate();
                Check((string?)key.SelectedItem == "Home" && apply.IsEnabled && TrainerMenuKey.Effective(root) == "F4",
                    "reactivation preserves a pending replacement and leaves the conflicting key on disk");
                apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(() => menuHint.Text.Contains("Home"));
                Check(TrainerMenuKey.Effective(root) == "Home" && menuHint.Text.Contains("Home"),
                    "explicitly applying Home clears the old game shortcut conflict");
            }
            finally { File.WriteAllBytes(menuSettings, previousSettings); }
            second.Close();
            var buildFile = Path.Combine(root, "BUILD.txt");
            var previousBuild = File.ReadAllBytes(buildFile);
            try
            {
                File.WriteAllText(buildFile, "LarpCity v1.4-amd-rc.1");
                var upgraded = new MainWindow(prefs, service, false, home, cards) { ShowInTaskbar = false, ShowActivated = false };
                try
                {
                    var upgradedHint = ((TextBlock)upgraded.FindName("TrainerMenuHint")).Text;
                    Check(!Game.Engine(root, game, "series-s", "mnk", "AMD Radeon").Environment.ContainsKey(StoryTrainer.LaunchVariable) &&
                        upgradedHint.Contains("v1.4-amd-rc.1") && !upgradedHint.Contains("Page Down") &&
                        !((Button)upgraded.FindName("TrainerInstall")).IsEnabled && ((Button)upgraded.FindName("TrainerToggle")).IsEnabled,
                        "after a runtime upgrade the launcher explains the trainer is skipped and allows disabling it");
                }
                finally { upgraded.Close(); }
            }
            finally { File.WriteAllBytes(buildFile, previousBuild); }
        }
        var autoClean=Field<CheckBox>("AutoCleanCache");
        var reviewCache=Field<Button>("ReviewCacheButton");
        Check(autoClean.IsChecked==true && reviewCache.IsEnabled &&
            Inside(reviewCache,Field<TabItem>("InstallationTab")),"automatic cache maintenance is enabled in the installation tab");
        autoClean.IsChecked=false;
        autoClean.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!new Installer(root).AutoCleanCache,"cache opt-out persists from the checkbox");
        reviewCache.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(()=>reviewCache.IsEnabled);
        Check(Field<TextBlock>("StatusText").Text.Contains("未发现可安全清理"),"a read-only inspection with no old cache completes without a deletion dialog");
        var args=Game.Engine(root,game,"series-s","mnk",cards[0].Name).ArgumentList;
        int budgetArg=args.IndexOf("--stream-budget");
        Check(budgetArg>=0 && args[budgetArg+1]=="2500","balanced preset sends its streaming budget to the engine");
        Field<TabControl>("Tabs").SelectedItem=Field<TabItem>("GraphicsTab");
        var fps=Field<ComboBox>("Fps");
        var console=Field<ComboBox>("ConsoleMode");
        Check(fps.IsEditable && Has(fps,"144") && Has(fps,"240") && Field<TextBlock>("ConsoleNote").Text.Contains("3977"),
            "high refresh presets and visible Series S budget");
        console.SelectedIndex=1;
        Check(Field<TextBlock>("ConsoleNote").Text.Contains("6236"), "Series X explanation changes immediately");
        var save=Field<Button>("SaveButton");
        fps.SelectedItem="144";
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Picture.Load(root).Fps=="144" && Game.Engine(root,game,"series-x","mnk","AMD Radeon").Environment["LARP_FRAME_RATE"]=="144",
            "selected preset reaches Radeon engine");
        fps.ApplyTemplate();
        var editor=(TextBox)fps.Template.FindName("PART_EditableTextBox",fps);
        editor.Text="173";
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Picture.Load(root).Fps=="173" && Field<TextBlock>("FrameRateNote").Text.Contains("173"),
            "typed non-preset cap saves and updates the visible explanation");
        editor.Text="1001";
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Picture.Load(root).Fps=="173" && Field<TextBlock>("StatusText").Text.Contains("1000"), "out-of-range edit retains saved cap");
        editor.Text="173";
        var file=Path.Combine(root,LocalFiles.Picture);
        var prior=File.ReadAllBytes(file);
        var prefPath=Path.Combine(home,"preferences.json");
        var applied=GraphicsPreset.All.Single(p=>p.Tier==GraphicsTier.Quality);
        presets.SelectedItem=presets.Items.Cast<object>().Single(o=>o.ToString()==applied.Label);
        side.SelectedIndex = 0;
        Field<ComboBox>("Channel").SelectedIndex=1;
        Check(LocalFiles.Read<Preferences>(prefPath).HudOnLeft, "changing the release channel preserves the saved HUD side");
        side.SelectedIndex = 1;
        Check(prior.SequenceEqual(File.ReadAllBytes(file)) && Picture.Load(root).Fps=="173" &&
            LocalFiles.Read<Preferences>(prefPath).Console=="series-x" && Field<ComboBox>("Fps").Text=="173",
            "preview and an unrelated channel preference leave saved graphics and console intact");
        var budget=Field<ComboBox>("StreamBudget");
        budget.SelectedIndex=1;
        Check(presets.SelectedItem?.ToString()=="自定义","editing an advanced value changes the preset to custom");
        presets.SelectedItem=presets.Items.Cast<object>().Single(o=>o.ToString()==applied.Label);
        save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var saved=Picture.Load(root);
        Check(saved==applied.CreatePicture(cards[0],"173") && applied.Details.All(d=>
            IniFile.Read(file, GraphicsDetail.Options.Single(o=>o.Key==d.Key).Section)[d.Key]==d.Value) &&
            LocalFiles.Read<Preferences>(prefPath).Console=="series-s","saved preset includes picture, native RT, texture, budget, cap and console");
        win.Close();
        var reopened=new MainWindow(LocalFiles.Read<Preferences>(prefPath),service,false,home,cards);
        Check(((ComboBox)reopened.FindName("MonitorSide")).Text == "左侧中段", "the saved HUD side is restored on reopen");
        Check(((ComboBox)reopened.FindName("PresetBox")).SelectedItem?.ToString()==applied.Label,
            "saved preset identified on reopening the installation");
        Check(Inside((DependencyObject)reopened.FindName("DetailGrid"),(DependencyObject)reopened.FindName("GraphicsTab")) &&
            Inside((DependencyObject)reopened.FindName("ConsoleMode"),(DependencyObject)reopened.FindName("GraphicsTab")) &&
            Inside((DependencyObject)reopened.FindName("SensorButton"),(DependencyObject)reopened.FindName("LaunchTab")) &&
            Inside((DependencyObject)reopened.FindName("TextLanguage"),(DependencyObject)reopened.FindName("LaunchTab")),
            "graphics, advanced tracing and launch/monitoring controls belong to their intended tabs");
        reopened.Close();
        foreach (var card in cards)
        {
            var freshRoot = Path.Combine(home, "ui-stable-" + card.Platform);
            var fresh = new MainWindow(new Preferences {InstallRoot = freshRoot, GameDir = game}, service, false, home, [card]);
            var deploy = (Button)fresh.FindName("OfflineButton");
            var expected = Releases.BuiltIn(card.Platform).BuildTag;
            Check(deploy.IsEnabled && ((TextBlock)fresh.FindName("OnlineVersion")).Text == expected,
                $"offline first launch offers {expected} even when the release cache is empty or stale");
            var channel = (ComboBox)fresh.FindName("Channel");
            channel.SelectedIndex=1;
            Check(deploy.IsEnabled && !((Button)fresh.FindName("InstallButton")).IsEnabled &&
                !((TextBlock)fresh.FindName("ChannelCaption")).Text.Contains("内置") &&
                ((TextBlock)fresh.FindName("OnlineVersion")).Text=="待检查",
                $"offline {card.Platform} offers no bundled test build while stable remains available");
            channel.SelectedIndex=0;
            deploy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(() => deploy.IsEnabled);
            Check(LocalFiles.VersionAt(freshRoot) == expected && ((Button)fresh.FindName("PlayButton")).IsEnabled &&
                ((Button)fresh.FindName("TrainerInstall")).IsEnabled &&
                File.ReadAllText(Path.Combine(freshRoot, "controls.example.ini")) == File.ReadAllText(Path.Combine(freshRoot, "controls.ini")),
                $"the stable button installs {expected} defaults with native trainer support");
            fresh.Close();
            if (card.Platform == GpuPlatform.Nvidia)
            {
                (Picture.Load(freshRoot) with { Generator = CommunityDlssg.Provider, Upscaler = "dlss", FrameGeneration = "2x" }).Store(freshRoot);
                foreach (var gpu in new[] { "RTX 2080 Ti", "RTX 4080", "RTX 5090" })
                {
                    var vars = Game.Engine(freshRoot,game,"series-s","mnk",gpu).Environment;
                    bool useCommunity = gpu == "RTX 2080 Ti";
                    Check(vars["LARP_FG_BACKEND"] == (useCommunity ? "streamline" : "ngx") &&
                        vars["LARP_MFG_UNLOCKER"] == (useCommunity ? "1" : "0") && vars.ContainsKey("LARP_MFG_UNLOCKER_DLL") == useCommunity,
                        $"{expected} uses the correct frame generation backend for {gpu} with a saved community profile");
                }
            }
        }
        var olderGpuRoot = Path.Combine(home, "ui-community");
        Directory.CreateDirectory(Path.Combine(olderGpuRoot, "bin"));
        File.WriteAllText(Path.Combine(olderGpuRoot, "bin", "larp.exe"), "fixture");
        File.WriteAllText(Path.Combine(olderGpuRoot, "BUILD.txt"), "LarpCity v1.3.0 - Windows NVIDIA (FULL)");
        var olderPrefs = new Preferences {InstallRoot = olderGpuRoot, GameDir = game};
        var olderCards = new[] { new GraphicsCard("GeForce RTX 2080 Ti", GpuPlatform.Nvidia, 11UL << 30) };
        var communityWindow = new MainWindow(olderPrefs, service, false, home, olderCards);
        var communityChoices = (ComboBox)communityWindow.FindName("FrameGen");
        Check(communityChoices.Items.Cast<object>().Count(o => o.ToString()!.StartsWith("社区 DLSS-G")) == CommunityDlssg.Modes.Length &&
            !Has(communityChoices,"NVIDIA 官方"), "Turing exposes separate community choices without claiming native FG");
        var guidance = (TextBlock)communityWindow.FindName("RenderNote");
        communityChoices.SelectedItem = communityChoices.Items.Cast<object>().First(o => o.ToString()!.Contains("6×"));
        Check(guidance.Text.Contains("显示器刷新率"), "experimental multipliers explain the display refresh limit");
        communityChoices.SelectedItem = communityChoices.Items.Cast<object>().First(o => o.ToString() == "社区 DLSS-G 2×");
        Check(guidance.Text.Contains("F9") && !guidance.Text.Contains("最低倍率"), "selecting 2x restores the keyboard and monitor guidance");
        ((Button)communityWindow.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        communityWindow.Close();
        var restored = new MainWindow(olderPrefs, service, false, home, olderCards);
        Check(((ComboBox)restored.FindName("FrameGen")).SelectedItem?.ToString() == "社区 DLSS-G 2×",
            "the RTX 2080 Ti graphics menu saves and restores the community provider");
        restored.Close();
        var oldPicture = Picture.Load(olderGpuRoot);
        var custom = Path.Combine(olderGpuRoot, LocalFiles.Picture);
        File.AppendAllText(custom, "\n[custom]\nresolution = 1440P\nupscaler = DLSS\nframe_generator = 1\nframe_generation = 2\n" +
            "reflection_quality = 2  ; my reflection\ntexture_detail = FULL\nFrame_Generation = off\n");
        var legacy = new MainWindow(olderPrefs, service, false, home, olderCards);
        Check(((ComboBox)legacy.FindName("FrameGen")).Text.StartsWith("社区 DLSS-G 3×") &&
            ((ComboBox)legacy.FindName("Resolution")).Text == "2560 × 1440" &&
            ((ComboBox)legacy.FindName("Upscaler")).Text == "NVIDIA DLSS",
            "custom F10 settings reopen with the effective multiplier, resolution and provider");
        var legacyPreset = (ComboBox)legacy.FindName("PresetBox");
        legacyPreset.SelectedItem = legacyPreset.Items.Cast<object>().Single(o => o.ToString() == GraphicsPreset.All[0].Label);
        ((Button)legacy.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        legacy.Close();
        var legacySettings = IniFile.Read(custom, "custom");
        Check(legacySettings["resolution"] == "1920x1080" && legacySettings["reflection_quality"] == "low" &&
            legacySettings["texture_detail"] == "2 levels down" && File.ReadAllText(custom).Contains("reflection_quality = low  ; my reflection") &&
            File.ReadAllText(custom).Contains("Frame_Generation = off"),
            "applying a preset updates the effective entries outside standard sections and preserves comments and unrelated keys");
        (oldPicture with { FrameGeneration="6x" }).Store(olderGpuRoot);
        foreach (var (gpu, limit) in new[] { ("RTX 4070 Ti SUPER", 2), ("GeForce RTX 5090 D V2", 6) })
        {
            var native = new MainWindow(olderPrefs, service, false, home, [new GraphicsCard(gpu, GpuPlatform.Nvidia, 16UL<<30)]);
            var options = (ComboBox)native.FindName("FrameGen");
            Check(options.SelectedItem?.ToString()==$"NVIDIA 官方 DLSS {limit}×" && !Has(options,"社区") && !Has(options,"FSR") &&
                options.Items.Cast<object>().Count(o=>o.ToString()!.StartsWith("NVIDIA 官方"))==limit-1,
                gpu+" opens an existing community profile with only official DLSS frame generation choices");
            ((Button)native.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Picture.Load(olderGpuRoot) is {Generator:"dlss"} savedNative && savedNative.FrameGeneration==$"{limit}x" &&
                !CommunityDlssg.Selected(olderGpuRoot), gpu+" saves the native provider and supported multiplier");
            native.Close();
            (oldPicture with { FrameGeneration="6x" }).Store(olderGpuRoot);
        }
        app.Shutdown();
    }
    static bool Inside(DependencyObject element, DependencyObject ancestor)
    {
        for(DependencyObject? p=element;p!=null;p=LogicalTreeHelper.GetParent(p)) if(p==ancestor) return true;
        return false;
    }

    static void GameSettingsChecks(string root)
    {
        string path = Path.Combine(root, LocalFiles.Picture);
        string build = Path.Combine(root, "BUILD.txt");
        const string folder = @"D:\My #1 games; cache\pipelines";
        const string cacheLine = "pipeline_cache_dir = \"" + folder + "\" ; my path";
        LocalFiles.Text(path, "[picture]\nupscaler = fsr\nupscaler = \"DLSS\" ; after \"old\"\n" +
            "frame_generation = \"2\"\nframe_generator = \"1\"\nresolution = \"1440P\"\n" +
            "upscaler_sharpening = \"0\"\nreflex = \"2\"\nmotion_blur = \"off\"\n" +
            "upscaler_mode = \"0.6666667\"\n[layer]\n" + cacheLine + "\n");
        foreach (var version in new[] { "v1.3.0", "v1.3.1-rc.3" })
        {
            LocalFiles.Text(build, $"LarpCity {version} - Windows NVIDIA");
            Check(Picture.Load(root).Upscaler == "fsr" && !IniFile.SupportsQuotedSettings(root),
                version + " uses the original plain syntax and ignores a quoted override");
        }
        foreach (var version in new[] { "v1.3.1-rc.4", "v1.3.1", "v1.3.1-amd", "v1.4.0", "v1.4.0-amd" })
        {
            LocalFiles.Text(build, $"LarpCity {version}");
            Check(Picture.Load(root) is { Upscaler:"dlss", FrameGeneration:"3x", Generator:"dlss",
                Resolution:"2560x1440", Quality:"quality", Sharpening:"off", Reflex:"boost", Blur:"off" },
                version + " parses quoted choices and numeric aliases from the game settings");
        }
        var picture = Picture.Load(root);
        picture.Store(root);
        Check(Picture.Load(root) == picture && File.ReadAllText(path).Contains("upscaler = dlss ; after \"old\"") &&
            File.ReadAllText(path).Contains(cacheLine) && IniFile.ReadGameSettings(path, true)["pipeline_cache_dir"] == folder,
            "saving aliases preserves the effective values, inline comment and quoted custom cache path");
        string replacement = @"E:\#2; alternate";
        string updated = IniFile.RenderGameSettings(path, true, ("layer", new() { ["pipeline_cache_dir"] = replacement }))!;
        File.WriteAllText(path, updated + "broken = \"a\"junk ; note\npadded = \" a \"#note\n");
        var settings = IniFile.ReadGameSettings(path, true);
        Check(settings["pipeline_cache_dir"] == replacement && updated.Contains("\" ; my path") &&
            settings["broken"] == "\"a\"junk" && settings["padded"] == " a ",
            "quoted paths retain literal delimiters, malformed quotes fall back to plain syntax");
        foreach (var (value, mode) in new[] { ("0","off"), ("off","off"), ("1","2x"), ("5","6x"), ("default","default") })
        {
            File.AppendAllText(path, $"frame_generation = {value}\n");
            var loaded = Picture.Load(root);
            loaded.Store(root);
            Check(loaded.FrameGeneration == mode && Picture.Load(root) == loaded,
                "game frame setting survives a full read and save: " + value);
        }
        const string wide = "resolution = 3840x1200 ; saved by a newer runtime";
        File.WriteAllText(path, "[picture]\nresolution = 1080p\n" + wide + "\n");
        LocalFiles.Text(build, "LarpCity v1.3.0 - Windows NVIDIA");
        var old = Picture.Load(root);
        (old with { Fps = "120" }).Store(root);
        Check(old.Resolution == "1920x1080" && File.ReadAllText(path).Contains(wide),
            "an unsupported ultrawide size neither overrides a valid resolution nor disappears when saving another option");
        LocalFiles.Text(build, "LarpCity v1.3.1 - Windows NVIDIA");
        Check(Picture.Load(root) is { Resolution:"3840x1200", Fps:"120" },
            "after upgrading, the same file enables the newly supported resolution");

        foreach (var size in new[] { "1280x800", "1920x1200", "2560x1600", "2880x1800" })
        {
            string last = $"resolution = {size} ; F10";
            File.WriteAllText(path, "[picture]\nresolution = 1080p\n" + last + "\n");
            LocalFiles.Text(build, "LarpCity v1.3.1 - Windows NVIDIA");
            var downgraded = Picture.Load(root);
            (downgraded with { Fps = "165" }).Store(root);
            Check(downgraded.Resolution == "1920x1080" && File.ReadAllText(path).Contains(last),
                $"downgrading preserves the later {size} setting while using the earlier supported resolution");
            foreach (var tag in new[] { "v1.4-rc.3", "v1.4.0", "v1.4.2-amd" })
            {
                LocalFiles.Text(build, "LarpCity " + tag);
                var current = Picture.Load(root);
                current.Store(root);
                Check(current.Resolution == size && Picture.Load(root) == current && File.ReadAllText(path).Contains(last),
                    $"{tag} honors the last 16:10 setting {size} across saves");
            }
        }
        File.WriteAllText(path, "[picture]\nupscaler = fsr\nupscaler = future-mode ; F10\n");
        var compatible = Picture.Load(root);
        (compatible with { Fps = "120" }).Store(root);
        Check(compatible.Upscaler == "fsr" && File.ReadAllText(path).Contains("upscaler = future-mode ; F10"),
            "saving an unrelated option preserves an unrecognized later F10 override");
        (compatible with { Upscaler = "dlss" }).Store(root);
        Check(Picture.Load(root).Upscaler == "dlss" && File.ReadAllText(path).Contains("upscaler = dlss ; F10"),
            "an explicit edit replaces the last unknown option and retains its comment");

        const string custom = "upscaler =  ; empty\nupscaler_mode = \"\" # empty\nreflex = \"x#y\" ; unknown\n" +
            "upscaler_sharpening = future-mode\nfuture_setting = \"a#b;c\" # preserve\n";
        File.WriteAllText(path, "[picture]\n" + custom);
        var fallback = Picture.Load(root);
        fallback.Store(root);
        Check(fallback is { Upscaler:"default", Quality:"default", Reflex:"default", Sharpening:"future-mode" } &&
            File.ReadAllText(path).Contains(custom), "malformed graphics choices no longer block saving or erase custom entries");
        (fallback with { Upscaler = "fsr", Quality = "quality", Reflex = "on" }).Store(root);
        Check(Picture.Load(root) is { Upscaler:"fsr", Quality:"quality", Reflex:"on", Sharpening:"future-mode" } &&
            File.ReadAllText(path).Contains("reflex = on ; unknown"), "explicit edits replace malformed entries and preserve comments");
    }

    static void Presets()
    {
        GraphicsCard Card(string name, GpuPlatform vendor, int gb) => new(name,vendor,(ulong)gb<<30);
        var nv=GpuPlatform.Nvidia; var amd=GpuPlatform.Amd;
        foreach(var (card,tier) in new[] {
            (Card("GeForce RTX 3050",nv,6), GraphicsTier.Entry), (Card("GeForce RTX 3060",nv,12),GraphicsTier.Balanced),
            (Card("GeForce RTX 2080 Ti",nv,22), GraphicsTier.Quality), (Card("RTX 4090 Laptop GPU",nv,16),GraphicsTier.Quality),
            (Card("GeForce RTX 4080",nv,16),GraphicsTier.Ultra), (Card("RTX4090D",nv,24),GraphicsTier.Ultra),
            (Card("GeForce RTX 5090DV2",nv,24),GraphicsTier.Ultra), (Card("Radeon RX 6500 XT",amd,4),GraphicsTier.Entry),
            (Card("Radeon RX 6600 XT",amd,8),GraphicsTier.Balanced), (Card("Radeon RX 6700 XT",amd,12),GraphicsTier.Quality),
            (Card("Radeon RX 7900 XTX",amd,24),GraphicsTier.Ultra), (Card("Radeon RX 9070 XT",amd,16),GraphicsTier.Ultra),
            (Card("Radeon 780M",amd,0),GraphicsTier.Entry), (Card("Unknown GPU",amd,24),GraphicsTier.Balanced)})
            Check(GraphicsPreset.Recommend(card)?.Tier==tier,"model and dedicated VRAM recommendation: "+card.Name);
        Check(GraphicsPreset.Recommend(null)==null && GraphicsPreset.Recommend(Card("Unknown",nv,0))==null,
            "unidentified hardware offers manual presets");
        var top=GraphicsPreset.All.Single(p=>p.Tier==GraphicsTier.Ultra);
        var oldRtx=top.CreatePicture(Card("GeForce RTX 2080 Ti",nv,11),"120");
        var gtx=top.CreatePicture(Card("GeForce GTX 1080",nv,8),"120");
        Check(oldRtx is {Upscaler:"dlss", FrameGeneration:"2x", Generator:"fsr", Fps:"120"} &&
            gtx is {Upscaler:"fsr", FrameGeneration:"off"} && top.CreatePicture(null,"120").FrameGeneration=="off",
            "presets respect older RTX, GTX and unverifiable frame-generation capabilities");
        foreach(var p in GraphicsPreset.All)
        {
            var picture=p.CreatePicture(Card("Radeon RX 7900 XTX",amd,24),"144");picture.Validate();
            Check(GraphicsDetail.Options.All(o=>p.Details.TryGetValue(o.Key,out var value)&&o.Choices.Any(c=>c.Value==value)) &&
                picture.Upscaler=="fsr" && picture.Reflex=="off" && picture.Fps=="144", "valid settings for "+p.Label);
        }
    }
    sealed class ArchiveResponse(byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    internal static void TrainerSettingsChecks(string root)
    {
        var legacy = new StoryTrainer.State(true, true, false, TrainerQuickTools.Status.Outdated) { UpdateAvailable = true };
        Check(legacy.CanAutoUpgrade == Releases.Packaged && !(legacy with { Enabled = false }).CanAutoUpgrade,
            "only an enabled legacy trainer with a bundled upgrade can prepare sprint on launch");
        foreach (var unavailable in new[] { TrainerQuickTools.Status.Conflict, TrainerQuickTools.Status.Damaged })
        {
            var blocked = legacy with { QuickTools = unavailable };
            Check(!blocked.Healthy && !blocked.CanAutoUpgrade, $"an available host update cannot hide {unavailable} quick tools");
        }
        string path = Path.Combine(StoryTrainer.Folder(root), "mods", "Kerosene", "settings.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        const string bad = "Kerosene settings";
        const string guard = TrainerMenuKey.GuardKey + "=1";
        var latin = System.Text.Encoding.Latin1;
        byte[] bom = System.Text.Encoding.UTF8.GetPreamble();
        // 0x81 is an arbitrary legacy-code-page byte. Editing ASCII keys must keep it verbatim.
        string header = "# " + (char)0x81 + " " + bad + "language=untouched\r\n[settings]\r\n";
        string tail = "language=zh-CN\r\nmenu_key=End\r\nlanguage=en-US\r\ncustom.note=Kerosene settingsvalue";
        File.WriteAllBytes(path, [.. bom, .. latin.GetBytes(header + bad + bad + tail)]);
        TrainerMenuKey.PrepareForLaunch(root);
        byte[] clean = [.. bom, .. latin.GetBytes(header + guard + "\r\n" + tail)];
        Check(File.ReadAllBytes(path).SequenceEqual(clean), "visual header recovery preserves later language overrides, BOM, comments, legacy bytes and CRLF");
        DateTime stamp = File.GetLastWriteTimeUtc(path);
        TrainerMenuKey.PrepareForLaunch(root);
        Check(File.GetLastWriteTimeUtc(path) == stamp && File.ReadAllBytes(path).SequenceEqual(clean),
            "a second trainer preparation leaves the protected file untouched");
        File.WriteAllText(path, bad + bad + guard + "\nlanguage=en-US\nmenu_key=Page Down\naddon_disabled=custom\n");
        TrainerMenuKey.PrepareForLaunch(root);
        Check(File.ReadAllText(path) == guard + "\nlanguage=en-US\nmenu_key=Page Down\naddon_disabled=custom\n",
            "repeated upstream saves damage only the disposable first key and are normalized on launch");
        File.WriteAllText(path, "# Header\n" + bad + "menu_key=End\nclean_key=F4\n");
        Check(TrainerMenuKey.Effective(root) == "End" && File.ReadAllText(path).Contains(bad + "menu_key"),
            "the launcher reads a damaged first shortcut without writing during a running session");
        File.WriteAllText(path, bad + "addon_private.option-1=7\nmenu_key=Home\n");
        TrainerMenuKey.PrepareForLaunch(root);
        Check(File.ReadAllText(path) == guard + "\naddon_private.option-1=7\nmenu_key=Home\n",
            "an addon-owned first setting receives the same protection as host settings");
        File.WriteAllText(path, "custom=1\n" + bad + "notes=left intact\n; " + bad + "x=y\n");
        TrainerMenuKey.PrepareForLaunch(root);
        Check(File.ReadAllText(path) == guard + "\ncustom=1\n" + bad + "notes=left intact\n; " + bad + "x=y\n",
            "recovery is confined to the first assignment and leaves other matching text intact");
        byte[] wide = System.Text.Encoding.Unicode.GetPreamble().Concat(System.Text.Encoding.Unicode.GetBytes("menu_key=End\r\n")).ToArray();
        File.WriteAllBytes(path, wide);
        TrainerMenuKey.PrepareForLaunch(root);
        Check(File.ReadAllBytes(path).SequenceEqual(wide), "unsupported UTF-16 is preserved byte for byte");
    }

    static void AimChecks(string root, string game, string settings)
    {
        var original = File.ReadAllBytes(settings);
        try
        {
            using var guard = LocalFiles.Lock(root);
            var start = Game.Engine(root, game, "series-s", "mnk", "AMD Radeon");
            string? Follow()
            {
                using var session = StoryTrainer.PrepareForLaunch(root, start);
                return start.Environment.TryGetValue(TrainerMenuKey.FollowVariable, out var v) ? v : null;
            }
            var initial = TrainerMenuKey.Read(root).Aim;
            start.Environment[TrainerMenuKey.FollowVariable] = "head";
            Check(initial == default && Follow() == null, "both optional assists start off and reject inherited aim settings");
            File.AppendAllText(settings, "\nremember.Aim Assist.FOV Radius=9\n");
            TrainerMenuKey.StoreAim(root, initial, "head", "chest", () => {});
            var both = TrainerMenuKey.Read(root).Aim;
            Check(both is { Follow: "head", Shot: "chest", Direct: false, CustomTargets: false } && Follow() == "head" &&
                File.ReadAllText(settings).Contains("remember.Aim Assist.Line-of-Sight Check=1"),
                "camera follows the head independently of hostile-only chest shot correction");
            var saved = File.ReadAllBytes(settings);
            try { TrainerMenuKey.StoreAim(root, both, null, null, () => throw new IOException("profile")); throw new Exception("missing profile failure"); }
            catch (IOException ex) when (ex.Message == "profile") { }
            Check(saved.SequenceEqual(File.ReadAllBytes(settings)), "profile failure restores the previous trainer file exactly");
            TrainerMenuKey.StoreAim(root, both, null, "head", () => {});
            var shot = TrainerMenuKey.Read(root).Aim;
            Check(shot is { Follow: null, Shot: "head" } && Follow() == null &&
                File.ReadAllText(settings).Contains("remember.Aim Assist.FOV Radius=9"),
                "shot-only mode clears follow and keeps the in-game radius");
            TrainerMenuKey.StoreAim(root, shot, "chest", null, () => {});
            Check(TrainerMenuKey.Read(root).Aim is { Shot: null } && Follow() == "chest",
                "camera-only mode clears shot correction");
            File.WriteAllText(settings, TrainerMenuKey.Defaults + "remember.Aim Assist.Mode=2|Silent Aim (Direct Hit)\n" +
                "remember.Aim Assist.Aim Part=0|Chest\nremember.Aim Assist.Target Filter=2|All Living Peds\n");
            var custom = TrainerMenuKey.Read(root).Aim;
            var customBytes = File.ReadAllBytes(settings);
            TrainerMenuKey.StoreAim(root, custom, null, custom.Shot, () => {});
            Check(custom is { Direct: true, CustomTargets: true, Shot: "chest" } && File.ReadAllBytes(settings).SequenceEqual(customBytes),
                "named in-game options win and a plain save preserves custom effects");
            File.AppendAllText(settings, "remember_options=0\n");
            try { TrainerMenuKey.StoreAim(root, custom, null, "head", () => {}); throw new Exception("accepted stale options"); }
            catch (IOException) {}
            var disabled = TrainerMenuKey.Read(root).Aim;
            try { TrainerMenuKey.StoreAim(root, disabled, null, "head", () => {}); throw new Exception("enabled remember implicitly"); }
            catch (IOException) {}
            TrainerMenuKey.StoreAim(root, disabled, "head", disabled.Shot, () => {});
            Check(TrainerMenuKey.Read(root).Aim is { Follow: "head", RememberOff: true, Direct: true, Shot: "chest" },
                "disabled remember blocks new shot settings without affecting camera follow");
        }
        finally { File.WriteAllBytes(settings, original); }
    }

    static void TrainerChecks(string root, string game)
    {
        bool StartsWithTrainer() => Game.Engine(root, game, "series-s", "mnk", "AMD Radeon").Environment.ContainsKey(StoryTrainer.LaunchVariable);
        void Install(byte[] bytes)
        {
            using var http = new HttpClient(new ArchiveResponse(bytes));
            StoryTrainer.Install(root, Progress, Token, http).GetAwaiter().GetResult();
        }
        Check(!StartsWithTrainer() && StoryTrainer.Read(root) == default, "ordinary launches omit the trainer");
        try { Install([1, 2, 3]); throw new Exception("trainer accepted an invalid download"); } catch (InvalidDataException) { }
        Check(StoryTrainer.Read(root) == default, "a failed download leaves the installation untouched");
        var path = Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_ZIP");
        if (Releases.Packaged)
        {
            TrainerSpawnChecks.Upgrade(root);
            StoryTrainer.Install(root, Progress, Token).GetAwaiter().GetResult();
        }
        else if (string.IsNullOrEmpty(path)) return;
        else Install(File.ReadAllBytes(path));
        var dir = Path.Combine(root, LocalFiles.PrivateFolder, "kerosene");
        var settings = Path.Combine(dir, "mods", "Kerosene", "settings.ini");
        var plugin = Path.Combine(dir, "mods", "Kerosene.asi");
        var addon = Path.Combine(dir, "mods", TrainerQuickTools.FileName);
        var receipt = Path.Combine(dir, TrainerQuickTools.Receipt);
        void Prepare()
        {
            using var guard = LocalFiles.Lock(root);
            LocalFiles.RequireStopped(root);
            using var session = StoryTrainer.PrepareForLaunch(root, Game.Engine(root, game, "series-s", "mnk", "AMD Radeon"));
        }
        string addonHash = File.ReadAllText(receipt).Trim();
        var cache = Path.Combine(dir, StoryTrainer.CacheName);
        var archive = File.ReadAllBytes(path ?? cache);
        Check(LocalFiles.Hash(cache) == "480609eb6048bfa68319c38ed4b0310e8ff0346d68ae27d82520bc67fb3f90bc" &&
            File.ReadLines(settings).Count(line => line.StartsWith("favthing.")) == 6,
            "the official 0.15.0-alpha release and six native favorites install offline");
        Check(File.ReadAllBytes(cache).SequenceEqual(archive), "the first install keeps a verified package for offline repairs");
        Check(LocalFiles.Hash(addon) == addonHash && TrainerMenuKey.Effective(root) == "Home",
            "fresh installs deploy the verified in-game addon and its configured shortcut");
        AimChecks(root, game, settings);
        TrainerSpawnChecks.ExerciseSettings(root);
        File.Delete(settings);
        Prepare();
        Check(TrainerMenuKey.Read(root) is { Key: "Home", WeaponCount: 6 } && File.ReadAllText(settings).Contains("language=zh-CN"),
            "a missing settings file restores the same language, menu and favorites as a fresh install");
        File.WriteAllText(settings, TrainerMenuKey.Defaults);
        Prepare();
        Check(TrainerMenuKey.Read(root).WeaponCount == 0, "a deliberately cleared collection stays empty on launch");
        File.Delete(addon); File.Delete(receipt);
        StoryTrainer.SetEnabled(root, false); Prepare();
        Check(!File.Exists(addon), "disabled legacy installations do not acquire an addon at launch");
        StoryTrainer.SetEnabled(root, true); Prepare(); Prepare();
        Check(LocalFiles.Hash(addon) == addonHash && File.ReadAllText(receipt).Trim() == addonHash,
            "an enabled legacy install migrates offline on the normal preparation path and can retry");
        foreach (string variable in new[] { "LARP_MANAGER_TEST_TRAINER_PREVIOUS", "LARP_MANAGER_TEST_TRAINER_14",
            "LARP_MANAGER_TEST_TRAINER_142", "LARP_MANAGER_TEST_TRAINER_143", "LARP_MANAGER_TEST_TRAINER_144",
            "LARP_MANAGER_TEST_TRAINER_145", "LARP_MANAGER_TEST_TRAINER_146", "LARP_MANAGER_TEST_TRAINER_150" })
        {
            if (Environment.GetEnvironmentVariable(variable) is not string previous) continue;
            File.Copy(previous, addon, true); File.Delete(receipt);
            Check(StoryTrainer.Read(root).QuickTools == TrainerQuickTools.Status.Outdated,
                $"the prior payload {Path.GetFileName(previous)} is identified from its own SHA-256");
            Prepare();
            Check(LocalFiles.Hash(addon) == addonHash && File.ReadAllText(receipt).Trim() == addonHash,
                "the previous release upgrades offline even after losing just its receipt");
        }
        Check(StartsWithTrainer() && StoryTrainer.Read(root) is { Healthy: true, Enabled: true } &&
            File.ReadAllText(settings).Contains("language=zh-CN") && File.ReadAllText(settings).Contains("menu_key=Home"),
            "a verified package enables the menu with Chinese and the Home key");
        Check(!File.Exists(Path.Combine(dir, "bin", "xinput1_4.dll")) && !File.Exists(Path.Combine(dir, "install.bat")) &&
            !File.Exists(Path.Combine(root, "bin", "xinput1_4.dll")), "only the author's native mod payload was installed");
        File.WriteAllText(settings, "Kerosene settingslanguage=en-US\nmenu_key=End\n");
        Prepare();
        Check(File.ReadAllText(settings) == TrainerMenuKey.GuardKey + "=1\nlanguage=en-US\nmenu_key=End\n",
            "the normal enabled engine launch repairs existing visual settings before the plugin reads them");
        const string fallback = "\uFEFF# 中文备注\r\nmenu_key=End\r\n[account]\r\nMENU_KEY=Delete\r\nclean_key=F5\r\n  menu_key = Home ; my note\r\n";
        File.WriteAllText(settings, fallback);
        Check(TrainerMenuKey.Effective(root) == "F4", "named keys with inline notes fall back exactly as the flat host parser does");
        TrainerMenuKey.Set(root, "End");
        var keyBytes = File.ReadAllBytes(settings);
        Check(keyBytes.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(fallback.Replace("  menu_key = Home ; my note", "  ; my note\r\n  menu_key = End")))
            && TrainerMenuKey.Effective(root) == "End", "saving a key preserves BOM, CRLF, sections, other assignments and the original note");
        File.AppendAllText(settings, "menu_key=0x22 # manual\r\nMENU_KEY=Home\r\naddons_enabled=0 # disabled\r\n");
        Check(TrainerMenuKey.Read(root) == new TrainerMenuKey.Menu("Page Down", false),
            "hex key prefixes, case-sensitive names and global addon disable match the game");
        File.AppendAllText(settings, "addons_enabled=0x1\r\naddon_disabled=other, gtavi.oneclick.quicktools\r\n");
        Check(!TrainerMenuKey.Read(root).QuickToolsEnabled, "a disabled individual addon is visible to the launcher");
        File.AppendAllText(settings, "addon_disabled=other\r\n");
        Check(TrainerMenuKey.Read(root).QuickToolsEnabled, "other disabled addons do not obscure quick tools");
        // The host reads raw bytes. C4 E3 BA C3 is a GBK comment (“你好”).
        byte[] legacy = [.. "# "u8, 0xc4, 0xe3, 0xba, 0xc3, .. "\r\nmenu_key=End\r\naddons_enabled=0\r\n"u8];
        File.WriteAllBytes(settings, legacy);
        Check(TrainerMenuKey.Read(root) == new TrainerMenuKey.Menu("End", false), "legacy-encoded comments do not hide game settings");
        TrainerMenuKey.Set(root, "Page Up");
        byte[] savedLegacy = [.. legacy[..8], .. "menu_key=Page Up\r\naddons_enabled=0\r\n"u8];
        Check(File.ReadAllBytes(settings).SequenceEqual(savedLegacy), "editing a shortcut preserves the original comment bytes and line endings");
        var keyCodes = new (string Name, int Vk)[]
        {
            ("Home", 0x24), ("End", 0x23), ("Page Up", 0x21), ("Page Down", 0x22), ("Delete", 0x2e),
            ("Scroll Lock", 0x91), ("Pause", 0x13), ("Num *", 0x6a), ("Num /", 0x6f), ("Num -", 0x6d), ("Num +", 0x6b),
            ("F1", 0x70), ("F3", 0x72), ("F4", 0x73), ("F5", 0x74), ("F8", 0x77), ("F11", 0x7a), ("F12", 0x7b)
        };
        Check(TrainerMenuKey.Choices.ToHashSet().SetEquals(keyCodes.Select(entry => entry.Name).Except(["F5", "F8"])),
            "the launcher offers only the 16 menu keys not reserved by Kerosene or LARP");
        foreach (var (name, code) in keyCodes)
        {
            File.WriteAllText(settings, $"menu_key=0x{code:X2}\n");
            Check(TrainerMenuKey.Effective(root) == (name is "F5" or "F8" ? "F4" : name), $"host virtual key 0x{code:X2} respects engine reservations");
            if (name is "F5" or "F8")
            {
                try { TrainerMenuKey.Set(root, name); throw new Exception("a game shortcut was accepted"); }
                catch (InvalidDataException) { }
                Check(File.ReadAllText(settings) == $"menu_key=0x{code:X2}\n", $"rejecting {name} preserves the old setting");
                continue;
            }
            TrainerMenuKey.Set(root, name);
            Check(File.ReadAllText(settings) == $"menu_key={name}\n", $"the launcher stores {name} as a named host binding");
        }
        File.WriteAllText(settings, "menu_key=F6\nclean_key=F5\nghost_key=F4\nnoclip_key=F12\nfirst_person_key=F11\n");
        Check(TrainerMenuKey.Effective(root) == "F3", "the first free spare skips F5 through F10 and explicitly assigned F4/F12/F11");
        File.WriteAllText(settings, "# keep my settings\nlanguage=en-US\nmenu_key=auto\nclean_key=F5\nghost_key=Home\n");
        Check(TrainerMenuKey.Effective(root) == "F4", "a claimed automatic menu key uses Kerosene's first spare");
        try { TrainerMenuKey.Set(root, "Home"); throw new Exception("a conflicting hotkey was accepted"); } catch (IOException) { }
        File.WriteAllText(settings, File.ReadAllText(settings).Replace("menu_key=auto", "menu_key=0x23"));
        Check(TrainerMenuKey.Effective(root) == "End", "a custom numeric key reads as its actual keyboard name");
        TrainerMenuKey.Set(root, "End");
        Check(File.ReadAllText(settings) == "# keep my settings\nlanguage=en-US\nmenu_key=End\nclean_key=F5\nghost_key=Home\n",
            "setting the menu key preserves the rest of the trainer configuration");
        File.Delete(receipt); File.WriteAllText(addon, "user addon");
        try { Prepare(); throw new Exception("unregistered foreign addon was overwritten"); } catch (IOException) { }
        try { Install(archive); throw new Exception("repair overwrote an unregistered addon"); } catch (IOException) { }
        Check(File.ReadAllText(addon) == "user addon" && !File.Exists(Path.Combine(dir, "repair.pending")),
            "normal launch and repair preserve a conflicting addon and a healthy installation");
        File.WriteAllText(receipt, LocalFiles.Hash(addon));
        Check(StoryTrainer.Read(root).QuickTools == TrainerQuickTools.Status.Conflict, "an unknown matching digest does not confer ownership");
        try { Install([]); throw new Exception("an unknown addon was adopted"); } catch (IOException) { }
        File.Delete(addon); Prepare();
        File.WriteAllText(addon, "damaged managed addon");
        string firstDamage = LocalFiles.Hash(addon);
        Check(StoryTrainer.Read(root) is { Healthy: false, HostHealthy: true, QuickTools: TrainerQuickTools.Status.Damaged },
            "damaged quick tools are reported before pressing Play");
        try { Prepare(); throw new Exception("a damaged addon was launched"); } catch (IOException) { }
        File.Delete(cache);
        Install([]);
        string kept = Path.Combine(dir, "backups", TrainerQuickTools.FileName + "." + firstDamage + ".bak");
        Check(File.ReadAllText(kept) == "damaged managed addon" && LocalFiles.Hash(addon) == addonHash && !File.Exists(cache),
            "addon-only repair works without a package or network and saves the replaced bytes outside mods");
        var customList = Path.Combine(dir, "mods", "Kerosene", "vehicles.txt");
        var customTheme = Path.Combine(dir, "mods", "Kerosene", "themes", "midnight_gold.ini");
        var missingList = Path.Combine(dir, "mods", "Kerosene", "scenarios.txt");
        File.WriteAllText(customList, "my vehicles"); File.WriteAllText(customTheme, "my palette"); File.Delete(missingList);
        File.WriteAllText(plugin, "corrupt");
        try { _ = StartsWithTrainer(); throw new Exception("damaged active mod was launched"); } catch (IOException) { }
        StoryTrainer.SetEnabled(root, false);
        Check(!StartsWithTrainer(), "a damaged trainer can be disabled to launch normally");
        Install(archive);
        Check(File.ReadAllText(customList) == "my vehicles" && File.ReadAllText(customTheme) == "my palette" &&
            File.Exists(missingList) && File.ReadAllBytes(cache).SequenceEqual(archive),
            "full repair restores missing defaults, preserves edited lists and themes and refreshes the verified cache");
        File.WriteAllText(plugin, "corrupt again"); Install([]);
        Check(StoryTrainer.Read(root).Healthy, "a full host repair uses the verified local archive without HTTP");
        var poisoned = (byte[])archive.Clone(); poisoned[^1] ^= 1;
        File.WriteAllBytes(cache, poisoned); File.WriteAllText(plugin, "untouched");
        try { Install([]); throw new Exception("a damaged cached package was deployed"); } catch (InvalidDataException) { }
        Check(File.ReadAllText(plugin) == "untouched", "invalid cached and downloaded packages never enter the private mods directory");
        Install(archive);
        Check(StoryTrainer.Read(root) is { Healthy: true, Enabled: false } && File.ReadAllText(settings).Contains("menu_key=End")
            && LocalFiles.Hash(addon) == addonHash,
            "repair restores the components while preserving preferences and disabled state");
        File.WriteAllText(Path.Combine(dir, "package.txt"), "incomplete");
        Check(StoryTrainer.Read(root) is { HostHealthy: false, Installed: true }, "a broken package receipt is recoverable using the official host and addon receipt");
        Install([]);
        Check(StoryTrainer.Read(root).Healthy && !StoryTrainer.Enabled(root), "repair reconstructs the recognized install receipt offline without enabling the trainer");
        StoryTrainer.SetEnabled(root, true);
        var packageReceipt = Path.Combine(dir, "package.txt");
        File.Delete(packageReceipt);
        File.WriteAllText(plugin, "corrupt main plugin");
        File.WriteAllBytes(cache, poisoned);
        try { _ = StoryTrainer.Read(root); throw new Exception("unverified recovery archive treated as proof of ownership"); }
        catch (IOException) { }
        File.WriteAllBytes(cache, archive);
        Check(StoryTrainer.Read(root) is { Installed: true, Enabled: true, HostHealthy: false },
            "the pinned archive and managed addon receipt identify a trainer with damage to both its receipt and plugin");
        StoryTrainer.SetEnabled(root, false);
        Check(!StartsWithTrainer(), "a doubly damaged recognized trainer can still be disabled before launch");
        Install([]);
        Check(StoryTrainer.Read(root) is { Healthy: true, Enabled: false } && File.ReadAllText(settings).Contains("menu_key=End"),
            "offline repair restores the receipt and plugin together and preserves the shortcut and disabled state");
        var conflicting = Path.Combine(root, "mods", "ViceHook.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(conflicting)!);
        File.WriteAllText(conflicting, "existing host");
        try { StoryTrainer.SetEnabled(root, true); throw new Exception("duplicate host was enabled"); } catch (IOException) { }
        Check(!StartsWithTrainer() && File.ReadAllText(conflicting) == "existing host", "an external mod host is preserved");
        File.Delete(conflicting);
        StoryTrainer.SetEnabled(root, true);
        Check(StartsWithTrainer(), "re-enabling works offline");
        StoryTrainer.SetEnabled(root, false);
    }

    static void CommunityFrameChecks(string root, string game)
    {
        var before = Picture.Load(root);
        var picture = before with { Upscaler = "dlss", Generator = CommunityDlssg.Provider, FrameGeneration = "2x" };
        var settings = Path.Combine(root, LocalFiles.Picture);
        ProcessStartInfo Start(string card = "RTX 2080 Ti") => Game.Engine(root, game, "series-s", "mnk", card);
        const string variable = "LARP_MFG_UNLOCKER_DLL";
        string folder = CommunityDlssg.Folder(root);
        var stock = Path.Combine(root, "bin", "dlss", "nvngx_dlssg.dll");
        var stockDigest = LocalFiles.Hash(stock);
        Check(CommunityDlssg.RuntimeNotice("Streamline: DLSS Frame Generation switched \u001b[3mon\u001b[0m=true times=2 code=0")?.Contains("已接受社区插帧 2×") == true &&
            CommunityDlssg.RuntimeNotice("Streamline: slDLSSGSetOptions stepped down generated frames requested_times=6 fallback_times=3 code=0")?.Contains("降至 3×") == true &&
            CommunityDlssg.RuntimeNotice("Streamline: DLSS Frame Generation is not supported here")?.Contains("未能启用") == true,
            "runtime diagnostics identify accepted, reduced and unsupported modes");
        Check(CommunityDlssg.RuntimeNotice("Streamline: DLSS Frame Generation switched on=true times=6 code=39 result=\"warning: out of VRAM\"") is string warning &&
            warning.Contains("已接受社区插帧 6×") && warning.Contains("显存") &&
            CommunityDlssg.RuntimeNotice("Streamline: slDLSSGSetOptions stepped down generated frames requested_times=6 fallback_times=2 code=39")?.Contains("降至 2×") == true,
            "Streamline accepts both primary and reduced multipliers with the VRAM warning");
        Check(CommunityDlssg.RuntimeNotice("Streamline: DLSS Frame Generation switched on=true times=6 code=2")?.Contains("拒绝") == true &&
            CommunityDlssg.RuntimeNotice("Streamline: slDLSSGSetOptions stepped down generated frames requested_times=6 fallback_times=3 code=2")?.Contains("拒绝") == true &&
            CommunityDlssg.RuntimeNotice("Streamline: slSetD3DDevice failed: missing (2); frame generation through it stays off")?.Contains("未能启用") == true &&
            CommunityDlssg.RuntimeNotice("Streamline: DLSS Frame Generation switched on=false times=1 code=0") == null &&
            CommunityDlssg.RuntimeNotice("Streamline: DLSS Frame Generation switched on=true times=2") == null,
            "a refused request, inactive device and incomplete message never report success");
        Check(Hardware.SupportsCommunityDlssFg("RTX 3060Ti") && Hardware.SupportsCommunityDlssFg("GeForce RTX 3050 Laptop GPU") &&
            !Hardware.SupportsCommunityDlssFg("NVIDIA RTX 2000 Ada") && !Hardware.SupportsCommunityDlssFg("RTX 4070") &&
            !Hardware.SupportsCommunityDlssFg("GTX 1660"), "community hardware selection includes consumer Turing/Ampere");
        Check(!Start().Environment.ContainsKey(variable) && !Directory.Exists(folder), "existing installations do not activate or deploy the community provider");
        foreach (string invalid in new[] { "6", "1x", "2x|" + CommunityDlssg.Provider })
        {
            LocalFiles.Text(settings, $"[picture]\nupscaler=dlss\nframe_generator=dlss\nframe_generation={invalid}\n");
            var env = Start("GeForce RTX 5080").Environment;
            Check(Picture.Load(root).FrameGeneration == "default" && !env.ContainsKey("LARP_FRAME_GENERATION") &&
                env["LARP_FG_BACKEND"] == "ngx" && !env.ContainsKey(variable),
                $"an invalid settings.ini value never forces native frame generation through the CLI: {invalid}");
        }
        LocalFiles.Text(settings, $"[picture]\nupscaler=dlss\nframe_generator={CommunityDlssg.Provider}\nframe_generation=2x\n");
        Picture.Load(root).Store(root);
        Check(!CommunityDlssg.Selected(root) && !Start().Environment.ContainsKey(variable),
            "an unknown frame generator in the game file cannot opt into the manager's private community provider");
        picture.Store(root);
        var originalSettings = File.ReadAllText(settings);
        File.AppendAllText(settings, "\n[custom]\nresolution = 4K\nupscaler = DLSS\nframe_generator = 1\n" +
            "frame_generation = 2\nframe_generation = invalid\nFRAME_GENERATION = off\nupscaler_mode = 0.58\n");
        var custom = Picture.Load(root);
        Check(custom is {Resolution:"3840x2160",Upscaler:"dlss",Generator:CommunityDlssg.Provider,FrameGeneration:"3x",Quality:"balanced"} &&
            Start().Environment.ContainsKey(variable) && Start("RTX 4080").Environment["LARP_FRAME_GENERATION"]=="2x" &&
            !Start("RTX 5090").Environment.ContainsKey(variable),
            "LARP file numbers count generated frames, independent of the native multiplier override");
        Check(custom.ForPlatform(GpuPlatform.Amd) is {Upscaler:"fsr",Generator:"fsr",FrameGeneration:"2x",Reflex:"off"},
            "Radeon converts custom DLSS aliases when switching from a community profile");
        Check((custom with { Generator = "fsr" }).ForPlatform(GpuPlatform.Amd).FrameGeneration == "2x" &&
            (custom with { Generator = "fsr", FrameGeneration = "off" }).ForPlatform(GpuPlatform.Amd).FrameGeneration == "off",
            "the FSR launcher choice reflects the engine's single generated frame and preserves disabled mode");
        File.WriteAllText(settings, originalSettings);
        Directory.CreateDirectory(folder);
        string interrupted = Path.Combine(folder, $"oneclick-package.txt.lm-{Guid.NewGuid():N}.tmp");
        File.WriteAllText(interrupted, CommunityDlssg.Version[..2]);
        string unrelated = Path.Combine(folder, "keep.txt");
        File.WriteAllText(unrelated, "mine");
        try { CommunityDlssg.PrepareForLaunch(root, Start()); throw new Exception("Claimed another plugin directory"); }
        catch (IOException) { }
        Check(File.ReadAllText(unrelated) == "mine" && File.Exists(interrupted) && !File.Exists(Path.Combine(folder, "oneclick-package.txt")),
            "first deployment leaves a foreign directory and interrupted receipt intact");
        File.Delete(unrelated);
        File.WriteAllText(interrupted, "mine");
        try { CommunityDlssg.PrepareForLaunch(root, Start()); throw new Exception("Removed an unrelated lookalike"); }
        catch (IOException) { }
        Check(File.ReadAllText(interrupted) == "mine" && !File.Exists(Path.Combine(folder, "oneclick-package.txt")),
            "a matching temporary filename with foreign content is preserved");
        File.WriteAllText(interrupted, CommunityDlssg.Version[..2]);
        CommunityDlssg.PrepareForLaunch(root, Start());
        Check(File.ReadAllText(Path.Combine(folder, "oneclick-package.txt")) == CommunityDlssg.Version && !File.Exists(interrupted),
            "first deployment resumes from an interrupted receipt");
        foreach (var mode in CommunityDlssg.Modes)
        {
            (picture with {FrameGeneration = mode}).Store(root);
            var start = Start();
            CommunityDlssg.PrepareForLaunch(root, start);
            Check(Picture.Load(root) == (picture with {FrameGeneration = mode}) &&
                IniFile.Read(settings,"picture")["frame_generator"] == "dlss" &&
                start.Environment["LARP_FG_BACKEND"] == "streamline" && start.Environment[variable] == Path.Combine(folder, "winmm.dll") &&
                start.Environment["LARP_STREAMLINE_DIR"] == Path.Combine(folder, "streamline") && !start.Environment.ContainsKey("LARP_STREAMLINE_VERIFY") &&
                IniFile.Read(Path.Combine(folder,"dlssg_sm86.ini"),"FrameGeneration")["MaxGeneratedFrames"] == (mode[0]-'1').ToString(),
                $"community {mode} survives reopen and configures matching generated-frame count using verified Streamline");
        }
        var backend = Path.Combine(folder, "dlssg_sm86", "backend", "sm86_backend.dll");
        var expected = LocalFiles.Hash(backend);
        var pluginConfig = Path.Combine(folder, "dlssg_sm86.ini");
        File.WriteAllText(pluginConfig, "; local tuning\r\n[Logging]\r\nLevel = 0\r\n[DLSSG]\r\nPreset = B\r\n[Extra]\r\nUserOption = 7\r\n" +
            "[FrameGeneration]\r\nEngine = FSR\r\nMaxGeneratedFrames = 4 ; multiplier\r\n[SuperResolution]\r\nMode = On\r\n");
        File.WriteAllText(backend, "damaged");
        CommunityDlssg.PrepareForLaunch(root, Start("RTX 3070 Ti"));
        var configText = File.ReadAllText(pluginConfig);
        Check(configText.Contains("; local tuning\r\n") && configText.Contains("5 ; multiplier") &&
            IniFile.Read(pluginConfig, "FrameGeneration")["Engine"] == "DLSS" && IniFile.Read(pluginConfig, "SuperResolution")["Mode"] == "Off" &&
            IniFile.Read(pluginConfig, "General")["Enabled"] == "1" && IniFile.Read(pluginConfig, "DLSSG")["Optimized"] == "1" &&
            IniFile.Read(pluginConfig, "DLSSG")["Preset"] == "B" && IniFile.Read(pluginConfig, "Logging")["Level"] == "0" &&
            IniFile.Read(pluginConfig, "Extra")["UserOption"] == "7", "repair and multiplier changes preserve local plugin tuning and comments");
        var lastWrite = File.GetLastWriteTimeUtc(pluginConfig);
        CommunityDlssg.PrepareForLaunch(root, Start());
        Check(File.ReadAllText(pluginConfig) == configText && File.GetLastWriteTimeUtc(pluginConfig) == lastWrite,
            "launching again does not rewrite a matching configuration");
        Check(LocalFiles.Hash(backend) == expected && LocalFiles.Hash(stock) == stockDigest &&
            !File.Exists(Path.Combine(root, "bin", "winmm.dll")), "offline repair is confined to the manager's private plugin folder");
        (picture with { Upscaler = "fsr" }).Store(root);
        Check(Start("RTX 3060 Ti").Environment.ContainsKey(variable) && IniFile.Read(settings, "picture")["upscaler"] == "fsr",
            "FSR super resolution can be selected independently of the community frame generator");
        try { (picture with { Upscaler = "off" }).Store(root); throw new Exception("Enabled community FG without an upscaler"); }
        catch (InvalidOperationException) { }
        Check(IniFile.Read(settings, "picture")["upscaler"] == "fsr", "an invalid community setting preserves the saved configuration");
        (picture with {FrameGeneration="6x"}).Store(root);
        foreach (var (model, limit) in new[] {("RTX 4050 Laptop GPU",2), ("RTX4090D",2), ("RTX 5070 Ti",6), ("RTX 5090 D",6)})
        {
            var info=Start(model);
            Check(info.Environment["LARP_FRAME_GENERATOR"]=="dlss" && info.Environment["LARP_FG_BACKEND"]=="ngx" &&
                info.Environment["LARP_MFG_UNLOCKER"]=="0" && !info.Environment.ContainsKey(variable) &&
                !info.Environment.ContainsKey("LARP_STREAMLINE_DIR") &&
                (info.Environment.TryGetValue("LARP_FRAME_GENERATION",out var cap) ? cap : Picture.Load(root).FrameGeneration)==$"{limit}x",
                model+" launches a stale community profile through native NGX only");
        }
        Check(Hardware.NativeDlssMode("off",2)=="off" && Hardware.NativeDlssMode("0",6)=="off" &&
            Hardware.NativeDlssMode("default",6)=="default" && Hardware.NativeDlssMode("3",2)=="2x" &&
            Hardware.NativeDlssMode("4",6)=="4x" && Hardware.NativeDlssMode("invalid",2)=="off",
            "native routing preserves off and default, handles numeric legacy multipliers and disables unknown values");
        picture.Store(root);
        try { (picture with { Generator = "fsr" }).Store(root,saveLanguage:()=>throw new IOException("test")); }
        catch (IOException) { }
        Check(Picture.Load(root).Generator == CommunityDlssg.Provider && Start().Environment.ContainsKey(variable),
            "a failed settings transaction restores both native and manager provider settings");
        foreach (var (mode, generator) in new[] { ("off", CommunityDlssg.Provider), ("2x", "fsr"), ("default", CommunityDlssg.Provider), ("2x", "dlss") })
        {
            (picture with {FrameGeneration = mode, Generator = generator}).Store(root);
            Check(!Start().Environment.ContainsKey(variable) && !Start().Environment.ContainsKey("LARP_STREAMLINE_DIR"),
                $"switching to {mode}/{generator} leaves the community runtime inactive");
        }
        before.Store(root);
    }

    static void HudRateChecks()
    {
        static Viewbox Panel(string label) => HardwareHud.CreatePanel(new TextBlock { Text = label, FontSize = 14 });
        const string longName = "GPU 1 · GeForce RTX 5090 Laptop GPU (Laptop Display)";
        var shortPanel = Panel("GeForce RTX 2080 Ti");
        var longPanel = Panel(longName);
        var unrestricted = new Size(double.PositiveInfinity, double.PositiveInfinity);
        shortPanel.Measure(unrestricted);
        longPanel.Measure(unrestricted);
        Check(longPanel.DesiredSize.Width == 246 && longPanel.DesiredSize.Height > shortPanel.DesiredSize.Height,
            "long graphics adapter names wrap instead of being clipped inside the HUD");
        var panel = Panel($"基础帧率  55 FPS   18.2 ms\n{longName}\nGPU  75 W   40 °C   99%\n显存  2.3 / 22.0 GiB");
        foreach (uint dpi in new uint[] { 96, 120, 144, 192, 240 })
        {
            int margin = HardwareHud.FitPanel(panel, 323, 192, dpi);
            panel.Measure(unrestricted);
            double scale = dpi / 96.0;
            Check(margin == 12 * scale && panel.DesiredSize.Width * scale + 2 * margin <= 323.01 &&
                panel.DesiredSize.Height * scale is > 40 and <= 96.01,
                $"HUD fits a narrow client with navigation and map space at {dpi} DPI");
        }
        HardwareHud.FitPanel(panel, 3840, 2160, 144);
        panel.Measure(unrestricted);
        Check(panel.DesiredSize.Width == 246, "HUD returns to its normal width after the game window grows");

        var game = new Window { Title = "Americas" };
        var auxiliary = new Window { Title = " | LarpCity v1.3.0 22 fps 45.2 ms/frame 6300 draws/frame" };
        nint main = new WindowInteropHelper(game).EnsureHandle();
        nint other = new WindowInteropHelper(auxiliary).EnsureHandle();
        nint source = 0;
        int pid = Environment.ProcessId;
        try
        {
            Check(HardwareHud.ReadFrameRate(main, pid, ref source) == "基础帧率  22 FPS   45.2 ms" && source == other,
                "hardware HUD reads the base rate from a second LARP window belonging to the game");
            auxiliary.Title = " | LarpCity v1.3.0 25 fps 40,0 ms/frame 6400 draws/frame";
            Check(HardwareHud.ReadFrameRate(main, pid, ref source)?.Contains("40,0 ms") == true && source == other,
                "hardware HUD refreshes the cached caption including a decimal comma");
            foreach (string engine in new[] { "VODKA ", "Vodka Reborn ", "larp ", "Clancy v3.1.14 ", "" })
            {
                auxiliary.Title = new string('A', 500) + $" | {engine}40 fps 25.0 ms/frame 6100 draws/frame";
                Check(HardwareHud.ReadFrameRate(main, pid, ref source)?.Contains("40 FPS") == true && source == other,
                    $"the HUD accepts a long auxiliary engine caption with a draw count ({engine.Trim()})");
            }
            game.Title = "Americas | LarpCity v1.3.0 30 fps 33.3 ms/frame 6200 draws/frame";
            Check(HardwareHud.ReadFrameRate(main, pid, ref source)?.Contains("30 FPS") == true && source == main,
                "the real game window wins when it provides frame timing");
            Check(HardwareHud.ReadFrameRate(main, int.MaxValue, ref source) == null && source == 0,
                "a previous caption from another process cannot supply FPS");
            game.Title = "Americas";
            auxiliary.Title = "Unrelated statistics | 90 fps 11.1 ms/frame";
            Check(HardwareHud.ReadFrameRate(main, pid, ref source) == null,
                "the HUD ignores unrelated auxiliary captions");
        }
        finally { auxiliary.Close(); game.Close(); }
    }

    // Accept original upstream FULL ZIPs without requiring them to be bundled in the launcher.
    internal static void TrainerBuilds(string home, string folder)
    {
        foreach (var version in new[] { "v1.4.1", "v1.4.2" })
        foreach (var platform in new[] { GpuPlatform.Nvidia, GpuPlatform.Amd })
        {
            var tag = ReleaseInfo.PlatformTag(version, platform);
            var suffix = platform == GpuPlatform.Amd ? "amd-windows-amd" : "windows";
            using var archive = ZipFile.OpenRead(Path.Combine(folder, $"larp-{version}-{suffix}-FULL.zip"));
            var root = Path.Combine(home, tag);
            var bin = Directory.CreateDirectory(Path.Combine(root,"bin")).FullName;
            var exe = Path.Combine(bin,"larp.exe");
            var header = Path.Combine(root,"BUILD.txt");
            archive.GetEntry("Larp/bin/larp.exe")!.ExtractToFile(exe);
            archive.GetEntry("Larp/BUILD.txt")!.ExtractToFile(header);
            Check(LocalFiles.VersionAt(root)==tag && StoryTrainer.Supports(tag), $"{tag} official build detected");
            StoryTrainer.Install(root,Progress,Token).GetAwaiter().GetResult();
            ProcessStartInfo Launch()
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute=false };
                StoryTrainer.ConfigureLaunch(root,start);
                return start;
            }
            var mods = Path.Combine(bin,"mods");
            var settings = Path.Combine(StoryTrainer.Folder(root),"mods","Kerosene","settings.ini");
            var original = LocalFiles.Hash(settings);
            using (var session = StoryTrainer.PrepareForLaunch(root,Launch()))
                Check(session!=null && new[]{"ViceHook.dll","Kerosene.asi",TrainerQuickTools.FileName}
                    .All(name=>File.Exists(Path.Combine(mods,name))), $"{tag} exposes the host, trainer and addon");
            Check(!Directory.Exists(mods) && LocalFiles.Hash(settings)==original, $"{tag} removes only the temporary link");
            StoryTrainer.SetEnabled(root,false);
            Check(!Launch().Environment.ContainsKey(StoryTrainer.LaunchVariable), $"{tag} honors disabled state");
            StoryTrainer.SetEnabled(root,true);
            var other = version=="v1.4.1" ? "v1.4.2" : "v1.4.1";
            LocalFiles.Text(header, File.ReadAllText(header).Replace(version,other));
            Check(LocalFiles.VersionAt(root)==ReleaseInfo.PlatformTag(other,platform), $"{tag} alternate header parsed");
            try { Launch(); throw new Exception("Accepted mismatched LARP binary"); }
            catch (IOException ex) when (ex.Message.Contains("主程序与官方文件不一致")) { }
            Check(!Directory.Exists(mods) && StoryTrainer.Enabled(root) && LocalFiles.Hash(settings)==original,
                $"{tag} rejects a mismatched executable without losing settings");
        }
    }

    static void StableTrainer(Installer installer, string game, ReleaseInfo stable, string zip)
    {
        string root = installer.Root;
        var platform = stable.Platform;
        string engine = Path.Combine(root,"bin","larp.exe");
        string build = Path.Combine(root,"BUILD.txt");
        string marker = Path.Combine(root,"cache","runtime-check.txt");
        var preview = platform == GpuPlatform.Nvidia ? "v1.5-rc.1" : "v1.5-amd-rc.1";
        var previous = ReleaseInfo.PlatformTag("v1.3.1", platform);
        var rc = ReleaseInfo.PlatformTag("v1.4-rc.4", platform);
        Check(new[] { "v1.4.1", "v1.4.2" }.All(tag=>StoryTrainer.Supports(ReleaseInfo.PlatformTag(tag,platform))) &&
            !StoryTrainer.Supports(ReleaseInfo.PlatformTag("v1.4.99", platform)),
            $"{platform} accepts verified 1.4 patches only");
        Check(StoryTrainer.Supports(previous) && !StoryTrainer.Supports(rc) &&
            stable.SeparateCache(previous) && stable.SeparateCache(rc) && !stable.SeparateCache(stable.BuildTag),
            $"{platform} preserves trainer support on rollback and isolates incompatible 1.3.1 and 1.4 RC caches");
        var original = File.ReadAllBytes(build);
        LocalFiles.Text(marker, preview);
        LocalFiles.Text(Path.Combine(root,"data","progress-check"), "progress");
        var personal = new[] { "controls.ini", "options.ini", "game-dir.txt", LocalFiles.Picture, "data/progress-check" }
            .Select(name => Path.Combine(root,name)).Where(File.Exists).ToDictionary(path => path, LocalFiles.Hash);
        bool Unchanged() => personal.All(pair => LocalFiles.Hash(pair.Key)==pair.Value);
        ProcessStartInfo Launch() => Game.Engine(root,game,"series-s","mnk",platform==GpuPlatform.Amd ? "AMD Radeon" : "GeForce RTX 2080 Ti");
        bool trainer = StoryTrainer.Read(root).Healthy;
        if (trainer) StoryTrainer.SetEnabled(root,true);
        Check(stable.SeparateCache("v1.3.0") && StoryTrainer.Supports(stable.BuildTag) &&
            !StoryTrainer.Supports(preview) && !StoryTrainer.Supports("v1.3.0") &&
            LocalFiles.Hash(zip)==stable.Sha256 && Launch().FileName==engine,
            $"{platform} uses the official stable executable and keeps unknown plugins off other versions");
        // Simulate a future RC header, without shipping or downloading an RC.
        LocalFiles.Text(build, $"LarpCity {preview} - Windows {platform} (FULL)");
        Check(!Launch().Environment.ContainsKey(StoryTrainer.LaunchVariable), $"{platform} RC retains settings but skips trainer");
        void Reject(ReleaseInfo release,bool allow)
        {
            try
            {
                installer.Install(zip,release,game,Progress,Token,allowPinnedSwitch:allow).GetAwaiter().GetResult();
                throw new Exception("Unexpected downgrade");
            }
            catch(IOException ex) when(ex.Message.Contains("低于本机版本")) { }
        }
        Reject(stable,false);
        Reject(stable with { Sha256=new string('0',64) },true);
        Check(File.ReadAllText(marker)==preview && Unchanged(), $"{platform} refuses implicit and unverified downgrades");
        installer.Install(zip,stable,game,Progress,Token,allowPinnedSwitch:true).GetAwaiter().GetResult();
        Check(installer.RollbackVersion()==preview && !File.Exists(marker) && Unchanged() &&
            Launch().Environment.ContainsKey(StoryTrainer.LaunchVariable)==trainer,
            $"{platform} explicitly returning to stable restores the trainer and keeps personal files");
        if (trainer)
        {
            string binMods = Path.Combine(root,"bin","mods");
            string rootMods = Path.Combine(root,"mods");
            string mods = Path.Combine(StoryTrainer.Folder(root),"mods");
            using (var session = StoryTrainer.PrepareForLaunch(root,Launch()))
            {
                Check(session!=null && string.Equals(new DirectoryInfo(binMods).LinkTarget, mods, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(Path.Combine(binMods,"ViceHook.dll")) && File.Exists(Path.Combine(binMods,TrainerQuickTools.FileName)) &&
                    File.Exists(Path.Combine(binMods,"Kerosene","settings.ini")),
                    $"{platform} stock engine sees the verified shared host, addon and menu settings");
            }
            Check(!Directory.Exists(binMods) && StoryTrainer.Read(root).Healthy, $"{platform} closing the launch handle removes only the link");
            if (Directory.Exists(rootMods)) Directory.Delete(rootMods,false);
            string sentinel = Path.Combine(binMods,"keep.txt");
            LocalFiles.Text(sentinel,"user mods");
            using (var session = StoryTrainer.PrepareForLaunch(root,Launch()))
                Check(string.Equals(new DirectoryInfo(rootMods).LinkTarget, mods, StringComparison.OrdinalIgnoreCase), $"{platform} occupied bin/mods uses the other native slot");
            Directory.CreateDirectory(rootMods);
            try { _ = Launch(); throw new Exception("used occupied paths"); } catch(IOException) { }
            Check(File.ReadAllText(sentinel)=="user mods" && Directory.Exists(rootMods), $"{platform} both occupied paths remain intact");
            Directory.Delete(rootMods,false);
            File.Delete(sentinel); Directory.Delete(binMods,false);
            string extra = Path.Combine(mods,"extra.asi");
            LocalFiles.Text(extra,"foreign");
            try { using var session=StoryTrainer.PrepareForLaunch(root,Launch()); throw new Exception("unknown private plugin"); }
            catch(IOException) { }
            Check(!Directory.Exists(binMods) && File.Exists(extra), $"{platform} foreign plugin blocks the mount before any files change");
            File.Delete(extra);
            StoryTrainer.SetEnabled(root,false);
            using var disabled = StoryTrainer.PrepareForLaunch(root,Launch());
            Check(disabled==null && !Directory.Exists(binMods), $"{platform} disabling trainer leaves no mount");
        }
        installer.Rollback();
        Check(LocalFiles.VersionAt(root)==preview && File.ReadAllText(marker)==preview && Unchanged(),
            $"{platform} rollback restores a user's existing preview and cache without bundling it");
        File.WriteAllBytes(build,original);
    }

    internal static void Run(string home)
    {
        TrainerSettingsChecks(Path.Combine(home, "trainer-visual-settings"));
        foreach (var (w, h, hudW, hudH, margin) in new[] {
            (1280, 720, 246, 90, 12), (1920, 1080, 308, 112, 15), (951, 607, 369, 135, 18),
            (3440, 1440, 246, 90, 12), (3840, 2160, 369, 162, 18), (3840, 2160, 492, 216, 24) })
        {
            var left = HardwareHud.SideOffset(w, h, hudW, hudH, margin, true);
            var right = HardwareHud.SideOffset(w, h, hudW, hudH, margin, false);
            Check(left.X == margin && right.X + hudW == w - margin &&
                left.Y == right.Y && Math.Abs(left.Y - (h - right.Y - hudH)) <= 1 &&
                right.Y > h / 4 && right.Y + hudH < h * 3 / 4,
                $"HUD stays on either edge in the middle of the {w}x{h} client ({hudW}x{hudH} panel)");
        }
        Check(HardwareHud.SideOffset(300, 140, 295, 110, 18, false) == (3, 15),
            "a narrow window keeps the HUD inside its client");
        Presets();
        GameSettingsChecks(Path.Combine(home, "game-settings"));
        using var offline = new HttpClient(new ArchiveResponse([]));
        var service=new Releases(Path.Combine(home,"cache"), offline);
        var amd=Releases.BuiltIn(GpuPlatform.Amd);var nv=Releases.BuiltIn(GpuPlatform.Nvidia);
        Check(Releases.Packaged && amd.BuildTag=="v1.4.0-amd" && nv.BuildTag=="v1.4.0","both built-in stable catalog entries");
        using (var index = LarpRuntimeBundles.Content.Open("larp-index.json"))
            Check(JsonSerializer.Deserialize<Dictionary<string,int[][]>>(index)!.Keys.ToHashSet().SetEquals([amd.Asset,nv.Asset]) &&
                !typeof(Releases).Assembly.GetManifestResourceNames().Any(n=>n.Contains("keycaps") || n.Contains("preview") || n.Contains("compatible")),
                "payload index includes only two stable graphics variants and no legacy launch components");
        var combined=Release(nv.Tag,false,nv,amd);
        Check(Releases.SelectRelease(combined,false,GpuPlatform.Amd)?.Sha256==amd.Sha256 &&
            Releases.SelectRelease(combined,false,GpuPlatform.Nvidia)?.Sha256==nv.Sha256,"platform selection from combined upstream release");
        var pre=amd with{Tag="v1.3.1-amd-rc.1",Asset="larp-v1.3.1-amd-rc.1-windows-amd-FULL.zip",Preview=true};
        var candidate=Release(pre.Tag,true,pre);
        Check(Releases.SelectRelease(candidate,true,GpuPlatform.Amd)?.BuildTag==pre.Tag && Releases.SelectRelease(candidate,true,GpuPlatform.Nvidia)==null &&
            Releases.SelectRelease(candidate,false,GpuPlatform.Amd)==null && !ReleaseInfo.Matches(nv.Tag,amd.Asset,GpuPlatform.Nvidia) &&
            !ReleaseInfo.Matches(nv.Tag,"larp-v1.3.0-amd-windows-amd-UPDATE.zip",GpuPlatform.Amd),"AMD preview, channel and full-package filters");
        LocalFiles.Save(Path.Combine(home,"cache","stable.json"),nv);
        Check(service.Cached("stable",GpuPlatform.Nvidia)?.Sha256==nv.Sha256 && service.Cached("stable",GpuPlatform.Amd)==null,"old NVIDIA cache remains platform-specific");
        Check(ReleaseInfo.CompareVersions(amd.BuildTag,nv.BuildTag)==0 && !amd.SeparateCache(amd.BuildTag),"vendor tags compare correctly for repair");
        string a=service.Package(amd,Progress,Token).GetAwaiter().GetResult();
        string n=service.Package(nv,Progress,Token).GetAwaiter().GetResult();
        Check(LocalFiles.Hash(a)==amd.Sha256 && LocalFiles.Hash(n)==nv.Sha256,"both original ZIPs materialize offline and match upstream SHA-256");
        File.WriteAllText(a,"incomplete");
        Check(LocalFiles.Hash(service.Package(amd,Progress,Token).GetAwaiter().GetResult())==amd.Sha256,"damaged download cache repaired from embedded payload");
        var root=Path.Combine(home,"runtime");var game=Directory.CreateDirectory(Path.Combine(home,"fixture-game")).FullName;
        File.WriteAllText(Path.Combine(game,LocalFiles.GameExe),"fixture");
        var installer=new Installer(root);
        installer.Install(a,amd,game,Progress,Token).GetAwaiter().GetResult();
        string controls = Path.Combine(root, "controls.ini"), example = Path.Combine(root, "controls.example.ini");
        Check(File.ReadAllBytes(controls).SequenceEqual(File.ReadAllBytes(example)) &&
            File.ReadAllText(example).Contains("手柄 X"), "published example documents the actual launcher layout and headlight button");
        string customControls = File.ReadAllText(controls).Replace("move_right = D", "move_right = NUM6, P");
        File.WriteAllText(controls, customControls);
        string provider=Path.Combine(root,"bin","fsr","amd_fidelityfx_loader_dx12.dll");
        File.Delete(provider);
        Check(installer.MissingRuntimeFiles(),"missing deployed AMD provider requires repair despite an intact version tag and executable");
        try { Game.Engine(root,game,"series-s","mnk","AMD Radeon"); throw new Exception("Incomplete runtime could launch"); }
        catch(IOException) { Check(true,"game launch rejects incomplete managed runtime"); }
        installer.Install(a,amd,game,Progress,Token).GetAwaiter().GetResult();
        Check(!installer.MissingRuntimeFiles() && File.ReadAllText(controls)==customControls,"verified repair restores missing provider and retains custom keys");
        string engine=Path.Combine(root,"bin","larp.exe");
        var engineHash=LocalFiles.Hash(engine);
        Check(LocalFiles.VersionAt(root)==amd.BuildTag && engineHash=="fe2c34f72ec3fd503a39defac9cd96c9c8e68bc5a7f9c625356881ec7d8a8c10","deployed AMD runtime matches official build");
        var settings=Path.Combine(root,"options.ini");File.AppendAllText(settings,"\nfsr_fg_version = 3.1\n");
        var launch=Game.Engine(root,game,"series-s","mnk","AMD Radeon");
        Check(launch.Environment["LARP_FSR_FG_VERSION"]=="3.1" && !launch.Environment.ContainsKey("LARP_DLSS_PRESET") &&
            launch.Environment["LARP_MOUSE_CAMERA"]=="direct" && launch.Environment["LARP_PROMPTS"]=="auto" && launch.Environment["LARP_CONTROLS"]=="auto" &&
            launch.FileName==engine,"AMD keyboard prompts, native launch arguments and FSR version");
        TrainerChecks(root, game);
        StableTrainer(installer, game, amd, a);
        LocalFiles.Text(Path.Combine(root,"cache","before.txt"),"AMD cache");
        LocalFiles.Text(Path.Combine(root,"data","user-file"),"user data");
        installer.Install(n,nv,game,Progress,Token).GetAwaiter().GetResult();
        Check(File.ReadAllText(controls) == customControls && File.ReadAllText(example).Contains("move_right = D"),
            "switching GPU updates the example and preserves customized inputs");
        Check(installer.RollbackVersion()==amd.BuildTag && LocalFiles.VersionAt(root)==nv.BuildTag &&
            !File.Exists(Path.Combine(root,"cache","before.txt")) && LocalFiles.Hash(engine)=="5dc49bd563150bbe888fc5e08e84b9439b739bd7183afa852c890738f92b0508","switch to original NVIDIA runtime with separate shader cache");
        Check(Game.Engine(root,game,"series-s","mnk","NVIDIA GeForce RTX 2080 Ti").Environment["LARP_DLSS_PRESET"]=="K","existing RTX 20 settings retained");
        CommunityFrameChecks(root, game);
        var picture=Picture.Load(root);
        foreach(var invalid in new[]{"0","-1","59","60.5","061","1001","uncap","100\n120"})
            Check(!FrameRates.Valid(invalid),"reject unsupported frame rate "+invalid.Replace("\n","/"));
        foreach(var hz in new[]{"61","120","144","173","240","1000"})
        {
            (picture with {Fps=hz}).Store(root);
            var high=Game.Engine(root,game,"series-s","mnk","RTX 2080 Ti");
            Check(Picture.Load(root).Fps==hz && high.Environment["LARP_FRAME_RATE"]==hz && high.FileName==engine &&
                IniFile.Read(Path.Combine(root,"options.ini"),"")["frame_rate"]=="60","high-rate round trip, NVIDIA clock and compatible stock scripts at "+hz);
        }
        var highPath=Game.Engine(root,game,"series-s","mnk","RTX 2080 Ti").FileName;
        Check(highPath==engine && !Directory.Exists(Path.Combine(root,".larp-manager-high-fps")),
            "high-refresh uses the original NVIDIA binary without staging a second engine");
        try { (picture with {Fps="40"}).Store(root,saveLanguage:()=>throw new IOException("test")); }
        catch(IOException) { }
        Check(Picture.Load(root).Fps=="1000","frame cap rolls back if another settings write fails");
        (picture with {Fps="40"}).Store(root);
        var low=Game.Engine(root,game,"series-x","mnk","RTX 2080 Ti");
        var auto=Game.Engine(root,game,"series-x","auto","RTX 2080 Ti");
        Check(Picture.Load(root).Fps=="40" && low.FileName==highPath && low.Environment["LARP_FRAME_RATE"]=="40" &&
            IniFile.Read(Path.Combine(root,"options.ini"),"")["frame_rate"]=="40","keyboard prompts also reach the low-rate engine, with the stock .cmd cap");
        Check(auto.FileName==highPath && auto.Environment["LARP_PROMPTS"]=="auto" && auto.Environment["LARP_CONTROLS"]=="auto",
            "automatic controller detection retains its native prompt style");
        foreach (string input in new[] { "mnk", "auto", "pad" })
        foreach (string style in new[] { "auto", "keys", "xbox", "playstation" })
        {
            var env = Game.Engine(root, game, "series-s", input, "RTX 2080 Ti", prompts:style).Environment;
            string expected = input == "pad" && style != "playstation" ? "xbox" : style;
            Check(env["LARP_PROMPTS"] == expected && env["LARP_CONTROLS"] == (input == "mnk" && style == "auto" ? "auto" : input)
                && env.ContainsKey("LARP_MOUSE_CAMERA") == (input == "mnk"),
                $"LARP {input} / {style} uses {expected} with matching controls");
        }
        StableTrainer(installer, game, nv, n);
        installer.Rollback();
        Check(LocalFiles.Hash(engine)==engineHash && File.Exists(Path.Combine(root,"cache","before.txt")) &&
            File.ReadAllText(Path.Combine(root,"data","user-file"))=="user data","rollback restores Radeon runtime/cache and keeps user data");
        if (StoryTrainer.Read(root).Healthy)
        {
            StoryTrainer.SetEnabled(root,true);
            File.AppendAllText(engine,"fixture");
            try { _=Game.Engine(root,game,"series-s","auto","AMD Radeon"); throw new Exception("unknown engine accepted"); }
            catch(IOException) { }
            StoryTrainer.SetEnabled(root,false);
            Check(Game.Engine(root,game,"series-s","auto","AMD Radeon").FileName==engine,
                "unverified engine cannot run the managed trainer but works with it disabled");
        }
        var cards=GraphicsAdapters.Detect();
        Console.WriteLine("Host DXGI: "+string.Join(", ",cards.Select(c=>c.Name)));
        using(var sensors=new HardwareSensors(GpuPlatform.Amd))Check(sensors.Read().Length>0,"Radeon monitoring degrades gracefully when a driver or metric is missing");
        using(var sensors=new HardwareSensors(GpuPlatform.Nvidia))Check(sensors.Read().Length>0,"NVIDIA monitoring still produces output");
        Ui(home,game,service);
    }
}
