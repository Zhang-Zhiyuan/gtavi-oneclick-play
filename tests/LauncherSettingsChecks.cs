using System.Text;
using System.Windows;
using System.Windows.Controls;
using LarpManager;

internal static class LauncherSettingsChecks
{
    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception("Failed: " + description);
        Console.WriteLine("PASS " + description);
    }

    static void CheckInputFiles(string root)
    {
        var file = Path.Combine(root, "controls.ini");
        var data = Path.Combine(root, "data", "7952987A", "controls.ini");
        var bin = Path.Combine(root, "bin", "controls.ini");
        void Save(string input) => Picture.Recommended.Store(root, null, null, [], input);
        Save("auto");
        Check(LarpControls.Find(root) == null, "automatic input never creates a missing keyboard profile");
        LocalFiles.Text(bin, "enabled=0\n");
        LocalFiles.Text(data, "");
        File.WriteAllText(data, "# 自定义键位\nEnabled = False # 关闭\n", Encoding.BigEndianUnicode);
        var disabled = File.ReadAllBytes(data);
        Save("pad");
        Check(disabled.SequenceEqual(File.ReadAllBytes(data)), "controller-only never rewrites a disabled keyboard");
        LocalFiles.Text(file, "");
        Save("auto");
        Check(new FileInfo(file).Length == 0 && disabled.SequenceEqual(File.ReadAllBytes(data)),
            "the empty root profile takes precedence over data and bin");
        File.Delete(file);
        Save("mnk");
        var be = Encoding.BigEndianUnicode;
        Check(File.ReadAllBytes(data).SequenceEqual(be.GetPreamble().Concat(be.GetBytes("# 自定义键位\nEnabled = 1 # 关闭\n"))) &&
            File.ReadAllText(bin) == "enabled=0\n", "direct mouse restores only the active UTF-16BE profile");
        byte[] legacy = [0xef,0xbb,0xbf, .."enabled=0  ; "u8, 0xe9, .."\r\nenabled= # blank\r\n"u8];
        File.WriteAllBytes(file, legacy);
        Save("auto");
        legacy[3 + "enabled=".Length] = (byte)'1';
        Check(legacy.SequenceEqual(File.ReadAllBytes(file)), "UTF-8 BOM, legacy bytes and trailing empty assignments are retained");
        LocalFiles.Text(file, "enabled=0\nenabled=true\n");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            Save("auto");
        Check(File.ReadAllText(file) == "enabled=0\nenabled=true\n", "a locked profile that is already enabled never needs rewriting");
        LocalFiles.Text(file, "# 自定义配置\nEnabled = off\r\n");
        var other = Path.Combine(root, "prior.ini");
        LocalFiles.Text(other, "prior");
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { Picture.Commit([(other, "updated")], null, file); throw new Exception("expected sharing violation"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Check(File.ReadAllText(other) == "prior" && File.ReadAllText(file) == "# 自定义配置\nEnabled = off\r\n" &&
                    !Directory.EnumerateFiles(root, "*.tmp").Any(), "a locked keyboard file rolls back other settings and leaves no temp files");
            }
        }
        Save("auto");
        Check(File.ReadAllText(file) == "# 自定义配置\nEnabled = 1\r\n", "UTF-8 comments before a keyboard flag preserve the byte offset");
    }

    internal static void Run(string home)
    {
        CheckInputFiles(Path.Combine(home, "input-fixture"));
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string root = Path.Combine(home, "Larp");
        string game = Path.Combine(home, "game");
        string location = Path.Combine(root, "game-dir.txt");
        string preferences = Path.Combine(home, "preferences.json");
        string controls = Path.Combine(root, "controls.ini");
        const string disabled = "# enabled=0\r\nprofile=custom\r\nenabled=1\r\nMove_Right=R\r\n Enabled = OfF ; 关闭键鼠\r\n";
        LocalFiles.Text(Path.Combine(root, "bin", "larp.exe"), "fixture");
        File.WriteAllText(controls, disabled, Encoding.Unicode);
        var beforeKeys = File.ReadAllBytes(controls);
        LocalFiles.Text(Path.Combine(root, "BUILD.txt"), "LarpCity v1.3.0 Windows NVIDIA");
        LocalFiles.Text(Path.Combine(game, LocalFiles.GameExe), "fixture");
        LocalFiles.Text(location, "previous");
        var prefs = new Preferences { InstallRoot = root, GameDir = game };
        prefs.Store(home);
        var initial = Picture.Recommended with { Fps = "60" };
        initial.Store(root);
        GameTextLanguage.Apply(root, "en");
        var service = new Releases(Path.Combine(home, "cache"));
        var window = new MainWindow(prefs, service, false, home,
            [new GraphicsCard("NVIDIA GeForce RTX 2080 Ti", GpuPlatform.Nvidia, 11UL << 30)]);
        ComboBox Choice(string name) => (ComboBox)window.FindName(name);
        void Save() => ((Button)window.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        string Status() => ((TextBlock)window.FindName("StatusText")).Text;
        try
        {
            Check(MainWindow.AspectHint("3440x1440", 3840, 2160).Contains("上下") &&
                MainWindow.AspectHint("1920x1080", 3440, 1440).Contains("左右") &&
                MainWindow.AspectHint("2560x1440", 3840, 2160) == "" &&
                MainWindow.AspectHint("auto", 3840, 2160) == "", "aspect hint identifies vertical and horizontal bars using the display ratio");
            Choice("StreamBudget").SelectedItem = Choice("StreamBudget").Items.Cast<object>().Single(item => item.ToString() == "6236 MiB");
            Check(((TextBlock)window.FindName("ConsoleNote")).Text.Contains("超过主机默认值"), "Series S reports the effective lower streaming limit");
            Choice("StreamBudget").SelectedIndex = 0;
            Choice("TextLanguage").SelectedIndex = 1;
            if (GyroRuntime.Available)
            {
                Check(Choice("GyroMode").SelectedIndex == 0 && Choice("GyroDamping").SelectedIndex == 1,
                    "gyro defaults to off with balanced filtering");
                Choice("GyroMode").SelectedIndex = 2;
                Choice("GyroGain").SelectedIndex = 3;
                ((CheckBox)window.FindName("GyroFlipY")).IsChecked = true;
            }
            else
                Check(window.FindName("GyroCard") is Border { Visibility: Visibility.Collapsed, IsEnabled: false } &&
                    Choice("GyroMode").Items.Count == 0 && Choice("Targeting").IsEnabled && Choice("AimStrength").IsEnabled,
                    "LARP hides motion controls and leaves aim assistance available");
            Choice("Input").SelectedIndex = 2;
            Check(Choice("Input").Text == "仅手柄" && ((TextBlock)window.FindName("PromptNote")).Text.Contains("Xbox"),
                "LARP gamepad mode is available with Xbox prompts");
            Check(File.ReadAllBytes(controls).SequenceEqual(beforeKeys), "input preview leaves custom controls untouched");
            Choice("ButtonPrompts").SelectedIndex = 2;
            Choice("Fps").Text = "165";
            Choice("Input").SelectedIndex = 1;
            using (File.Open(preferences, FileMode.Open, FileAccess.Read, FileShare.Read)) Save();
            Check(!Status().Contains("设置已保存") && GameTextLanguage.Read(root) == "en" &&
                Picture.Load(root) == initial && File.ReadAllText(location) == "previous" &&
                Preferences.Load(home) is { Input: "mnk", Gyro.Mode: 0, ButtonPrompts: "auto" }, "locked preferences roll back picture, directory and language together");
            using (File.Open(location, FileMode.Open, FileAccess.Read, FileShare.Read)) Save();
            Check(GameTextLanguage.Read(root) == "en" && Picture.Load(root) == initial &&
                Preferences.Load(home).Input == "mnk", "a locked game path leaves all other settings intact");
            string settings = SaveManager.Read(root).Slots.Single(s => s.Name == "SettingsProfileSettings").Files[0];
            using (File.Open(settings, FileMode.Open, FileAccess.Read, FileShare.None)) Save();
            Check(Picture.Load(root) == initial && Preferences.Load(home).Input == "mnk" &&
                File.ReadAllText(location) == "previous", "language write failure restores launch preferences and game path");
            Check(File.ReadAllBytes(controls).SequenceEqual(beforeKeys), "a failed save preserves even the original keyboard encoding");
            Save();
            Check(Status().Contains("设置已保存") && GameTextLanguage.Read(root) == "zh-hans" &&
                Picture.Load(root).Fps == "165" && Preferences.Load(home).Input == "auto" &&
                File.ReadAllText(location).Trim() == game, "retry commits all pending changes together");
            var enabledKeys = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(disabled.Replace("OfF","1")));
            Check(File.ReadAllBytes(controls).SequenceEqual(enabledKeys),
                "automatic input restores the last enabled flag without changing user controls, UTF-16 or comments");

            Check(Preferences.Load(home).ButtonPrompts == "playstation", "LARP persists PlayStation symbols across saves");
            Check(Program.ReadGameplay(root) == (3, 0, 4) && Choice("MovementSpeed").SelectedIndex == 0 &&
                Choice("Targeting").SelectedIndex == 0, "LARP saves Run, Lock-On and strength four with game language");
            var trigger = Choice("SprintTrigger");
            Check(trigger.Items.Count == 2 && trigger.SelectedIndex == 0 && trigger.Text.Contains("按下") &&
                Choice("MovementSpeed").Items.Count == 5, "native stick click is separate from movement speed");
            trigger.SelectedIndex = 1;
            Check(((TextBlock)window.FindName("SprintNote")).Text.Contains("不支持修改器"),
                "LARP warns when the selected engine cannot provide full-stick sprint");
            Save();
            Check(Preferences.Load(home).Gameplay == new GameplayOptions(SprintTrigger:"tilt") && Program.ReadGameplay(root) == (3,0,4),
                "LARP remembers controller sprint while preserving native Run and aim settings");
            var reopened = Reopen();
            try
            {
                Check(((ComboBox)reopened.FindName("SprintTrigger")).SelectedIndex == 1 &&
                    ((ComboBox)reopened.FindName("MovementSpeed")).SelectedIndex == 0,
                    "reopening LARP restores full-stick and Run separately");
            }
            finally { reopened.Close(); }
            Choice("MovementSpeed").SelectedIndex = 1;
            Check(trigger.SelectedIndex == 1, "changing movement speed keeps the selected sprint trigger");
            trigger.SelectedIndex = 0;
            Choice("Targeting").SelectedIndex = 1;
            Choice("AimStrength").SelectedIndex = 2;
            var expectedGyro = GyroRuntime.Available ? new GyroOptions { Mode=2, Gain=125, InvertY=true } : new();
            Check(Preferences.Load(home).Gyro == expectedGyro, "LARP respects motion availability when saving");
            Choice("Fps").Text = "144";
            Choice("EngineBox").SelectedIndex = 1;
            var external = Picture.Load(root) with { Resolution = "1920x1080", Quality = "balanced" };
            external.Store(root, new Dictionary<string,string> { ["reflection_quality"] = "low" });
            GameTextLanguage.Apply(root, "zh-hant");
            Choice("EngineBox").SelectedIndex = 0;
            Check(Choice("Resolution").Text.Contains("1920") && Choice("Fps").Text == "144" &&
                Choice("TextLanguage").SelectedIndex == 2, "returning from VODKA refreshes external settings and keeps pending edits");
            (external with { Blur = "on" }).Store(root);
            Save();
            Check(Picture.Load(root) == (external with { Fps = "144", Blur = "on" }) &&
                GameTextLanguage.Read(root) == "zh-hant", "saving one field preserves intervening game edits");
            Check(Program.ReadGameplay(root) == (2, 1, 2) && Preferences.Load(home).Gameplay == new GameplayOptions("jog","partial","2"),
                "shared gameplay selections survive engine switch and persist");

            Choice("FrameGen").SelectedItem = Choice("FrameGen").Items.Cast<object>()
                .Single(item => item.ToString()!.Contains("社区 DLSS-G 3×"));
            Choice("PlatformBox").SelectedIndex = 1;
            Check(Choice("Upscaler").Text.Contains("FSR") && Choice("FrameGen").Text.Contains("FSR 2×"),
                "the Radeon preview uses compatible settings");
            Choice("Resolution").SelectedIndex = 4;
            Choice("PlatformBox").SelectedIndex = 0;
            Save();
            Check(Picture.Load(root) is { Upscaler: "dlss", FrameGeneration: "3x", Generator: CommunityDlssg.Provider,
                Reflex: "on", Resolution: "2560x1440" }, "returning from Radeon restores pending DLSS and preserves edits in the preview");

            MainWindow Reopen() => new(Preferences.Load(home), service, false, home,
                [new GraphicsCard("NVIDIA GeForce RTX 2080 Ti", GpuPlatform.Nvidia, 11UL << 30)]);
            MainWindow locked;
            using (File.Open(Path.Combine(root, LocalFiles.Picture), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                locked = Reopen();
                Check(((TextBlock)locked.FindName("LocalVersion")).Text == "v1.3.0" &&
                    !((Button)locked.FindName("SaveButton")).IsEnabled &&
                    ((TextBlock)locked.FindName("StatusText")).Text.Contains("画面设置"),
                    "a locked picture file is distinguished from an uninstalled runtime");
            }
            typeof(Window).GetMethod("OnActivated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(locked, [EventArgs.Empty]);
            Check(((Button)locked.FindName("SaveButton")).IsEnabled && ((ComboBox)locked.FindName("Fps")).Text == "144",
                "reactivating the launcher after unlocking restores the actual settings");
            locked.Close();

            string folder = StoryTrainer.Folder(root);
            LocalFiles.Text(Path.Combine(folder, "package.txt"), "Kerosene " + StoryTrainer.Version);
            LocalFiles.Text(Path.Combine(folder, "enabled"), "1");
            LocalFiles.Save(Path.Combine(home, "cache", "stable.json"), Releases.BuiltIn(GpuPlatform.Nvidia) with
                { Tag="v1.3.0", Asset="larp-v1.3.0-windows-FULL.zip", Checked = DateTimeOffset.UtcNow });
            var upgrade = Reopen();
            Check(!((TextBlock)upgrade.FindName("ReleaseNote")).Text.Contains("暂停加载") &&
                ((TextBlock)upgrade.FindName("TrainerNote")).Text.Contains("v1.4.0") &&
                ((Button)upgrade.FindName("InstallButton")).IsEnabled &&
                ((TextBlock)upgrade.FindName("OnlineVersion")).Text == "v1.4.0",
                "an older cached release cannot mask the new built-in stable with trainer support");
            upgrade.Close();
            foreach (var patch in new[] { "v1.4.1", "v1.4.2", "v1.4.99" })
            {
                LocalFiles.Text(Path.Combine(root, "BUILD.txt"), $"LarpCity {patch} - Windows NVIDIA (FULL)");
                var patched = Reopen();
                var note = ((TextBlock)patched.FindName("TrainerNote")).Text;
                var repair = ((Button)patched.FindName("TrainerInstall")).IsEnabled;
                Check(patch == "v1.4.99" ? !repair && note.Contains(patch) && !note.Contains("v1.4.0") :
                    repair && note.Contains("待修复"), $"{patch} trainer UI distinguishes verified builds from unknown updates");
                patched.Close();
            }
            LocalFiles.Text(Path.Combine(root, "BUILD.txt"), "LarpCity v1.3.1 Windows NVIDIA");
            var newer = Reopen();
            var sprintChoice = (ComboBox)newer.FindName("SprintTrigger");
            var sprintHint = (TextBlock)newer.FindName("SprintNote");
            sprintChoice.SelectedIndex = 1;
            Check(sprintHint.Text.Contains("修复") && !sprintHint.Text.Contains("0.12"),
                "a damaged trainer does not advertise active tilt sprint");
            sprintChoice.SelectedIndex = 0;
            Check(sprintHint.Text.Contains("按下左摇杆") && !sprintHint.Text.Contains("修复"),
                "native stick click needs no trainer repair");
            bool HasWide(ComboBox box) => box.Items.Cast<object>().Any(o => o.ToString() == "3840 × 1200");
            Check(HasWide((ComboBox)newer.FindName("Resolution")) && !HasWide(Choice("Resolution")),
                "only compatible runtime builds offer the new wide resolution");
            var size = (ComboBox)newer.FindName("Resolution");
            var rate = (ComboBox)newer.FindName("Fps");
            var path = Path.Combine(root, LocalFiles.Picture);
            var original = File.ReadAllBytes(path);
            (Picture.Load(root) with { Resolution="3840x1200" }).Store(root);
            var wideHash = LocalFiles.Hash(path);
            rate.Text="165";
            size.SelectedItem=size.Items.Cast<object>().Single(o=>o.ToString()=="3840 × 1200");
            void Switch(string tag)
            {
                LocalFiles.Text(Path.Combine(root,"BUILD.txt"), $"LarpCity {tag} Windows NVIDIA");
                typeof(MainWindow).GetMethod("LoadInstallation",System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(newer, [false]);
            }
            Switch("v1.3.0");
            Check(!HasWide(size) && !size.Text.Contains("1200") && rate.Text=="165" && LocalFiles.Hash(path)==wideHash,
                "switching to the older build immediately hides unsupported resolution and preserves unsaved FPS");
            Switch("v1.3.1");
            Check(size.Text=="3840 × 1200" && rate.Text=="165" && LocalFiles.Hash(path)==wideHash,
                "returning to stable restores the saved wide resolution without rewriting settings");
            bool HasSize(string label) => size.Items.Cast<object>().Any(item => item.ToString() == label);
            string[] sixteenTen = ["1280 × 800","1920 × 1200","2560 × 1600","2880 × 1800"];
            Check(!sixteenTen.Any(HasSize), "the older build hides the newer 16:10 resolutions");
            Switch("v1.4.2");
            Check(sixteenTen.All(HasSize) && ((TextBlock)newer.FindName("FrameRateNote")).Text.Contains("原生支持"),
                "1.4 patches expose all supported 16:10 resolutions and native high frame rates");
            size.SelectedItem=size.Items.Cast<object>().Single(o=>o.ToString()=="2560 × 1600");
            Switch("v1.3.1");
            Check(!sixteenTen.Any(HasSize) && size.Text=="3840 × 1200" && rate.Text=="165" && LocalFiles.Hash(path)==wideHash,
                "changing builds discards only unavailable unsaved resolutions and leaves the saved settings intact");
            File.WriteAllBytes(path,original);
            newer.Close();
            string menu = Path.Combine(folder, "mods", "Kerosene", "settings.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(menu)!);
            File.WriteAllText(menu, "menu_key=Home\r\n", Encoding.Unicode);
            var bytes = File.ReadAllBytes(menu);
            try { TrainerMenuKey.Set(root, "End"); throw new Exception("Wrote a single-byte shortcut into a wide file"); }
            catch (InvalidDataException) { Check(bytes.SequenceEqual(File.ReadAllBytes(menu)), "unsupported trainer text encoding preserves original hotkeys"); }
            try { TrainerMenuKey.Read(root); throw new Exception("Reported an unverified shortcut"); }
            catch (InvalidDataException) { Check(true, "unsupported trainer text encoding is reported as unreadable"); }
        }
        finally { window.Close(); app.Shutdown(); }
    }
}
