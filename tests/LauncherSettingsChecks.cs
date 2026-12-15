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

    internal static void Run(string home)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string root = Path.Combine(home, "Larp");
        string game = Path.Combine(home, "game");
        string location = Path.Combine(root, "game-dir.txt");
        string preferences = Path.Combine(home, "preferences.json");
        LocalFiles.Text(Path.Combine(root, "bin", "larp.exe"), "fixture");
        LocalFiles.Text(Path.Combine(root, "BUILD.txt"), "LarpCity v1.3.0 Windows NVIDIA");
        LocalFiles.Text(Path.Combine(game, LocalFiles.GameExe), "fixture");
        LocalFiles.Text(location, "previous");
        var prefs = new Preferences { InstallRoot = root, GameDir = game };
        prefs.Store(home);
        var initial = Picture.Recommended with { Fps = "60" };
        initial.Store(root);
        GameTextLanguage.Apply(root, "en");
        var window = new MainWindow(prefs, new Releases(Path.Combine(home, "cache")), false, home,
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
            Check(Choice("GyroMode").SelectedIndex == 0 && Choice("GyroDamping").SelectedIndex == 1,
                "gyro defaults to off with balanced filtering");
            Choice("GyroMode").SelectedIndex = 2;
            Choice("GyroGain").SelectedIndex = 3;
            Choice("Input").SelectedIndex = 2;
            Check(Choice("Input").Text == "仅手柄" && ((TextBlock)window.FindName("PromptNote")).Text.Contains("Xbox"),
                "LARP gamepad mode is available with Xbox prompts");
            Choice("ButtonPrompts").SelectedIndex = 2;
            ((CheckBox)window.FindName("GyroFlipY")).IsChecked = true;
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
            Save();
            Check(Status().Contains("设置已保存") && GameTextLanguage.Read(root) == "zh-hans" &&
                Picture.Load(root).Fps == "165" && Preferences.Load(home).Input == "auto" &&
                File.ReadAllText(location).Trim() == game, "retry commits all pending changes together");

            Check(Preferences.Load(home).ButtonPrompts == "playstation", "LARP persists PlayStation symbols across saves");
            Check(Preferences.Load(home).Gyro == new GyroOptions { Mode=2, Gain=125, InvertY=true },
                "LARP saves shared gyro settings");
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

            var service = new Releases(Path.Combine(home, "cache"));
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
                ((TextBlock)upgrade.FindName("TrainerNote")).Text.Contains("v1.3.1") &&
                ((Button)upgrade.FindName("InstallButton")).IsEnabled &&
                ((TextBlock)upgrade.FindName("OnlineVersion")).Text == "v1.3.1",
                "an older cached release cannot mask the new built-in stable with trainer support");
            upgrade.Close();
            LocalFiles.Text(Path.Combine(root, "BUILD.txt"), "LarpCity v1.3.1 Windows NVIDIA");
            var newer = Reopen();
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
