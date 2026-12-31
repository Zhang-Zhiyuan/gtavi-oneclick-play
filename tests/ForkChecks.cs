using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using LarpManager;

internal static partial class UpdateChecks
{
    static async Task CommunityFeeds(string home)
    {
        foreach (var key in new[]{"continued","anachronic"})
        {
            var pin=VodkaRuntime.Baseline(key)!;
            string repo=VodkaRuntime.Source(key), tag=key=="continued"?"vodka-continued-"+pin.Tag[1..]:pin.Tag;
            string release=$"https://git.gtahub.st/{repo}/releases", api=$"https://git.gtahub.st/api/v1/repos/{repo}/releases/latest";
            string zip=$"{release}/download/{tag}/{pin.Name}", sums=$"{release}/download/{tag}/SHA256SUMS.txt";
            string mirror=$"https://lucia.st/git/{repo}/{tag}/22/SHA256SUMS.txt";
            string redirect=mirror, raw=tag, file=zip, sha=pin.Sha256;
            bool draft=false, pre=false;
            var handler=new Stub(r=>r.RequestUri!.AbsoluteUri switch
            {
                var url when url==api=>Body(JsonSerializer.Serialize(new {
                    tag_name=raw,draft,prerelease=pre,published_at="2026-12-29T18:00:00Z",
                    html_url=release+"/tag/"+raw,
                    assets=new[]{new {name=pin.Name,id=pin.Id,size=pin.Bytes,browser_download_url=file},
                        new {name="SHA256SUMS.txt",id=22L,size=100L,browser_download_url=sums}}
                })),
                var url when url==sums=>new HttpResponseMessage(HttpStatusCode.Found){Headers={Location=new Uri(redirect)}},
                var url when url==mirror=>Body(sha+"  "+pin.Name+"\n"),
                _=>throw new Exception("unexpected request "+r.RequestUri)
            });
            using var client=new HttpClient(handler);
            var feed=new GitHubReleases(client);
            var runtime=new VodkaRuntime(Path.Combine(home,key),feed,key);
            var latest=await runtime.Latest(default);
            Check(latest.Tag==pin.Tag && latest.Sha256==pin.Sha256 && latest.Bytes==pin.Bytes && latest.Name==pin.Name &&
                GitHubReleases.DownloadUrl(repo,latest.Tag,latest.Name)==zip,key+" validates the release, normalized tag and matching CDN path");
            async Task Denied(string reason)
            {
                try{await runtime.Latest(default);}
                catch(InvalidDataException){Check(true,key+" rejects "+reason);return;}
                throw new Exception(key+" accepted "+reason);
            }
            redirect=mirror.Replace("/22/","/23/");await Denied("a different CDN attachment");
            redirect=mirror.Replace(repo,"other/repo");await Denied("a different CDN repository");
            redirect=mirror.Replace("lucia.st","example.com");await Denied("a foreign redirect");
            redirect=mirror; file=zip+".bak";await Denied("substituted asset URL");
            file=zip; pre=true;await Denied("preview"); pre=false;
            draft=true;await Denied("draft"); draft=false;
            raw=tag+"-rc.1";await Denied("an unmarked RC");
            raw=key=="continued"?pin.Tag:"vodka-continued-"+pin.Tag[1..];await Denied("mixed fork tags");
            raw=tag; sha=Hash;await Denied("a repacked known release");
        }
    }
}

internal static partial class VodkaChecks
{
    static readonly string[] ForkIds=["continued","anachronic","clancy"];

