using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LarpManager;

internal static partial class VodkaChecks
{
    sealed class TrainerArchive(byte[] data) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
    }

    static void Parity(string home, string game, Application app)
    {
        Directory.CreateDirectory(home);
        var fake = new Source { Tag = "v0.7.1" };
        using var http = new HttpClient(fake);
        var service = new Releases(home, http);
        string shared = Path.Combine(home, "Larp"), root = Path.Combine(home, "Vodka");
        var runtime = new VodkaRuntime(root, service.Feed);
        var offer = runtime.Latest(default).GetAwaiter().GetResult();
        var quiet = new Quiet();
        var archive = Path.Combine(home, "local.zip");
        File.WriteAllBytes(archive, [1]);
        Reject(() => runtime.Install(offer, shared, game, Old, quiet, default, archive).GetAwaiter().GetResult(),
            "VODKA refuses unofficial local bytes before running dependency setup");
        File.WriteAllBytes(archive, fake.Zip);
        int before = fake.Requests;
        runtime.Install(offer, shared, game, Old, quiet, default, archive).GetAwaiter().GetResult();
        var first = runtime.Installed()!;
        Check(fake.Requests == before && runtime.Ready(first), "verified local VODKA ZIP works without fetching release");
        SharedSaves.Connect(shared, runtime, game, default);
        Check(SharedSaves.HasStore(shared) && !LocalFiles.HasInstallation(shared), "standalone VODKA has a shared progress root without a LARP installation");

        var launch = runtime.Command(first, game, "series-s", "3440x1440", "community2", Old, "mnk", "detailed", "144", "2500");
        var env = launch.Environment;
        Check(env["LARP_MNK"] == "1" && env["LARP_PROMPTS"] == "auto" && env["LARP_PERF_OVERLAY"] == "medium" &&
            env["LARP_FRAME_RATE"] == "144" && env["LARP_RESOLUTION"] == "3440x1440" &&
            launch.ArgumentList.TakeLast(2).SequenceEqual(new[] { "--stream-budget", "2500" }), "keyboard, detailed HUD, rate, ultrawide and stream budget reach VODKA");
        var pad = runtime.Command(first, game, "series-x", "auto", "off", Old, "pad", "mini").Environment;
        Check(pad["LARP_MNK"] == "0" && pad["LARP_PROMPTS"] == "xbox" && pad["LARP_PERF_OVERLAY"] == "mini" &&
            !pad.ContainsKey("LARP_FRAME_RATE"), "gamepad-only launch disables keyboard translation and respects the title frame rate");
        foreach (string input in new[] { "mnk", "auto", "pad" })
        foreach (string style in new[] { "auto", "keys", "xbox", "playstation" })
        {
            var mapping = runtime.Command(first, game, "series-x", "auto", "off", Old, input, prompts: style).Environment;
            string expected = input == "pad" && style != "playstation" ? "xbox" : style;
            Check(mapping["LARP_PROMPTS"] == expected && mapping["LARP_MNK"] == (input == "pad" ? "0" : "1") &&
                mapping["LARP_HIDE_PAD_CURSOR"] == "1",
                $"VODKA {input} / {style} uses {expected} without changing input");
        }
        var auto = runtime.Command(first, game, "series-x", "auto", "off", Old, "auto", "hardware").Environment;
        Check(auto["LARP_MNK"] == "1" && auto["LARP_PROMPTS"] == "auto" && auto["LARP_PERF_OVERLAY"] == "off",
            "automatic input stays available with hardware-only HUD");
        Reject(() => runtime.Command(first, game, "series-s", "auto", "off", Old, "invalid"), "invalid VODKA control mode rejected");
        Reject(() => runtime.Command(first, game, "series-s", "auto", "off", Old, fps:"1001"), "excessive frame limit rejected");
        Reject(() => runtime.Command(first, game, "series-s", "auto", "off", Old, budget:"0"), "invalid stream budget rejected");
        var amd = runtime.Command(first, game, "series-s", "auto", "fsr2", Radeon).Environment;
        Check(amd["LARP_UPSCALER"] == "fsr" && amd["LARP_FRAME_GENERATOR"] == "fsr" && amd["LARP_FRAME_GENERATION"] == "2x" &&
            amd["LARP_REFLEX"] == "off" && !amd.ContainsKey("LARP_DLSS_PATH") && !amd.ContainsKey("LARP_STREAMLINE_DIR") &&
            !amd.ContainsKey("LARP_MFG_UNLOCKER") && VodkaRuntime.FrameMode("community2", Radeon) == "off", "Radeon never selects NVIDIA features");
        Check(VodkaRuntime.IsRadeon(Radeon) && VodkaRuntime.Card([Radeon, Ada]) == Ada &&
            VodkaRuntime.Card([new("AMD Radeon RX 6700 XT", GpuPlatform.Amd)]) != null, "supported Radeon families and mixed-GPU routing");

        var prefs = new Preferences { Engine="vodka", InstallRoot=shared, VodkaRoot=root, GameDir=game, Input="auto", Console="series-x" };
        prefs.Store(home);
        var ini = Path.Combine(root, LocalFiles.Picture);
        var keys = Path.Combine(runtime.Data, "bindings.ini");
        LocalFiles.Text(keys, "\uFEFFEnabled=no\r\nNativeAim=0  # 视角\r\n");
        Check(VodkaProfile.InputFlags(keys, "mnk") == "\uFEFFEnabled=1\r\nNativeAim=1  # 视角\r\n",
            "direct mouse preserves the UTF-8 BOM, original line endings and comments");
        File.WriteAllBytes(keys, [.."Enabled=0\n# "u8, 0xff]);
        try { VodkaProfile.InputFlags(keys, "auto"); throw new Exception("expected invalid UTF-8"); }
        catch (InvalidDataException) { Check(File.ReadAllBytes(keys)[^1] == 0xff, "invalid VODKA keyboard encoding cannot be overwritten"); }
        using (var file = File.Create(keys)) file.SetLength(512 * 1024 + 1);
        try { VodkaProfile.InputFlags(keys, "auto"); throw new Exception("expected file size guard"); }
        catch (IOException) { Check(VodkaProfile.InputFlags(keys, "pad") == null, "oversized VODKA profiles are rejected only when needed"); }
        LocalFiles.Text(ini, "[picture]\n# personal\nframe_rate = 40\nupscaler = dlss\nupscaler_mode = quality\nfirst_person_fov = 90\n[untested]\nrt_dynamic_shadows = on\n");
        LocalFiles.Text(keys, "# keys\nenabled = off\nNativeAim=0 # saved\nMoveLeft = Z\n");
        Check(VodkaProfile.InputFlags(keys, "pad") == null && VodkaProfile.InputFlags(keys, "auto") is {} automatic &&
            automatic.Contains("enabled = 1") && automatic.Contains("NativeAim=0"), "automatic detection enables keyboard input without changing the mouse camera preference");
        GameTextLanguage.Apply(shared, "en");
        var radeon = new MainWindow(prefs, service, false, home, [Radeon]);
        Check(((Button)radeon.FindName("PlayButton")).IsEnabled && ((ComboBox)radeon.FindName("FrameGen")).Items.Count == 2 &&
            !((ComboBox)radeon.FindName("Reflex")).IsEnabled && ((ComboBox)radeon.FindName("Upscaler")).SelectedItem!.ToString()!.Contains("FSR"),
            "VODKA Radeon UI selects FSR, with NVIDIA frame generation and Reflex unavailable");
        radeon.Close();
        foreach (var (gpu, expected) in new (GraphicsCard, string[])[]
        {
            (Old, ["关闭", "FSR 2×", "社区 DLSS-G 2×", "社区 DLSS-G 3×（实验）", "社区 DLSS-G 4×（实验）"]),
            (new("GeForce RTX 3070", GpuPlatform.Nvidia), ["关闭", "FSR 2×", "社区 DLSS-G 2×", "社区 DLSS-G 3×（实验）", "社区 DLSS-G 4×（实验）"]),
            (Ada, ["关闭", "NVIDIA 官方 DLSS 2×"]),
            (Blackwell, ["关闭", "NVIDIA 官方 DLSS 2×", "NVIDIA 官方 DLSS 3×", "NVIDIA 官方 DLSS 4×"]),
            (Radeon, ["关闭", "FSR 2×"])
        })
        {
            var cardWindow = new MainWindow(prefs, service, false, home, [gpu]);
            var list = (ComboBox)cardWindow.FindName("FrameGen");
            var labels = list.Items.Cast<object>().Select(x => x.ToString()).ToArray();
            Check(labels.SequenceEqual(expected), $"{gpu.Name} VODKA shows only supported multipliers ({string.Join(", ", labels)})");
            for (int i = 1; i < list.Items.Count; i++)
            {
                list.SelectedIndex = i;
                var up = (ComboBox)cardWindow.FindName("Upscaler");
                var latency = (ComboBox)cardWindow.FindName("Reflex");
                Check(up.Items.Cast<object>().All(x => x.ToString()!.Contains("DLSS") || x.ToString()!.Contains("FSR")) &&
                    (gpu.Platform == GpuPlatform.Amd ? !latency.IsEnabled : latency.Items.Cast<object>().All(x => x.ToString()!.StartsWith("开启"))) &&
                    ((Button)cardWindow.FindName("PlayButton")).IsEnabled, $"{gpu.Name} {labels[i]} has no incompatible upscaler or Reflex options");
            }
            list.SelectedIndex = 0;
            Check(((ComboBox)cardWindow.FindName("Upscaler")).Items.Cast<object>().Any(x => x.ToString()!.Contains("自带缩放")) &&
                ((ComboBox)cardWindow.FindName("Reflex")).Items.Count == 4, $"{gpu.Name} turning off FG restores the full control list");
            cardWindow.Close();
        }
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var win = new MainWindow(prefs, service, false, home, [Old]) { ShowActivated=false, ShowInTaskbar=false };
        ComboBox Choice(string name) => (ComboBox)win.FindName(name);
        Button ButtonAt(string name) => (Button)win.FindName(name);
        void Save(MainWindow? other = null)
        {
            var window = other ?? win;
            var button = (Button)window.FindName("SaveButton");
            if (!button.IsEnabled) throw new Exception("VODKA save disabled: " + ((TextBlock)window.FindName("ReleaseNote")).Text);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var until = DateTime.UtcNow.AddSeconds(12);
            while (!button.IsEnabled && DateTime.UtcNow < until) app.Dispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
            string status = ((TextBlock)window.FindName("StatusText")).Text;
            if (!status.Contains("设置已保存")) throw new Exception("VODKA save failed: " + status);
        }
        try
        {
            win.Show();
            Check(Choice("Input").Items.Count == 3 && Choice("Input").SelectedIndex == 1 && Choice("Fps").Text == "40" &&
                ButtonAt("TrainerInstall").IsEnabled && ButtonAt("SensorButton").IsEnabled,
                "VODKA-only launch exposes input, trainer, sensors and native frame setting");
            var follow = (CheckBox)win.FindName("FollowLarpKeys");
            var guide = (CheckBox)win.FindName("VodkaGuide");
            Check(guide.Visibility==Visibility.Visible && guide.IsChecked==true && guide.Content.ToString()!.Contains("F2"),
                "VODKA keyboard guide defaults on for automatic input");
            Check(follow.Visibility == Visibility.Visible && follow.IsChecked == true && follow.IsEnabled &&
                ((TextBlock)win.FindName("KeyboardNote")).Text.Contains("LARP"), "automatic input follows LARP by default");
            Save();
            string mapped = VodkaBindings.PathFor(runtime, true);
            Check(File.ReadAllText(mapped).Contains("Y = F, E") && File.ReadAllText(mapped).Contains("NativeAim = 0") &&
                File.ReadAllText(keys).Contains("enabled = off") && File.ReadAllText(keys).Contains("MoveLeft = Z"),
                "VODKA-only install uses launcher bindings and retains independent F10 settings intact");
            bool MotionHidden() => win.FindName("GyroCard") is Border { Visibility: Visibility.Collapsed, IsEnabled: false }
                && !ButtonAt("GyroTest").IsEnabled && Choice("GyroMode").Items.Count == 0;
            if (GyroRuntime.Available)
                Check(ButtonAt("GyroTest").IsEnabled && Choice("GyroMode").Items.Count == 4, "VODKA exposes motion settings and probe");
            else
                Check(MotionHidden() && Choice("Targeting").IsEnabled && Choice("AimStrength").IsEnabled,
                    "VODKA hides motion controls and leaves aim assistance available");
            Check(Choice("ButtonPrompts").Items.Count == 4 && Choice("ButtonPrompts").SelectedIndex == 0,
                "old preferences default to automatic prompts for both engines");
            Check(((TextBlock)win.FindName("PromptNote")).Text.Contains("切回键鼠"),
                "the automatic mode explains in-game hand-off");
            var preview = (Expander)win.FindName("KeyPreview");
            preview.IsExpanded = true;
            Check(((TextBlock)win.FindName("KeyList")).Text.Contains("D + J"), "UI shows the next launch's synchronized ignition keys");
            Choice("ButtonPrompts").SelectedIndex = 1;
            if (GyroRuntime.Available)
            {
                Choice("GyroMode").SelectedIndex = 3;
                Choice("GyroHorizontal").SelectedIndex = 2;
                Choice("GyroOffset").SelectedIndex = 3;
            }
            follow.IsChecked = false;
            guide.IsChecked = false;
            Choice("EngineBox").SelectedIndex = 0;
            Check(Preferences.Load(home) is {VodkaFollowLarpKeys:true, VodkaKeyGuideEnabled:true},
                "switching engines does not commit pending VODKA keyboard options");
            Check(guide.Visibility==Visibility.Collapsed, "VODKA guide is hidden when switching to LARP");
            Check(GyroRuntime.Available ? Choice("GyroMode").SelectedIndex == 3 && Choice("GyroHorizontal").SelectedIndex == 2 : MotionHidden(),
                "switching engines preserves motion availability and edits");
            Check(follow.Visibility == Visibility.Collapsed, "LARP never shows the VODKA layout switch");
            Check(Choice("ButtonPrompts").SelectedIndex == 1 && ((TextBlock)win.FindName("PromptNote")).Text.Contains("Xbox"),
                "fixed Xbox prompts follow the engine change");
            Choice("ConsoleMode").SelectedIndex = 1;
            Choice("EngineBox").SelectedIndex = 1;
            Check(guide.IsChecked==false && follow.IsChecked==false, "both pending keyboard options return with the VODKA draft");
            Choice("PresetBox").SelectedIndex = 3;
            Choice("FrameGen").SelectedIndex = 2;
            Check(((TextBlock)win.FindName("RenderNote")).Text.Contains("社区 DLSS-G 2×") &&
                ((TextBlock)win.FindName("RenderNote")).Text.Contains("自动配置"), "VODKA shows automatic 2x setup before launch");
            Choice("Input").SelectedIndex = 0;
            Choice("MonitorMode").SelectedIndex = 1;
            Choice("MonitorSide").SelectedIndex = 1;
            Choice("Fps").Text = "144";
            Choice("TextLanguage").SelectedIndex = 1;
            Choice("EngineBox").SelectedIndex = 0;
            Check(Choice("Input").Items.Count == 3 && Choice("Input").SelectedIndex == 1 && Choice("ConsoleMode").SelectedIndex == 1,
                "VODKA changes never leak to the LARP controls");
            Choice("EngineBox").SelectedIndex = 1;
            Check(Choice("Fps").Text == "144" && Choice("Input").SelectedIndex == 0 && Choice("FrameGen").SelectedIndex == 2,
                "returning to VODKA preserves pending edits");
            Save();
            var saved = Preferences.Load(home);
            Check(saved.ButtonPrompts == "xbox", "VODKA saves fixed prompts separately from keyboard choice");
            Check(!saved.VodkaKeyGuideEnabled, "guide opt-out survives engine changes and saving");
            var expectedGyro = GyroRuntime.Available ? new GyroOptions { Mode=3, Horizontal=2, Compensation=18 } : new();
            Check(saved.Gyro == expectedGyro, "VODKA respects motion availability when saving");
            Check(!saved.VodkaFollowLarpKeys && saved.VodkaFps == "144" && saved.VodkaFrames == "community2" && saved.VodkaResolution == "2560x1440" &&
                saved.VodkaInput == "mnk" && saved.VodkaPerformanceHud == "detailed" && saved.VodkaHudOnLeft == true &&
                saved.Console == "series-x" && saved.Input == "auto", "VODKA preferences persist independently");
            Check(GameTextLanguage.Read(shared) == "zh-hans" && !File.Exists(Path.Combine(shared, LocalFiles.Picture)),
                "VODKA language uses the shared game profile without writing LARP graphics");
            Check(Program.ReadGameplay(shared) == (3,0,4) && Choice("AimStrength").IsEnabled,
                "VODKA direct mouse saves the same assisted gameplay profile");
            Check(!Choice("AimFollow").IsEnabled && !Choice("AimShot").IsEnabled,
                "native assistance remains available without installing the two additional helpers");
            var trigger = Choice("SprintTrigger");
            trigger.SelectedIndex = 1;
            Choice("EngineBox").SelectedIndex = 0;
            Check(trigger.SelectedIndex == 1 && Choice("MovementSpeed").SelectedIndex == 0,
                "VODKA shares the pending full-stick choice with LARP");
            Choice("EngineBox").SelectedIndex = 1;
            Save();
            Check(Preferences.Load(home).Gameplay == new GameplayOptions(SprintTrigger:"tilt") && Program.ReadGameplay(shared) == (3,0,4),
                "VODKA persists the same controller sprint option without changing the shared aim settings");
            var reopened = new MainWindow(Preferences.Load(home), service, false, home, [Old]);
            try
            {
                Check(((ComboBox)reopened.FindName("SprintTrigger")).Text.Contains("推满") &&
                    ((TextBlock)reopened.FindName("SprintNote")).Text.Contains("快捷工具"),
                    "VODKA restores full-stick and explains the missing tools on restart");
            }
            finally { reopened.Close(); }
            trigger.SelectedIndex = 0;
            Save();
            Check(Preferences.Load(home).Gameplay == new GameplayOptions() && Program.ReadGameplay(shared) == (3,0,4) &&
                ((TextBlock)win.FindName("SprintNote")).Text.Contains("按下左摇杆"),
                "switching VODKA back to native click leaves movement and aim intact");
            Choice("Targeting").SelectedIndex = 3;
            Check(!Choice("AimStrength").IsEnabled, "keeping the game's aim setting also keeps its strength");
            Choice("Targeting").SelectedIndex = 0;
            Check(File.ReadAllText(keys) == "# keys\nenabled = 1\nNativeAim=1 # saved\nMoveLeft = Z\n",
                "direct mouse mode restores only disabled flags, retaining custom bindings and comments");
            string rendered = File.ReadAllText(ini);
            Check(rendered.Contains("first_person_fov = 90") && rendered.Contains("# personal") &&
                VodkaProfile.Values(root)["rt_local_shadows"] == "medium", "VODKA presets write real detail fields and retain unrelated F10 settings");
            LocalFiles.Text(ini, rendered.Replace("upscaler_mode = quality", "upscaler_mode = balanced"));
            Choice("Fps").Text = "60";
            Choice("Input").SelectedIndex = 2;
            Check(!preview.IsExpanded && preview.Visibility == Visibility.Collapsed, "pad-only mode clears the keyboard preview");
            Check(guide.Visibility==Visibility.Collapsed, "no keyboard guide in controller-only mode");
            Check(!follow.IsEnabled && follow.IsChecked == false, "gamepad-only skips keyboard sync and remembers the opt-out");
            Save();
            Check(Preferences.Load(home).VodkaInput == "pad" && VodkaProfile.Load(root, Preferences.Load(home), Old) is { Fps:"60", Quality:"balanced" },
                "saving another setting merges a live F10 change and clears the high-rate override");
            var prior = File.ReadAllBytes(ini);
            var picture = VodkaProfile.Load(root, saved, Old);
            Reject(() => VodkaProfile.Store(runtime, saved, home, picture, picture with { Quality="performance" },
                new Dictionary<string,string>(), () => throw new IOException("locked profile")), "failed language write triggers VODKA rollback");
            Check(prior.SequenceEqual(File.ReadAllBytes(ini)) && Preferences.Load(home).VodkaInput == "pad", "VODKA rolls back settings and preferences together");
        }
        finally { win.Close(); SynchronizationContext.SetSynchronizationContext(context); }

        if (Releases.Packaged || Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_ZIP") != null)
        {
            using var client = !Releases.Packaged && Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_ZIP") is string pinned
                ? new HttpClient(new TrainerArchive(File.ReadAllBytes(pinned))) : null;
            StoryTrainer.Install(shared, quiet, default, client, runtime).GetAwaiter().GetResult();
            StoryTrainer.PrepareVodka(shared, runtime, first, launch);
            string mods = Path.Combine(StoryTrainer.Folder(shared), "mods");
            Check(launch.Environment["LARP_MODS_DIR"] == mods && launch.Environment[StoryTrainer.LaunchVariable] == "1" &&
                StoryTrainer.Read(shared).Healthy && TrainerMenuKey.Effective(shared) == "Home" &&
                !File.Exists(Path.Combine(runtime.BuildPath(first), "xinput1_4.dll")), "VODKA-only trainer uses its native mod directory with quick tools");
            TrainerSpawnChecks.ExerciseSettings(shared);
            var trainerIni = Path.Combine(mods, "Kerosene", "settings.ini");
            var previous = File.ReadAllBytes(trainerIni);
            File.WriteAllText(trainerIni, "menu_key=Home\nghost_key=F2\nmenu_pad=RT+LB\npad_combo_window=0\n");
            var helper = new MainWindow(new Preferences { Engine = "vodka", InstallRoot = shared, VodkaRoot = root, GameDir = game,
                VodkaInput = "mnk", VodkaKeyGuideEnabled = true }, service, false, home, [Old]);
            try
            {
                var hint = (TextBlock)helper.FindName("TrainerMenuHint");
                var padHint = (TextBlock)helper.FindName("TrainerPadHint");
                var help = (CheckBox)helper.FindName("VodkaGuide");
                Check(hint.Text.Contains("F2") && hint.Text.Contains("Home") && padHint.Text.Contains("LB + RT") &&
                    !padHint.Text.Contains("毫秒"), "VODKA identifies explicit F2 and a custom pad combo without a time limit");
                help.IsChecked = false;
                Check(!hint.Text.Contains("F2"), "turning off the guide clears the conflict notice immediately");
                help.IsChecked = true;
                ((ComboBox)helper.FindName("Input")).SelectedIndex = 2;
                Check(!hint.Text.Contains("F2") && File.ReadAllText(trainerIni).Contains("ghost_key=F2"),
                    "pad-only preview clears F2 notice and preserves the explicit action");
                var camera = (ComboBox)helper.FindName("AimFollow");
                var shot = (ComboBox)helper.FindName("AimShot");
                Check(camera.IsEnabled && shot.IsEnabled && camera.SelectedIndex == 0 && shot.SelectedIndex == 0,
                    "VODKA shows two independent opt-in assists with the trainer installed");
                camera.SelectedIndex = 1;
                shot.SelectedIndex = 2;
                var aimNote = (TextBlock)helper.FindName("AimNote");
                Check(aimNote.Text.Contains("部位不同") && aimNote.Text.Contains("补算伤害") && aimNote.Text.Contains("独立选敌"),
                    "different aim points explain independent targeting and fallback damage");
                shot.SelectedIndex = 1;
                Check(!aimNote.Text.Contains("部位不同") && aimNote.Text.Contains("独立选敌"),
                    "matching aim points still use independent targets");
                shot.SelectedIndex = 2;
                var engine = (ComboBox)helper.FindName("EngineBox");
                engine.SelectedIndex = 0;
                engine.SelectedIndex = 1;
                Check(camera.SelectedIndex == 1 && shot.SelectedIndex == 2, "switching engines retains pending shared aim choices");
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                try { Save(helper); }
                finally { SynchronizationContext.SetSynchronizationContext(context); }
                StoryTrainer.PrepareVodka(shared, runtime, first, launch);
                Check(launch.Environment[TrainerMenuKey.FollowVariable] == "chest" &&
                    TrainerMenuKey.Read(shared, true).Aim.Shot == "head" && File.ReadAllText(trainerIni).Contains("ghost_key=F2"),
                    "VODKA forwards the selected follow point without changing the shot part or shortcut");
            }
            finally { helper.Close(); File.WriteAllBytes(trainerIni, previous); }
            TrainerMenuKey.Set(shared, "End");
            StoryTrainer.SetEnabled(shared, false, runtime);
            var plain = runtime.Command(first, game, "series-s", "auto", "off", Old);
            StoryTrainer.PrepareVodka(shared, runtime, first, plain);
            Check(!plain.Environment.ContainsKey("LARP_MODS_DIR") && TrainerMenuKey.Effective(shared) == "End", "disabling trainer retains the shared shortcut");
            StoryTrainer.SetEnabled(shared, true, runtime);
            LocalFiles.Text(Path.Combine(mods,"extra.asi"), "foreign");
            Reject(() => StoryTrainer.PrepareVodka(shared, runtime, first, plain), "unknown private plugins cannot be loaded through VODKA");
            File.Delete(Path.Combine(mods, "extra.asi"));
        }
        void Upgrade(string tag)
        {
            fake.Tag = tag;
            runtime.Install(runtime.Latest(default).GetAwaiter().GetResult(), shared, game, Old, quiet, default, autoClean:false).GetAwaiter().GetResult();
        }
        var shader = Path.Combine(runtime.CacheFor(first), "shaders", "01", new string('b',62));
        var data = new byte[44]; "VSH2"u8.CopyTo(data); data[8] = 32; "DXBC"u8.CopyTo(data.AsSpan(12));
        LocalFiles.AtomicWrite(shader, f => f.Write(data));
        var v5 = Path.Combine(runtime.CacheFor(first), "shaders", "02", new string('c',62));
        var v5bytes = new byte[128];
        data.CopyTo(v5bytes, 0);
        "VSH5"u8.CopyTo(v5bytes);
        v5bytes[36] = 32;
        LocalFiles.AtomicWrite(v5, f => f.Write(v5bytes));
        var invalidV5 = v5.Replace(new string('c',62), new string('d',62));
        v5bytes[36] = 40;
        LocalFiles.AtomicWrite(invalidV5, f => f.Write(v5bytes));
        var blobs = Path.Combine(runtime.CacheFor(first), "pipelines", "blobs");
        string ManifestName(char value) => Path.Combine(blobs, $"warm-manifest-v2-{new string(value,64)}.bin");
        byte[] manifest = [.."VICMAN02"u8, ..Enumerable.Repeat((byte)0xaa, 32), ..new byte[64]];
        LocalFiles.AtomicWrite(ManifestName('a'), f => f.Write(manifest));
        LocalFiles.AtomicWrite(ManifestName('b'), f => f.Write(manifest));
        Array.Fill(manifest, (byte)0xcc, 8, 32);
        LocalFiles.AtomicWrite(ManifestName('c'), f => f.Write(manifest, 0, manifest.Length - 1));
        string custom = Path.Combine(runtime.CacheFor(first),"other.txt");
        LocalFiles.Text(custom,"keep");
        var sync = new Preferences { InstallRoot=shared, VodkaRoot=root, GameDir=game, VodkaInput="auto" };
        string syncPath = VodkaBindings.PathFor(runtime,true), original = File.ReadAllText(keys);
        VodkaBindings.Refresh(sync, runtime);
        Check(File.ReadAllText(syncPath).Contains("Y = F, E") && !File.Exists(Path.Combine(shared,"controls.ini")),
            "VODKA-only install uses embedded keys without creating LARP files");
        // Simulate installing LARP in the shared root before editing its profile.
        LocalFiles.Text(Path.Combine(shared,"bin","larp.exe"),"fixture");
        LocalFiles.Text(Path.Combine(shared,"BUILD.txt"),"v1.3.1");
        string source = Path.Combine(shared,"controls.ini");
        LocalFiles.Text(source,"profile = custom\nmove_up = U\nenter_vehicle = G, T\n");
        Upgrade("v0.7.2");
        VodkaBindings.Refresh(sync, runtime);
        Check(File.ReadAllText(syncPath).Contains("MoveUp = U") && File.ReadAllText(syncPath).Contains("Y = G, T") &&
            File.ReadAllText(keys)==original, "post-update refresh reads LARP custom keys without changing the VODKA profile");
        var second = runtime.Installed()!;
        Check(runtime.Previous(second)?.Id == first.Id && runtime.CacheFor(second) != runtime.CacheFor(first) &&
            runtime.ReviewCaches(default).Count == 0, "VODKA protects active and rollback cache");
        File.WriteAllText(source, "move_up = O\n", System.Text.Encoding.Unicode);
        runtime.Restore(quiet,default,true);
        VodkaBindings.Refresh(sync, runtime);
        Check(File.ReadAllText(syncPath).Contains("MoveUp = O"), "rollback reads updated UTF-16 controls without changing the layout path");
        Check(runtime.Installed()!.Id == first.Id && File.Exists(shader), "verified VODKA rollback restores the previous cache");
        runtime.Restore(quiet,default,true);
        Upgrade("v0.7.3");
        KeyboardParity(sync, runtime);
        GuideChecks(home);
        var candidate = runtime.ReviewCaches(default);
        Check(candidate.Count == 3 && candidate.Selection!.ContainsKey(v5) && candidate.Selection.ContainsKey(ManifestName('a')),
            "superseded VODKA caches include VSH5 and manifests whose identities match the filename");
        LocalFiles.AtomicWrite(shader, f => f.Write(data));
        Check(runtime.ReviewCaches(default, candidate).Count == 2 && File.Exists(shader) && !File.Exists(v5) && !File.Exists(ManifestName('a')),
            "only unchanged VODKA caches are cleaned after preview");
        Check(File.Exists(invalidV5) && File.Exists(ManifestName('b')) && File.Exists(ManifestName('c')),
            "mismatched DXBC length, wrong manifest identity and truncated records are preserved");
        Check(runtime.ReviewCaches(default, runtime.ReviewCaches(default)).Count == 1 && !File.Exists(shader) && File.ReadAllText(custom)=="keep",
            "VODKA cleanup preserves unrelated files and shared data");
        var current = runtime.Installed()!;
        LocalFiles.Text(Path.Combine(runtime.BuildPath(second),"vodka.exe"),"bad backup");
        Reject(() => runtime.Restore(quiet,default,true), "VODKA rejects a damaged fallback");
        Check(runtime.Installed()!.Id == current.Id, "rollback failure leaves activation unchanged");
    }
}
