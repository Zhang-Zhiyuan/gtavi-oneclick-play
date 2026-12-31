using System.Net.Http;
using LarpManager;

internal static class ContinuedNativeChecks
{
    sealed class Quiet : IProgress<WorkProgress> { public void Report(WorkProgress value) { } }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception("Failed: " + message);
        Console.WriteLine("PASS " + message);
    }

    internal static void Run(string home, string packages)
    {
        string larp = Path.Combine(home, "Larp");
        string game = Path.Combine(home, "游戏 目录");
        LocalFiles.Text(Path.Combine(larp, LocalFiles.PrivateFolder, "manager.json"), "{}");
        LocalFiles.Text(Path.Combine(game, LocalFiles.GameExe), "fixture");
        using var http = new HttpClient(new OfflinePackageHandler(packages));
        var service = new Releases(home, http);
        var runtime = new VodkaRuntime(Path.Combine(home, "Continued"), service.Feed, "continued");
        var pin = VodkaRuntime.Baseline("continued")!;
        var archive = Path.Combine(packages, pin.Name);
        if (!File.Exists(archive)) archive = Path.Combine(packages, "continued", pin.Name);
        var gpu = new GraphicsCard("GeForce RTX 2080 Ti", GpuPlatform.Nvidia);
        var progress = new Quiet();
        void Install() => runtime.Install(pin, larp, game, gpu, progress, default, archive).GetAwaiter().GetResult();
        Install();
        var build = runtime.Installed()!;
        string path = runtime.BuildPath(build), cache = runtime.CacheFor(build);
        Check(runtime.Ready(build) && runtime.ContinuedNativeIssue(build, gpu) == null, "Continued install includes both renderers");
        var native = runtime.Command(build, game, "series-s", "2560x1440", "community2", gpu, "mnk",
            fps:"60", budget:"2048", nativeRenderer:true);
        var env = native.Environment;
        Check(runtime.IsContinuedNativeCommand(build, native) && native.WorkingDirectory == path &&
            native.FileName == Path.Combine(path, @"native\vodka-native.exe") &&
            native.ArgumentList.SequenceEqual(new[] { "play", game, "--hosted", "--nvidia", "--warmup-learned" }),
            "Native uses hosted play and automatic preparation, even with spaces in the game folder");
        Check(env["VODKA_NATIVE_ROOT"] == Path.Combine(cache, "native") && env["LARP_DATA_DIR"] == runtime.Data &&
            env["LARP_CONSOLE"] == "series-s" && env["LARP_STREAM_BUDGET_MB"] == "2048" &&
            env["LARP_RESOLUTION"] == "2560x1440" && env["LARP_FRAME_RATE"] == "60" &&
            env["LARP_MNK"] == "1" && env["LARP_MNK_BINDINGS"] == VodkaBindings.PathFor(runtime, false),
            "Native keeps controller profile, resolution, FPS, budget, keyboard mapping and shared data");
        Check(env["LARP_FRAME_GENERATION"] == "2x" && env["LARP_MFG_UNLOCKER"] == Path.Combine(path, @"mfg\MFGUnlocker.dll") &&
            !env.ContainsKey("VODKA_PLAY_ONLINE") && !env.ContainsKey("SIXM_LAUNCH_JOIN") && !env.ContainsKey("VODKA_NATIVE_VISE"),
            "Native keeps Turing frame generation offline");
        using var trainerClient = OfflinePackageHandler.TrainerClient(packages);
        StoryTrainer.Install(larp, progress, default, trainerClient, runtime).GetAwaiter().GetResult();
        string trainerIni=Path.Combine(StoryTrainer.Folder(larp),"mods","Kerosene","settings.ini");
        LocalFiles.Text(trainerIni,"menu_key=auto\nghost_key=auto\n");
        StoryTrainer.PrepareVodka(larp, runtime, build, native, reserveGuide:true);
        Check(File.ReadAllText(trainerIni).Contains("ghost_key=auto") && VodkaRuntime.PrepareCommunityFrames(native,"Home")==null &&
            !File.Exists(Path.Combine(path,"RTX40MFG-UI.ini")) && !File.Exists(Path.Combine(path,"native","RTX40MFG-UI.ini")),
            "Native leaves automatic F2 rules and the Legacy overlay alone");
        LocalFiles.Text(trainerIni,"menu_key=F2\n");
        var app = new System.Windows.Application { ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown };
        var prefs = new Preferences { Engine="continued", InstallRoot=larp, GameDir=game };
        prefs.Profile("continued").VodkaRoot=runtime.Root;
        var window = new MainWindow(prefs, service, false, home, [gpu]);
        var renderer = (System.Windows.Controls.ComboBox)window.FindName("RendererBox");
        var hint = (System.Windows.Controls.TextBlock)window.FindName("TrainerMenuHint");
        var key = (System.Windows.Controls.ComboBox)window.FindName("TrainerKeyBox");
        Check(hint.Text.Contains("F2"), "Legacy displays the active user-assigned F2 menu key");
        key.SelectedItem="Page Up";
        renderer.SelectedIndex=1;
        Check(hint.Text.Contains("F4") && !hint.Text.Contains("F2") && key.SelectedItem as string == "Page Up",
            "Native reserves F2 and refreshes the effective key without losing pending edits");
        renderer.SelectedIndex=0;
        Check(hint.Text.Contains("F2") && File.ReadAllText(trainerIni)=="menu_key=F2\n",
            "switching back to Legacy restores the previous shortcut without writing settings");
        window.Close();
        Check(env["LARP_MODS_DIR_ONLY"] == "1" && File.Exists(Path.Combine(env["LARP_MODS_DIR"]!, "Kerosene.asi")) &&
            !native.ArgumentList.Contains("--mods") && !native.ArgumentList.Contains("--mods-dir"),
            "Native uses the shared trainer without conflicting standalone switches");
        string root = env["VODKA_NATIVE_ROOT"]!, current = Path.Combine(root, "current");
        Check(VodkaRuntime.PrepareContinuedNativeMenu(root, "Home") == null && !File.Exists(current),
            "a first launch without a generation leaves the Native cache alone");
        LocalFiles.Text(current, "../outside\n");
        Check(VodkaRuntime.PrepareContinuedNativeMenu(root, "Home") != null,
            "a malformed Native generation cannot redirect edits");
        string id = Guid.NewGuid().ToString("N");
        LocalFiles.Text(current, id + "\nkey\noutput\nnvidia\n");
        LocalFiles.Text(Path.Combine(root, id, "larp.exe"), "fixture");
        string menu = Path.Combine(root, id, "MFG-Unlocker", "RTX40MFG-UI.ini");
        LocalFiles.Text(menu, "[Overlay]\nToggleKey=45\nOpacity=0.8\n");
        var warning = VodkaRuntime.PrepareContinuedNativeMenu(root, "Home");
        var overlay = IniFile.Read(menu, "Overlay");
        Check(warning == null && overlay["FirstLaunchMenuShown"] == "1" && overlay["Opacity"] == "0.8" &&
            overlay["ToggleKey"] == "145", "Native hides the first-run MFG panel in the generated game folder");
        var nextBuild = build with { CacheId = Guid.NewGuid().ToString("N"), Id = Guid.NewGuid().ToString("N"), Rollback = build };
        string nextRoot = Path.Combine(runtime.CacheFor(nextBuild),"native");
        string? prior = runtime.ContinuedMenuSource(nextBuild);
        string nextId = Guid.NewGuid().ToString("N");
        string newMenu = Path.Combine(nextRoot,nextId,"MFG-Unlocker","RTX40MFG-UI.ini");
        string newLayout = Path.Combine(Path.GetDirectoryName(newMenu)!,"RTX40MFG-UI-layout.ini");
        LocalFiles.Text(menu,"[Overlay]\nToggleKey=119\nOpacity=0.65\n");
        LocalFiles.Text(Path.Combine(Path.GetDirectoryName(menu)!,"RTX40MFG-UI-layout.ini"),"position=77");
        Check(prior == Path.Combine(root,id) && VodkaRuntime.PrepareContinuedNativeMenu(nextRoot,"Home",prior)==null &&
            !Directory.Exists(nextRoot),"pending Native updates leave the new cache untouched");
        LocalFiles.Text(Path.Combine(nextRoot,"current"), nextId);
        LocalFiles.Text(Path.Combine(nextRoot,nextId,"larp.exe"),"fixture");
        Check(runtime.ContinuedMenuSource(nextBuild) == prior,
            "an existing Native generation first used without MFG can still import the old menu");
        Check(VodkaRuntime.PrepareContinuedNativeMenu(nextRoot,"Home",prior)==null &&
            IniFile.Read(newMenu,"Overlay")["ToggleKey"]=="119" && IniFile.Read(newMenu,"Overlay")["Opacity"]=="0.65" &&
            File.ReadAllText(newLayout)=="position=77" && !File.Exists(Path.Combine(nextRoot,nextId,"RTX40MFG-UI.ini")),
            "new Native generations inherit only the previous overlay settings and layout");
        LocalFiles.Text(newMenu,"[Overlay]\nToggleKey=118\n");
        LocalFiles.Text(newLayout,"position=88");
        Check(VodkaRuntime.PrepareContinuedNativeMenu(nextRoot,"Home",prior)==null &&
            IniFile.Read(newMenu,"Overlay")["ToggleKey"]=="118" && File.ReadAllText(newLayout)=="position=88" &&
            IniFile.Read(menu,"Overlay")["ToggleKey"]=="119" && runtime.ContinuedMenuSource(nextBuild)==Path.Combine(nextRoot,nextId),
            "a second preparation keeps the new customization and the old generation independent");
        foreach (var model in new[] { "RTX 4080", "RTX 5070" })
        {
            var cmd = runtime.Command(build, game, "series-x", "auto", "community2", new(model, GpuPlatform.Nvidia),
                "pad", prompts:"playstation", lazyPipelines:true, nativeRenderer:true);
            Check(cmd.ArgumentList.Contains("--controller-only=playstation") && !cmd.ArgumentList.Contains("--warmup-learned") &&
                cmd.Environment["LARP_MNK"] == "0" && cmd.Environment["LARP_CONSOLE"] == "series-x" &&
                !cmd.Environment.ContainsKey("LARP_STREAM_BUDGET_MB") && !cmd.Environment.ContainsKey("LARP_MFG_UNLOCKER") &&
                cmd.Environment["LARP_FRAME_GENERATION"] == "2x" && cmd.Environment["LARP_FRAME_GENERATOR"] == "dlss",
                model + " Native uses official frame generation and respects controller-only play");
        }
        Check(runtime.ContinuedNativeIssue(build, new("Radeon RX 7900 XTX", GpuPlatform.Amd)) != null &&
            runtime.ContinuedNativeIssue(build, new("Radeon RX 6800 XT", GpuPlatform.Amd)) != null,
            "Native blocks the unstable Radeon RX 6000 and RX 7000 path");
        var radeon = runtime.Command(build, game, "series-s", "auto", "fsr2", new("Radeon RX 9070 XT", GpuPlatform.Amd), nativeRenderer:true);
        Check(!radeon.ArgumentList.Contains("--nvidia") && radeon.Environment["LARP_FRAME_GENERATOR"] == "fsr",
            "Native on RX 9000 uses FSR without NVIDIA preparation");
        var tool = Path.Combine(path, @"native\packtool.exe");
        LocalFiles.Text(tool, "invalid test copy");
        try
        {
            runtime.Command(build, game, "series-x", "auto", "off", gpu, nativeRenderer:true);
            throw new Exception("changed native tool was accepted");
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("packtool.exe")) { }
        File.Delete(tool);
        var legacy = runtime.Command(build, game, "series-s", "auto", "off", gpu);
        var community = runtime.Command(build, game, "series-s", "auto", "community2", gpu);
        string nestedMenu=Path.Combine(path,"MFG-Unlocker","RTX40MFG-UI.ini");
        string layout=Path.Combine(path,"MFG-Unlocker","RTX40MFG-UI-layout.ini");
        LocalFiles.Text(nestedMenu,"[Overlay]\nToggleKey=119\nOpacity=0.5\n");
        LocalFiles.Text(layout,"position=77");
        Check(VodkaRuntime.PrepareCommunityFrames(community,"Home")==null &&
            IniFile.Read(nestedMenu,"Overlay")["ToggleKey"]=="119" &&
            IniFile.Read(nestedMenu,"Overlay")["FirstLaunchMenuShown"]=="1" && !File.Exists(Path.Combine(path,"RTX40MFG-UI.ini")),
            "Legacy keeps a custom MFG 1.8 key without creating a stale import file");
        Check(runtime.Ready(build) && runtime.ContinuedNativeIssue(build, gpu) != null &&
            legacy.FileName == runtime.Executable(build) && legacy.ArgumentList[0] == "run" &&
            !legacy.Environment.ContainsKey("VODKA_NATIVE_ROOT") && legacy.Environment["LARP_DATA_DIR"] == runtime.Data,
            "Legacy remains the default and starts even when a Native tool is missing or damaged");
        var inventory = Path.Combine(path, ".oneclick-files.json");
        var entries = LocalFiles.Read<Dictionary<string, string>>(inventory);
        Check(entries.Remove(@"native\packtool.exe"), "the installation records Native tool digests");
        LocalFiles.Save(inventory, entries);
        Install();
        Check(runtime.ContinuedNativeIssue(runtime.Installed(), gpu) == null,
            "Continued repair restores Native even if the missing tool vanished from the manifest");
        string restored=Path.Combine(runtime.BuildPath(runtime.Installed()!),"MFG-Unlocker");
        Check(IniFile.Read(Path.Combine(restored,"RTX40MFG-UI.ini"),"Overlay")["ToggleKey"]=="119" &&
            File.ReadAllText(Path.Combine(restored,"RTX40MFG-UI-layout.ini"))=="position=77",
            "Continued repair preserves the real MFG 1.8 menu and layout");
    }
}
