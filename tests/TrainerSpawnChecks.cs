using System.IO.Compression;
using System.Text;
using LarpManager;

internal static class TrainerSpawnChecks
{
    static void Check(bool ok, string detail)
    {
        if (!ok) throw new Exception(detail);
        Console.WriteLine("PASS " + detail);
    }

    internal static void Run(string home)
    {
        string data = Path.Combine(StoryTrainer.Folder(home), "mods", "Kerosene");
        Directory.CreateDirectory(data);
        string path = Path.Combine(data, "settings.ini");
        string mailbox = Path.Combine(data, "lab.run");
        File.WriteAllText(mailbox, "foreign");
        const string settings = "# 個人設定\r\nmenu_key=End\r\nlanguage=zh-CN\r\npad_input=0";
        File.WriteAllText(path, settings, new UTF8Encoding(true));
        var original = File.ReadAllBytes(path);
        TrainerMenuKey.SeedWeaponFavorites(path);
        var seeded = File.ReadAllBytes(path);
        Check(seeded.AsSpan().StartsWith(original) && !File.ReadAllText(path).Replace("\r\n","").Contains('\n'), "favorite migration preserves BOM, comments, pad settings, shortcut and CRLF");
        var favorites = File.ReadAllLines(path).Where(s => s.StartsWith("favthing.")).ToArray();
        var ids = new[] {"B46F4EFE", "5875B5DC", "2E40179C", "9B877501", "5DD5E66D", "F6F083A9"};
        Check(favorites.Length == 6, "all six weapons are in the Kerosene favorites format");
        for (int i = 0; i < ids.Length; i++)
            Check(favorites[i].StartsWith($"favthing.{i+1}=weapon|{ids[i]}|") && !favorites[i].EndsWith('|'), "one-based Kerosene weapon favorite " + ids[i]);
        TrainerMenuKey.SeedWeaponFavorites(path);
        Check(File.ReadAllBytes(path).SequenceEqual(seeded), "seeding is idempotent");
        File.WriteAllText(path, "favthing.22=vehicle|1234|custom\nfavorite.1=a|b|1|c\n");
        original = File.ReadAllBytes(path);
        TrainerMenuKey.SeedWeaponFavorites(path);
        Check(File.ReadAllBytes(path).SequenceEqual(original), "an existing favorites collection is left intact");
        File.WriteAllText(path, "Kerosene settingsKerosene settingsfavthing.1=vehicle|1234|我的车\r\nmenu_key=End\r\n", new UTF8Encoding(true));
        original = File.ReadAllBytes(path);
        TrainerMenuKey.SeedWeaponFavorites(path);
        Check(File.ReadAllBytes(path).SequenceEqual(original),
            "a legacy settings prefix on the only favorite does not trigger duplicate seeding");
        TrainerMenuKey.PrepareForLaunch(home);
        Check(File.ReadAllLines(path).Count(line => line.StartsWith("favthing.")) == 1 &&
            File.ReadAllText(path).Contains("favthing.1=vehicle|1234|我的车\r\n"),
            "the launch repair exposes the original vehicle favorite without overwriting slot one");
        File.WriteAllText(path, settings, Encoding.Unicode);
        original = File.ReadAllBytes(path);
        TrainerMenuKey.SeedWeaponFavorites(path);
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(File.ReadAllBytes(path).SequenceEqual(original), "an unsupported wide settings file is not modified");
        File.WriteAllText(path, TrainerMenuKey.Defaults);
        TrainerMenuKey.PrepareForLaunch(home);
        Check(File.ReadAllText(path) == TrainerMenuKey.Defaults, "no F2 override for LARP, pad-only or disabled guide");
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(File.ReadAllText(path).Contains("ghost_key=F1") && TrainerMenuKey.Effective(home) == "Home", "default VODKA ghost hotkey leaves F2 free for the guide");
        original = File.ReadAllBytes(path);
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(File.ReadAllBytes(path).SequenceEqual(original), "relaunch does not duplicate hotkey settings");
        File.WriteAllText(path, "menu_key=F1\r\nghost_key = AUTO\r\n");
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(File.ReadAllText(path).Contains("ghost_key = none\r\n") && TrainerMenuKey.Effective(home) == "F1", "a user-owned F1 is not assigned twice");
        foreach (var binding in new[] {"none","F3","F2","0x77"})
        {
            var text = TrainerMenuKey.Defaults + "ghost_key=" + binding + "\n";
            File.WriteAllText(path, text);
            TrainerMenuKey.PrepareForLaunch(home, true);
            Check(File.ReadAllText(path) == text, "explicit ghost setting preserved: " + binding);
        }
        File.WriteAllText(path, "menu_key=F5\n");
        Check(TrainerMenuKey.Effective(home) == "F4" && TrainerMenuKey.Read(home, true).Key == "F4", "new engine reservations apply on both engines");
        File.WriteAllText(path, "menu_key=0x71\n");
        Check(TrainerMenuKey.Effective(home) == "F4" && TrainerMenuKey.Read(home,true).Key == "F2", "F2 is reserved only by the LARP host");
        Check(TrainerMenuKey.Read(home, "lmb").Key == "F4" && TrainerMenuKey.Read(home, "tequila").Key == "F2" &&
              TrainerMenuKey.Read(home, "emu").Key == "F2", "portable menu uses the actual host's F2 reservation");
        Check(TrainerMenuKey.Read(home, "reborn") is { Key: "F2", ExplicitF2: true } &&
              TrainerMenuKey.Read(home, "continued") is { Key: "F2", ExplicitF2: true },
              "Reborn and Continued Legacy show a manually assigned F2 conflict");
        Check(TrainerMenuKey.Read(home, "continued", nativeRenderer:true) is { Key: "F4", ExplicitF2: false } &&
              TrainerMenuKey.Read(home, "anachronic") is { Key: "F4", ExplicitF2: false },
              "Continued Native and Anachronic run the LARP plugin host, which reserves F2");
        File.WriteAllText(path, "menu_key=[\n");
        Check(TrainerMenuKey.Read(home, "continued", true).Key == "[" && TrainerMenuKey.Read(home, "anachronic").Key == "[" &&
              TrainerMenuKey.Read(home, "continued").Key == "F4", "bracket keys follow the renderer executable");
        Check(TrainerMenuKey.Read(home, "lmb").Key == "[" && TrainerMenuKey.Read(home, "tequila").Key == "F4" &&
              TrainerMenuKey.Read(home, "emu").Key == "[", "only VODKA-based hosts reserve the sensitivity keys");
        File.WriteAllText(path, "menu_key=auto\n");
        Check(TrainerMenuKey.Read(home, "emu").Key == "F7", "EMU-XBOX inherits the host's automatic F7 menu key");
        Check(TrainerMenuKey.Read(home, "clancy").Key == "F7", "Clancy inherits Victory's automatic F7 menu key");
        File.AppendAllText(path, "screenshot_key=0x76\n");
        Check(TrainerMenuKey.Read(home, "clancy").Key == "F5", "Clancy skips a manually occupied F7");
        Check(TrainerMenuKey.Read(home, "emu").Key == "F5", "EMU-XBOX uses the first free host spare when F7 is taken");
        File.WriteAllText(path, "menu_key=0x79\n");
        Check(TrainerMenuKey.Read(home, "emu").Key == "F10" && TrainerMenuKey.Read(home, "tequila").Key == "F4" &&
              !TrainerMenuKey.Choices.Contains("F10"), "EMU-XBOX manual function key stays out of the shared safe choices");
        File.WriteAllText(path, "menu_key=auto\nnoclip_faster_key=F4\nnoclip_slower_key=F12\nscreenshot_key=F11\n");
        Check(TrainerMenuKey.Effective(home) == "F3", "speed and screenshot actions reserve their explicit keys");
        File.WriteAllText(path, TrainerMenuKey.Defaults + "screenshot_key=F2\n");
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(TrainerMenuKey.Read(home, true).ExplicitF2 && File.ReadAllText(path) == TrainerMenuKey.Defaults + "screenshot_key=F2\n",
            "VODKA warns about a manual F2 screenshot key without rewriting it");
        File.WriteAllText(path, "menu_key=auto\nwaypoint_key=F4\nspooner_key=F12\nsearch_key=F11\n");
        Check(TrainerMenuKey.Effective(home) == "F3", "new explicit actions participate in key resolution");
        File.WriteAllText(path, "menu_key=0x4A\n");
        Check(TrainerMenuKey.Effective(home) == "J", "custom game-menu bindings display without adding them to safe launcher choices");
        File.WriteAllText(path, "menu_key=F4\n");
        TrainerMenuKey.PrepareForLaunch(home, true);
        string planned = File.ReadAllText(path);
        Check(planned.Contains("ghost_key=F1\n") && planned.Contains("spooner_key=") && !planned.Contains("=F2\n"),
            "Spooner cannot inherit F2 when the menu already uses F4");
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(planned == File.ReadAllText(path), "secondary F2 reassignment is stable on relaunch");
        File.WriteAllText(path, "menu_key=Home\nclean_key=0x71\n");
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(TrainerMenuKey.Read(home, true).ExplicitF2 && !TrainerMenuKey.Read(home).ExplicitF2 &&
              File.ReadAllText(path).EndsWith("clean_key=0x71\n"), "manual F2 shows a warning only for the VODKA host");
        var hook = Path.Combine(StoryTrainer.Folder(home), "mods", "ViceHook.ini");
        File.WriteAllText(path, "menu_key=Insert\n");
        Check(TrainerMenuKey.Effective(home) == "F4", "Insert is reserved for ViceHook reload by default");
        File.WriteAllText(hook, "[keys]\nreload_key=Home\nconsole_key=0x73\n");
        Check(TrainerMenuKey.Effective(home) == "Insert", "moving ViceHook reload frees a custom Insert shortcut");
        File.WriteAllText(path, TrainerMenuKey.Defaults);
        Check(TrainerMenuKey.Effective(home) == "F12" && TrainerMenuKey.Read(home, "clancy").Key == "F7",
            "menu fallback skips both ViceHook keys and follows the active host");
        File.WriteAllText(hook, "[keys]\nreload_key=F1\n");
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(File.ReadAllText(path).Contains("ghost_key=none\n"), "guide preparation leaves ViceHook's F1 alone");
        File.WriteAllText(hook, "[keys]\nreload_key=0x71\n");
        File.WriteAllText(path, TrainerMenuKey.Defaults);
        TrainerMenuKey.PrepareForLaunch(home, true);
        Check(TrainerMenuKey.Read(home, true).ExplicitF2 && File.ReadAllText(path) == TrainerMenuKey.Defaults,
            "manual ViceHook F2 is reported without changing the automatic menu keys");
        File.Delete(hook);
        File.WriteAllText(path, TrainerMenuKey.Defaults);
        Check(TrainerMenuKey.Read(home) is { PadCombo: "RB + 十字键左", PadWindow: 150, WeaponCount: 0 },
            "default controller hint includes the host's 150 ms window");
        foreach (string invalid in new[]{"RB+Right", "Right+RB", "None", "LT+lt", "T+RB", "A+B+X", "A", "B", "Menu", "LT", "RT", "RB", "Right", "X+", "X+X"})
        {
            File.WriteAllText(path, $"menu_pad={invalid}\n");
            Check(TrainerMenuKey.Read(home).PadCombo == TrainerMenuKey.DefaultPad, "reserved or malformed combo falls back: " + invalid);
        }
        foreach (var (binding, expected) in new[] { ("lb","LB"), ("LS","LS"), ("RS","RS"), ("view","View"), ("x","X"),
            ("Y","Y"), ("UP","十字键上"), ("Down","十字键下"), ("Left","十字键左") })
        {
            File.WriteAllText(path, $"menu_pad={binding}\npad_combo_window=250\n");
            var menu = TrainerMenuKey.Read(home);
            Check(menu.PadCombo == expected && menu.PadHint.Contains($"按 {expected} ") &&
                  !menu.PadHint.Contains("毫秒") && !menu.PadHint.Contains("同时"), "single button needs no timing guard: " + binding);
        }
        File.WriteAllText(path, "menu_pad=Y + lb\npad_combo_window=0xFA # 250\npad_input=01\n");
        Check(TrainerMenuKey.Read(home) is { PadCombo: "LB + Y", PadWindow: 250 }, "pad order, casing, hex prefix and comment follow Kerosene");
        File.AppendAllText(path, "menu_pad=down + view\npad_combo_window=01000\n");
        Check(TrainerMenuKey.Read(home) is { PadCombo: "View + 十字键下", PadWindow: 400 }, "last setting, octal value and upper clamp");
        File.AppendAllText(path, "pad_combo_window=-10\n");
        Check(!TrainerMenuKey.Read(home).PadHint.Contains("毫秒"), "disabled timing guard does not claim a deadline");
        File.AppendAllText(path, "pad_input=0x0 # keyboard only\n");
        Check(TrainerMenuKey.Read(home).PadCombo == null && !TrainerMenuKey.Read(home).PadHint.Contains("RB"),
            "keyboard-only profiles never suggest a nonworking controller hotkey");
        File.WriteAllText(path, "pad_input=bad\npad_combo_window=bad\nmenu_pad=RT + LS\n");
        Check(TrainerMenuKey.Read(home) is { PadCombo: "RT + LS", PadWindow: 150 }, "malformed settings fall back to host defaults");
        string damaged = "menu_key=Home\nKerosene settingsmenu_key=End\nKerosene settingsremember.Aim Assist.Mode=2 # direct\n" +
            "remember.Aim Assist.Aim Part=1|旧名称\nKerosene settingsKerosene settingsmenu_pad=LB+Y\n";
        File.WriteAllText(path, damaged);
        Check(TrainerMenuKey.Read(home) is { Key: "End", PadCombo: "LB + Y", Aim: { Direct: true, Shot: "chest" } } &&
            File.ReadAllText(path) == damaged, "legacy-prefixed hotkeys, pad and aim rows match the host without editing the file");
        var full = Enumerable.Range(1, 200).ToDictionary(n => "favthing." + n, n => $"weapon|{n:X8}|custom");
        try { TrainerFavorites.Missing(full).Lines(); throw new Exception("filled a full collection"); }
        catch (IOException) { Check(true, "manual fill refuses to hide items beyond the host limit"); }
        full["favthing.201"] = "weapon|B46F4EFE|outside limit";
        full["favthing.202"] = "vehicle|1|other kind";
        File.WriteAllLines(path, full.Reverse().Select(row => row.Key + "=" + row.Value));
        Check(TrainerMenuKey.Read(home).WeaponCount == 0, "favorites past the first 200 unique weapon slots are invisible even in a reordered file");
        File.AppendAllText(path, "favthing.2=weapon|00000001|duplicate\n");
        Check(TrainerMenuKey.Read(home).WeaponCount == 1, "duplicate IDs consume one weapon slot and free room for the next favorite");
        try { TrainerFavorites.Missing(new() { ["favthing.2147483647"]="vehicle|1|other" }).Lines(); throw new Exception("overflow"); }
        catch (IOException) { Check(true, "manual fill never wraps the last favorite ID"); }
        Check(File.ReadAllText(mailbox) == "foreign", "the retired developer mailbox is never touched");
    }

