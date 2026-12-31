using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Http;
using LarpManager;

internal static class LmbNativeChecks
{
    sealed class Quiet : IProgress<WorkProgress> { public void Report(WorkProgress value) { } }
    static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception("Failed: "+name);
        Console.WriteLine("PASS "+name);
    }
    static void Reject(Action action,string name)
    {
        try { action(); }
        catch (IOException) { Check(true,name); return; }
        throw new Exception("Unexpected success: "+name);
    }

    // Inspect real packages and launch plans only. No upstream tool or game runs.
    internal static void Run(string home,string packages)
    {
        using var http = new HttpClient(new OfflinePackageHandler(packages));
        var service = new Releases(home, http);
        var quiet = new Quiet();
        var gpu = new GraphicsCard("GeForce RTX 2080 Ti",GpuPlatform.Nvidia,11UL<<30);
        string game = Path.Combine(home,"Game"), larp = Path.Combine(home,"Larp");
        string title = Path.Combine(game,LocalFiles.GameExe);
        LocalFiles.Text(title,"test source");
        LocalFiles.Text(Path.Combine(larp, LocalFiles.PrivateFolder, "manager.json"), "{}");
        var runtime = new VodkaRuntime(Path.Combine(home,"LMB"),service.Feed,"lmb");
        var pin = VodkaRuntime.Baseline("lmb")!;
        var archive = Path.Combine(packages,pin.Name);
        var portable = VodkaRuntime.LmbPortable;
        var olderArchive = Path.Combine(packages,portable.Name);
        if (File.Exists(olderArchive))
            runtime.Install(portable,larp,game,gpu,quiet,default,olderArchive).GetAwaiter().GetResult();
        void Install() => runtime.Install(pin,larp,game,gpu,quiet,default,archive).GetAwaiter().GetResult();
        Install();
        var build = runtime.Installed()!;
        string dir = runtime.BuildPath(build);
        Check(build.Tag=="v0.9.1" && runtime.Ready(build) && !runtime.LmbPrepared(build,game),
            "LMB 0.9.1 setup files are distinct from a prepared game");
        var app = new System.Windows.Application { ShutdownMode=System.Windows.ShutdownMode.OnExplicitShutdown };
        var prefs = new Preferences { Engine="lmb", InstallRoot=larp, GameDir=game };
        prefs.Profile("lmb").VodkaRoot=runtime.Root;
        var window = new MainWindow(prefs,service,false,home,[gpu]);
        ((System.Windows.Controls.ComboBox)window.FindName("SprintTrigger")).SelectedIndex=1;
        Check(new[]{"TrainerNote","TrainerMenuHint","TrainerPadHint","SprintNote"}.All(name =>
            ((System.Windows.Controls.TextBlock)window.FindName(name)).Text.Contains("首次准备")) &&
            !((System.Windows.Controls.Button)window.FindName("PlayButton")).IsEnabled &&
            ((System.Windows.Controls.Button)window.FindName("AnachronicSetupButton")).IsEnabled,
            "LMB pending setup points to preparation instead of telling players to redeploy or update");
        window.Close();
        var setup = runtime.LmbSetup(build,game);
        Check(setup.FileName==Path.Combine(dir,"larp-launcher.exe") && setup.ArgumentList.Count==0 &&
            setup.WorkingDirectory==dir, "LMB setup opens only the verified upstream UI");
        ProcessStartInfo Plan(string frames="community2",GraphicsCard? card=null) =>
            runtime.Command(build,game,"series-s","1920x1080",frames,card??gpu,"mnk","off","120","3600");
        Reject(()=>Plan(),"LMB missing preparation refuses launch");

        // Fake non-executable output and a single native texture header exercise
        // upstream validation without touching real saves, caches or title files.
        string executable = runtime.Executable(build);
        LocalFiles.Text(executable,"test runner");
        var files = new Dictionary<string,string> { ["larp.exe"]=LocalFiles.Hash(executable) };
        foreach (string name in new[]{"larp_runtime.dll","larp_hal.dll"})
        {
            File.Copy(Path.Combine(dir,"tools",name),Path.Combine(dir,name));
            files[name] = LocalFiles.Hash(Path.Combine(dir,name));
        }
        string titleHash = LocalFiles.Hash(title);
        string manifest = Path.Combine(dir,"larp-manifest.json");
        LocalFiles.Save(manifest,new {schema_version=1,flags=new { direct_boot=true },
            input_sha256=new {title_exe=titleHash},output_sha256=files});
        LocalFiles.Text(Path.Combine(dir,"larp-manifest.sha256"),LocalFiles.Hash(manifest)+"  larp-manifest.json");
        LocalFiles.Save(Path.Combine(dir,"moonshot-setup.json"),new {schema_version=1,
            source=new {dir=game,exe_sha256=titleHash},
            conversion=new {source_exe_sha256=titleHash,runtime_sha256=files["larp_runtime.dll"]}});
        string source = Path.Combine(game,"folder","test.ttpf");
        LocalFiles.Text(source,"test texture");
        Check(!runtime.LmbPrepared(build,game),"LMB refuses incomplete texture baking");
        byte[] header = new byte[128];
        "NVTXP001\x01\0\0\0"u8.CopyTo(header);
        header[96] = 1;
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(24),new FileInfo(source).Length);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(32),File.GetLastWriteTimeUtc(source).ToFileTimeUtc());
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(80),header.Length);
        string pack = Path.Combine(dir,"packs","folder","test.txp");
        Directory.CreateDirectory(Path.GetDirectoryName(pack)!);
        File.WriteAllBytes(pack,header);
        Check(runtime.LmbPrepared(build,game),"LMB recognizes a matching manifest and texture pack");
        if (File.Exists(olderArchive))
        {
            var cache = Path.Combine(runtime.CacheFor(build),"compiled.test");
            LocalFiles.Text(cache,"warm");
            runtime.Restore(quiet,default,true);
            Check(runtime.Installed()?.Tag == portable.Tag,"LMB restores the earlier portable installation");
            runtime.Install(pin,larp,game,gpu,quiet,default).GetAwaiter().GetResult();
            Check(runtime.Installed()==build && File.ReadAllText(cache)=="warm" && runtime.LmbPrepared(build,game),
                "LMB reactivation without the ZIP preserves the prepared build, rollback and cache");
            runtime.Restore(quiet,default,true);
            File.Delete(Path.Combine(dir,"tools","larp-baker.exe"));
            Install();
            Check(runtime.Installed()==build && File.ReadAllText(cache)=="warm" && runtime.LmbPrepared(build,game) &&
                runtime.LmbSetup(build,game).FileName==setup.FileName,
                "LMB repairs the inactive build from the exact ZIP before reactivating its prepared output");
        }
        string menu = Path.Combine(runtime.Data,"7952987A","menu_style.ini");
        LocalFiles.Text(menu,"other_option = keep\nconsole = series-x\n");
        var plan = Plan();
        var choices = IniFile.ReadGameSettings(menu);
        Check(plan.ArgumentList.Count==0 && plan.FileName==Path.Combine(dir,"larp.exe") &&
            plan.WorkingDirectory==dir && choices["console"]=="series-s" && choices["stream_budget"]=="3600" &&
            choices["other_option"]=="keep","LMB direct launcher uses native menu settings and preserves other keys");
        var env = plan.Environment;
        Check(env["LARP_GAME_DIR"]==game && env["LARP_DATA_DIR"]==runtime.Data &&
            env["LARP_CACHE_DIR"]==runtime.CacheFor(build) && env["LARP_TTPF_PACKS"]==Path.Combine(dir,"packs") &&
            !env.ContainsKey("LARP_CONFIG") && env["LARP_MOUSE_CAMERA"]=="direct" &&
            !env.ContainsKey("LARP_MNK_BINDINGS"),"LMB keeps the managed data, cache, keyboard and texture paths");
        Check(env["LARP_MFG_UNLOCKER_DLL"]==Path.Combine(CommunityDlssg.Folder(runtime.Root),"winmm.dll") &&
            env["LARP_FRAME_GENERATION"]=="2x","LMB keeps community 2x on RTX 20");
        var official = Plan("community2",new GraphicsCard("GeForce RTX 4080",GpuPlatform.Nvidia,16UL<<30));
        Check(!official.Environment.ContainsKey("LARP_MFG_UNLOCKER_DLL") &&
            official.Environment["LARP_MFG_UNLOCKER"]=="0" && official.Environment["LARP_SM86_FG"]=="0" &&
            official.Environment["LARP_FG_BACKEND"]=="dlss_ngx" &&
            official.Environment["LARP_FRAME_GENERATION"]=="2x","LMB keeps RTX 40 on official DLSS frame generation");
        var off = Plan("off");
        Check(off.Environment["LARP_MFG_UNLOCKER"]=="0" && !off.Environment.ContainsKey("LARP_MFG_UNLOCKER_DLL") &&
            off.Environment["LARP_FRAME_GENERATION"]=="off","LMB disabling frame generation disables both community providers");
        using var trainerClient = OfflinePackageHandler.TrainerClient(packages);
        StoryTrainer.Install(larp,quiet,default,trainerClient,runtime).GetAwaiter().GetResult();
        string mods = Path.Combine(dir,"mods");
        using (var mounted = StoryTrainer.PreparePortable(larp,official))
            Check(mounted!=null && File.Exists(Path.Combine(mods,"ViceHook.dll")) &&
                !Directory.Exists(Path.Combine(runtime.Root,"builds","mods")),"LMB uses the active build's own plugin slot");
        Check(!Directory.Exists(mods),"LMB cleans up its own temporary mount");
        LocalFiles.Text(Path.Combine(mods,"keep.txt"),"keep");
        Reject(()=>StoryTrainer.PreparePortable(larp,official),"LMB protects an existing mods folder");
        Check(File.ReadAllText(Path.Combine(mods,"keep.txt"))=="keep","LMB plugin conflict preserves the user's file");
        LocalFiles.Text(executable,"unexpected output");
        Reject(()=>Plan(),"LMB blocks a changed local executable");
        LocalFiles.Text(executable,"test runner");
        LocalFiles.Text(source,"changed texture bytes");
        Check(!runtime.LmbPrepared(build,game),"LMB rejects stale textures from a different source");

        LocalFiles.Text(Path.Combine(dir,"tools","larp-baker.exe"),"damaged");
        Reject(()=>runtime.LmbSetup(build,game),"LMB refuses a changed setup tool");
        Install();
        Check(runtime.Installed()?.Id==build.Id && File.Exists(pack) && File.Exists(executable) &&
            runtime.LmbSetup(build,game).FileName==setup.FileName,"LMB same-version repair preserves locally prepared files");
    }
}