    static void ForkChoices(ComboBox engines, string home, MainWindow window)
    {
        T UI<T>(string name) where T:class => (T)window.FindName(name);
        var defaults=Preferences.Load(home);
        var copy=defaults.WithProfiles();
        foreach (var id in ForkIds.Append("reborn"))
        {
            string name=VodkaRuntime.NameFor(id);
            engines.SelectedItem=engines.Items.Cast<object>().Single(item=>item.ToString()==name);
            var saved=Preferences.Load(home);
            var profile=saved.Profile(id);
            Check(engines.SelectedItem!.ToString()==name && saved.Engine==id &&
                profile.VodkaRoot==Path.Combine(home,name) && saved.VodkaRoot==defaults.VodkaRoot,
                id+" switch persists an independent engine directory");
            copy.Profile(id).VodkaFps="180";
            Check(defaults.Profile(id).VodkaFps!="180" && copy.VodkaFps!="180",id+" copy edits are isolated");
            Check(UI<TextBlock>("OnlineVersion").Text==VodkaRuntime.Baseline(id)!.Tag &&
                UI<Button>("VodkaOfflineButton").Visibility==Visibility.Collapsed &&
                UI<Button>("VodkaZipButton").IsEnabled && UI<Button>("InstallButton").IsEnabled &&
                !UI<Button>("PlayButton").IsEnabled,id+" independent ZIP and deploy actions");
            Check((UI<CheckBox>("VodkaGuide").Visibility==Visibility.Visible)==(id!="clancy") &&
                (UI<StackPanel>("VodkaLazyPanel").Visibility==Visibility.Visible)==(id is "continued" or "reborn") &&
                (UI<Grid>("RendererPanel").Visibility==Visibility.Visible)==(id=="continued") &&
                (UI<Button>("AnachronicSetupButton").Visibility==Visibility.Visible)==(id=="anachronic") &&
                (UI<ComboBox>("StreamBudget").Items.Cast<object>().Any(i=>i.ToString()!.Contains("1500")))==(id!="clancy"),
                id+" only shows supported controls");
            Check(VodkaRuntime.IsWorker("--run-"+id) && !VodkaRuntime.IsWorker("--run-"+id+".exe"),
                id+" dispatches only known launch requests");
            if (id=="continued")
            {
                var box=UI<ComboBox>("RendererBox");
                Check(box.SelectedIndex==0 && UI<TextBlock>("RendererHint").Text.Contains("经典"), "Legacy is the default for Continued");
                box.SelectedIndex=1;
                Check(UI<TextBlock>("RendererHint").Text.Contains("着色器"), "Native selection explains first-run preparation");
            }
        }
        Check(!Preferences.Load(home).ContinuedNative,"switching to another engine does not commit an unsaved Native selection");
        engines.SelectedItem=engines.Items.Cast<object>().Single(item=>item.ToString()==VodkaRuntime.NameFor("continued"));
        Check(UI<ComboBox>("RendererBox").SelectedIndex==1,"Continued retains its own renderer draft after an engine switch");
        var store=typeof(MainWindow).GetMethod("StorePreferences",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        store.Invoke(window,[true]);
        Check(Preferences.Load(home).ContinuedNative,"saving Continued persists the Native renderer");
        UI<ComboBox>("RendererBox").SelectedIndex=0;
        store.Invoke(window,[true]);
        Check(!Preferences.Load(home).ContinuedNative,"saving Legacy clears the Native renderer");
        Check(VodkaRuntime.Unsupported(Radeon,"anachronic")!=null &&
            VodkaRuntime.Unsupported(Radeon,"clancy")==null && VodkaRuntime.Unsupported(Radeon,"continued")==null,
            "RTX-only Anachronic cannot start on Radeon");
    }

    internal static async Task ForkLive(string home)
    {
        var service=new Releases(home);
        foreach(string id in ForkIds.Append("reborn"))
        {
            var runtime=new VodkaRuntime(Path.Combine(home,id),service.Feed,id);
            var latest=await runtime.Latest(default);
            string file=await service.Feed.Download(VodkaRuntime.Source(id),latest,Path.Combine(home,latest.Name),new Quiet(),default);
            Check(new FileInfo(file).Length==latest.Bytes && LocalFiles.Hash(file)==latest.Sha256,
                id+" current stable Windows ZIP from release source "+latest.Tag);
        }
    }

    internal static void ForkPackages(string home, string packages)
    {
        string root=Path.Combine(home,"Larp"),game=Path.Combine(home,"Game");
        LocalFiles.Text(Path.Combine(root,LocalFiles.PrivateFolder,"manager.json"),"{}");
        LocalFiles.Text(Path.Combine(root,"controls.ini"),"profile = custom\nmove_up = Y\n");
        LocalFiles.Text(Path.Combine(game,LocalFiles.GameExe),"fixture");
        using var http = new HttpClient(new OfflinePackageHandler(packages));
        var service=new Releases(home,http);
        var quiet=new Quiet();
        var links=new List<string>();
        try
        {
            foreach(var id in ForkIds)
            {
                var runtime=new VodkaRuntime(Path.Combine(home,id),service.Feed,id);
                var pin=VodkaRuntime.Baseline(id)!;
                string archive=Path.Combine(packages,id,pin.Name);
                if (!File.Exists(archive)) archive=Path.Combine(packages,pin.Name);
                void Install()=>runtime.Install(pin,root,game,Old,quiet,default,archive).GetAwaiter().GetResult();
                Install();
                var active=runtime.Installed()!;
                Check(runtime.Managed && runtime.Ready(active) && active.ArchiveHash==pin.Sha256,id+" installs verified package");
                Reject(()=>new VodkaRuntime(runtime.Root,service.Feed).ValidateLocation(root,game),id+" prevents original VODKA overwrite");
                SharedSaves.Connect(root,runtime,game,default);
                string profile=NativeSaves.Profile(runtime.Root);
                links.Add(profile);
                Check(new DirectoryInfo(profile).LinkTarget==NativeSaves.Profile(root),id+" shares only game progress");
                var bindings=VodkaBindings.ApplyLocked(root,runtime,"auto",true);
                Check(File.ReadAllText(bindings).StartsWith(VodkaBindings.Header) &&
                    bindings.EndsWith(id=="clancy"?"-controls.ini":"-bindings.ini"),id+" uses the correct key file format");
                if(id=="anachronic")
                {
                    var setup=runtime.AnachronicSetup(active,game);
                    var dir=runtime.BuildPath(active);
                    Check(setup.FileName==Path.Combine(dir,"Anachronic.exe") && setup.ArgumentList.Count==0 &&
                        !runtime.AnachronicPrepared(active,game) && !File.ReadAllText(Path.Combine(dir,"launcher.json")).Contains("accepted"),
                        "setup leaves the license decision to the user");
                    Reject(()=>runtime.Command(active,game,"series-x","1920x1080","off",Old),"blocked launch before preparation");
                    string config=Path.Combine(dir,"launcher.json");
                    foreach(string damaged in new[]{"{", "{\"accepted\":false,\"accepted\":true}", new string('x',1024*1024+1)})
                    {
                        LocalFiles.Text(config,damaged);
                        Reject(()=>runtime.AnachronicSetup(active,game),"damaged setup config needs explicit recovery");
                        Check(File.ReadAllText(config)==damaged && !runtime.AnachronicPrepared(active,game),
                            "declining recovery leaves config unchanged");
                        runtime.AnachronicSetup(active,game,recoverInvalidConfig:true);
                        var fresh=LocalFiles.Read<Dictionary<string,string>>(config);
                        Check(fresh.Count==1 && fresh["game"]==game &&
                            Directory.EnumerateFiles(dir,"launcher.json.*.invalid").Any(f=>File.ReadAllText(f)==damaged),
                            "setup recovery keeps the original and never grants consent");
                    }
                    // Simulated result in the test directory. No third-party installer or game runs here.
                    LocalFiles.Save(Path.Combine(dir,"launcher.json"),new {game,accepted=true,made=pin.Tag[1..]});
                    foreach (string leaf in new[]{ "larp.exe","render.pack",@"D3D12\D3D12Core.dll",@"dlss\nvngx_dlss.dll",@"dlss\nvngx_dlssd.dll",
                        @"streamline\sl.interposer.dll",@"streamline\sl.common.dll",@"streamline\sl.dlss.dll",@"streamline\sl.dlss_g.dll",
                        @"streamline\sl.reflex.dll",@"streamline\sl.pcl.dll",@"streamline\nvngx_dlss.dll",@"streamline\nvngx_dlssg.dll" })
                        LocalFiles.Text(Path.Combine(dir,"bin",leaf),"fixture");
                    Check(runtime.AnachronicPrepared(active,game) && !runtime.AnachronicPrepared(active,root),
                        "Anachronic confirms preparation for the selected game only");
                }
                var cmd=runtime.Command(active,game,"series-x","1920x1080",id=="anachronic"?"off":"community2",Old,"auto");
                var prefix=id=="clancy"?"CLANCY_":"LARP_";
                if (id=="clancy")
                    Check(cmd.Environment.TryGetValue("CLANCY_SDL_PATH",out var sdl) && sdl!=null &&
                        File.Exists(Path.Combine(sdl,"SDL3.dll")),"Clancy loads SDL from the installed controller runtime directory");
                Check(cmd.FileName==runtime.Executable(active) && cmd.Environment[prefix+"DATA_DIR"]==runtime.Data &&
                    cmd.Environment[prefix+"CACHE_DIR"]==runtime.CacheFor(active),id+" uses separate cache and data paths");
                if(id!="anachronic") Check(cmd.Environment[prefix+"FRAME_GENERATION"]=="2x" &&
                    cmd.Environment[prefix+"FRAME_GENERATOR"]=="dlss",id+" Turing 2x plan");
                foreach(var card in new[]{Ada,Blackwell})
                {
                    var env=runtime.Command(active,game,"series-s","1920x1080","community2",card,"pad").Environment;
                    Check(env[prefix+"FRAME_GENERATOR"]=="dlss" && env[prefix+"FRAME_GENERATION"]=="2x" &&
                        !env.ContainsKey(prefix+"MFG_UNLOCKER_DLL") && (!env.TryGetValue(prefix+"MFG_UNLOCKER", out var unlocker) || unlocker=="0") &&
                        !env.ContainsKey("LARP_PC_FG_HELPER"),id+" official only "+card.Name);
                }
                Install();
                Check(runtime.Installed()?.Id==active.Id,id+" verifies without reinstalling");
                if (id is "anachronic" or "clancy")
                {
                    runtime.Install(pin,root,game,Ada,quiet,default,archive).GetAwaiter().GetResult();
                    Check(runtime.Installed()?.Id==active.Id && (id!="anachronic" || runtime.AnachronicPrepared(active,game)),
                        id+" verification preserves prepared files when changing from RTX 20 to RTX 40");
                    var prior=active with { LegacyFrames=false };
                    LocalFiles.Save(Path.Combine(runtime.Root,"active.json"),prior);
                    Install();
                    Check(runtime.Installed()?.Id==active.Id && runtime.FrameIssue(prior,"community2")==null &&
                        (id!="anachronic" || runtime.AnachronicPrepared(prior,game)),
                        id+" previous official-only installation can resolve its external provider on RTX 20");
                }
                if (id=="clancy")
                {
                    string dir=runtime.BuildPath(active);
                    string shaders=Path.Combine(dir,@"bin\shader-replace");
                    Directory.Move(shaders,shaders+".test");
                    Check(!runtime.Ready(active),"Clancy cannot launch when its shader directory is missing");
                    string empty=Path.Combine(shaders,"empty.dxil");
                    LocalFiles.Text(empty,"");
                    Check(!runtime.Ready(active),"Clancy rejects an empty shader set");
                    File.Delete(empty);
                    Directory.Delete(shaders);
                    Directory.Move(shaders+".test",shaders);
                    string list=Path.Combine(dir,".oneclick-files.json");
                    var files=LocalFiles.Read<Dictionary<string,string>>(list);
                    LocalFiles.Save(list,files.Where(p=>!p.Key.EndsWith(".dxil",StringComparison.OrdinalIgnoreCase))
                        .ToDictionary(p=>p.Key,p=>p.Value));
                    Install();
                    Check(runtime.Installed()?.Id!=active.Id && runtime.Ready(runtime.Installed()),
                        "Clancy repairs a manifest without shader entries");
                }
            }
        }
        finally
        {
            foreach(var path in links)
                if(new DirectoryInfo(path).LinkTarget==NativeSaves.Profile(root)) Directory.Delete(path,false);
        }
    }
}