    internal static void ExerciseSettings(string root)
    {
        var path = Path.Combine(StoryTrainer.Folder(root), "mods", "Kerosene", "settings.ini");
        byte[] original = File.ReadAllBytes(path);
        try
        {
            File.Delete(path);
            TrainerMenuKey.Set(root, "End");
            Check(TrainerMenuKey.Read(root) is { Key: "End", WeaponCount: 6 } &&
                File.ReadAllText(path).Contains("language=zh-CN") &&
                File.ReadLines(path).Count(line => line.StartsWith("menu_key=")) == 1,
                "choosing a shortcut with no settings file retains fresh-install language and favorites");
            File.WriteAllText(path, "language=en\nmenu_key=Home\n");
            TrainerMenuKey.Set(root, "End");
            Check(File.ReadAllText(path) == "language=en\nmenu_key=End\n" && TrainerMenuKey.Read(root).WeaponCount == 0,
                "choosing a shortcut keeps an existing language and deliberately empty collection");
            File.WriteAllText(path, "menu_key=Home\nKerosene settingsmenu_key=End\nKerosene settingsnotes=untouched\n");
            TrainerMenuKey.Set(root, "F11");
            Check(TrainerMenuKey.Read(root).Key == "F11" &&
                File.ReadAllText(path) == "menu_key=Home\nmenu_key=F11\nKerosene settingsnotes=untouched\n",
                "editing the effective legacy-prefixed shortcut keeps unrelated and shadowed rows intact");
            foreach (string action in new[] { "noclip_faster_key", "noclip_slower_key", "screenshot_key" })
            {
                string conflict = $"menu_key=End\n{action}=0x24\n";
                File.WriteAllText(path, conflict);
                try { TrainerMenuKey.Set(root, "Home"); throw new Exception("allowed a duplicate menu key"); }
                catch (IOException) { Check(File.ReadAllText(path) == conflict, "menu key conflict preserves " + action); }
            }
            File.WriteAllText(path, "# 自定义\r\nmenu_key=End\r\nmenu_pad=Y + lb\r\npad_combo_window=200\r\npad_input=0 ; keyboard\r\n" +
                "favthing.1=vehicle|1234|my car\r\nfavthing.8=weapon|0xb46f4efe|我的手枪\r\nfavorite.42=user", new UTF8Encoding(true));
            byte[] custom = File.ReadAllBytes(path);
            Check(TrainerMenuKey.Read(root) is { WeaponCount: 1, PadCombo: null } &&
                TrainerMenuKey.AddWeaponFavorites(root) == 5, "fill just the five missing weapons in a mixed collection");
            var filled = File.ReadAllBytes(path);
            Check(filled.AsSpan().StartsWith(custom) && File.ReadAllText(path).Contains("\r\nfavthing.9=weapon|5875B5DC|") &&
                !File.ReadAllText(path).Replace("\r\n", "").Contains('\n') && TrainerMenuKey.Read(root).WeaponCount == 6,
                "manual fill retains custom labels, category order, sparse indices, BOM and CRLF");
            Check(TrainerMenuKey.AddWeaponFavorites(root) == 0 && File.ReadAllBytes(path).SequenceEqual(filled),
                "manual fill is idempotent");
            TrainerMenuKey.EnablePad(root);
            Check(TrainerMenuKey.Read(root) is { Key: "End", PadCombo: "LB + Y", PadWindow: 200, WeaponCount: 6 } &&
                File.ReadAllText(path).Contains("; keyboard\r\npad_input=1\r\n") && File.ReadAllText(path).Contains("我的手枪"),
                "pad restore keeps custom combo, guard, keyboard binding, comments and favorites");
            File.WriteAllText(path, "pad_input=0\n", Encoding.Unicode);
            var wide = File.ReadAllBytes(path);
            try { TrainerMenuKey.EnablePad(root); throw new Exception("overwrote a wide config"); }
            catch (InvalidDataException) { Check(File.ReadAllBytes(path).SequenceEqual(wide), "pad restore preserves unsupported encodings"); }
            try { TrainerMenuKey.AddWeaponFavorites(root); throw new Exception("appended to a wide config"); }
            catch (InvalidDataException) { Check(File.ReadAllBytes(path).SequenceEqual(wide), "favorites preserve unsupported encodings"); }
        }
        finally { File.WriteAllBytes(path, original); }
    }

    internal static void Upgrade(string installedRoot)
    {
        if (Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_LEGACY_ZIP") is not string oldZip ||
            Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_PREVIOUS") is not string addon) return;
        string receipt = LocalFiles.Hash(oldZip) switch
        {
            "eae4d5c6810efa65087279b0241fba6a45cdfaa9b43cee0549d60d37d0fef537" => "Kerosene 0.10.1-alpha",
            "499cdbd3e5a0d3d32eba5689a3531c4bdc996dbf641d42320f0de3c4d23463ea" => "Kerosene 0.14.5-alpha",
            _ => throw new Exception("Unexpected upgrade fixture")
        };
        var root = Path.Combine(Path.GetDirectoryName(installedRoot)!, "trainer-migration");
        foreach (string file in new[] { "BUILD.txt", Path.Combine("bin", "larp.exe") })
            LocalFiles.CopyAtomic(Path.Combine(installedRoot, file), Path.Combine(root, file));
        var dir = StoryTrainer.Folder(root);
        using (var old = ZipFile.OpenRead(oldZip))
        // The previous launcher installed the native plugin payload only.
        // Recreate that state without seeding upstream installer scripts.
        foreach (var entry in old.Entries.Where(e => e.Name.Length > 0 && e.FullName.StartsWith("mods/") &&
            Path.GetExtension(e.Name) is ".asi" or ".dll" or ".ini" or ".png" or ".txt" or ".json"))
        {
            string dest = LocalFiles.Inside(dir, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest);
        }
        LocalFiles.CopyAtomic(addon, Path.Combine(dir, "mods", TrainerQuickTools.FileName));
        LocalFiles.Text(Path.Combine(dir, TrainerQuickTools.Receipt), LocalFiles.Hash(addon));
        LocalFiles.Text(Path.Combine(dir, "package.txt"), receipt + "\n");
        var data = Path.Combine(dir, "mods", "Kerosene");
        string At(string file) => Path.Combine(data, file);
        const string settings = "language=zh-CN\nmenu_key=End\npad_input=0\ncustom=123";
        LocalFiles.Text(At("settings.ini"), settings);
        LocalFiles.Text(At("outfits.ini"), "my outfits");
        LocalFiles.Text(At("vehicles.txt"), "personal list");
        LocalFiles.Text(At("locales/en-US.ini"), "personal locale");
        LocalFiles.Text(At("lab.run"), "foreign");
        using var guard = LocalFiles.Lock(root);
        StoryTrainer.UpgradeEnabledLocked(root, null);
        Check(StoryTrainer.Read(root) is { UpdateAvailable: true, Enabled: false, QuickTools: TrainerQuickTools.Status.Outdated },
            "disabled previous installation remains unchanged on launch");
        LocalFiles.Text(Path.Combine(dir, "enabled"), "1\n");
        string plugin = Path.Combine(dir, "mods", "Kerosene.asi");
        var hostBytes = File.ReadAllBytes(plugin);
        LocalFiles.Text(plugin, "foreign");
        StoryTrainer.UpgradeEnabledLocked(root, null);
        Check(File.ReadAllText(plugin) == "foreign" && !StoryTrainer.Read(root).UpdateAvailable, "unrecognized plugin never auto-upgrades based on receipt alone");
        File.WriteAllBytes(plugin, hostBytes);
        StoryTrainer.UpgradeEnabledLocked(root, null);
        Check(StoryTrainer.Read(root) is { Healthy: true, Enabled: true, UpdateAvailable: false, QuickTools: TrainerQuickTools.Status.Current },
            "old host, SDK and addon upgrade together from the embedded ZIP without a cached package");
        Check(LocalFiles.Hash(At("locales/zh-CN.ini")) == "67c3750fcfdc84097df019dfa3835c4880190cf5a6b27a555e8d050e84367978" &&
            new FileInfo(At("weapons.txt")).Length == 18705 && File.Exists(At("themes/keys.json")) && File.Exists(At("vehicle_parts.txt")),
            "old default locale and tables refresh with new metadata");
        Check(File.ReadAllText(At("settings.ini")).StartsWith(settings) && TrainerMenuKey.Effective(root) == "End" &&
            File.ReadAllText(At("vehicles.txt")) == "personal list" && File.ReadAllText(At("outfits.ini")) == "my outfits" &&
            File.ReadAllText(At("locales/en-US.ini")) == "personal locale" && File.ReadAllText(At("lab.run")) == "foreign",
            "edited lists, language, shortcut, outfits, controller preference, locale and foreign files survive");
        Check(!Directory.Exists(At("updater")) && !File.Exists(At("update.bat")) && !File.Exists(At("update.sh")) &&
            File.Exists(Path.Combine(dir, "licenses", "Kerosene-LICENSE.txt")), "deployment includes notices and omits other installers and updaters");
        if (receipt == "Kerosene 0.14.5-alpha")
            Check(!File.ReadAllText(At("settings.ini")).Contains("favthing."), "0.14.5 upgrades keep intentionally empty collections empty");
        LocalFiles.Text(At("settings.ini"), settings);
        StoryTrainer.UpgradeEnabledLocked(root, null);
        Check(File.ReadAllText(At("settings.ini")) == settings, "an intentionally cleared favorite list is not recreated on relaunch");
    }
}
