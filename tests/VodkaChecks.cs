using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using LarpManager;

internal static class VodkaChecks
{
    static readonly GraphicsCard Old = new("NVIDIA GeForce RTX 2080 Ti", GpuPlatform.Nvidia);
    static readonly GraphicsCard Ada = new("NVIDIA GeForce RTX 4080", GpuPlatform.Nvidia);
    static readonly GraphicsCard Blackwell = new("NVIDIA GeForce RTX 5070", GpuPlatform.Nvidia);
    static readonly GraphicsCard Radeon = new("AMD Radeon RX 7900 XTX", GpuPlatform.Amd);
    sealed class Quiet : IProgress<WorkProgress> { public void Report(WorkProgress p) { } }
    sealed class Source : HttpMessageHandler
    {
        public string Tag = "v0.5.5";
        public byte[] Zip = Package();
        public string Digest => Convert.ToHexString(SHA256.HashData(Zip)).ToLowerInvariant();
        public bool Corrupt;
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Requests++;
            var uri = req.RequestUri!;
            if (uri.Host == "api.github.com" && uri.AbsolutePath == "/repos/skuza-oss/vodka/releases/latest")
            {
                var assets = new[]{ new { name="vodka-win64.zip",size=Zip.Length,id=1,digest="sha256:"+Digest } };
                var text=JsonSerializer.Serialize(new{tag_name=Tag,draft=false,prerelease=false,published_at="2026-12-11T07:00:00Z",assets});
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(text)});
            }
            if (!uri.AbsolutePath.Contains("/skuza-oss/vodka/releases/")) throw new Exception("Wrong release repository: "+uri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(Corrupt ? [0] : Zip)});
        }
    }
    static byte[] Package()
    {
        using var stream=new MemoryStream();
        using (var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
        {
            foreach(string name in new[]{"vodka.exe","shader-replace/example.dxil","scripts/get-runtimes.ps1","RTX40MFG-UI.ini"})
            {
                using var file=new StreamWriter(zip.CreateEntry(name).Open());
                if(name.EndsWith(".ps1")) file.Write("""
                    param([string]$Destination,[string[]]$Components)
                    $names=@('D3D12\D3D12Core.dll','dlss\nvngx_dlss.dll','fsr\amd_fidelityfx_loader_dx12.dll','fsr\amd_fidelityfx_upscaler_dx12.dll','fsr\amd_fidelityfx_framegeneration_dx12.dll','streamline\sl.interposer.dll','streamline\nvngx_dlssg.dll','streamline\sl.common.dll','streamline\sl.dlss_g.dll','streamline\sl.reflex.dll','streamline\sl.pcl.dll','SDL3.dll')
                    if ($Components -contains 'MFG') {$names+='mfg\MFGUnlocker.dll'}
                    foreach ($name in $names) {
                        $path=Join-Path $Destination $name
                        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path)) | Out-Null
                        [IO.File]::WriteAllText($path,'test')
                    }
                    """);
                else file.Write("test");
            }
        }
        return stream.ToArray();
    }
    static void Check(bool ok,string name)
    {
        if(!ok)throw new Exception("FAIL "+name);
        Console.WriteLine("PASS "+name);
    }
    static void Reject(Action action,string name)
    {
        try{action();}catch(Exception e) when(e is IOException or InvalidDataException or OperationCanceledException){Check(true,name);return;}
        throw new Exception("Unexpected success: "+name);
    }
    public static void Run(string home)
    {
        var source=new Source();
        using var http=new HttpClient(source);
        var service=new Releases(home,http);
        string root=Path.Combine(home,"Vodka"), larp=Path.Combine(home,"Larp"), game=Path.Combine(home,"Game");
        Directory.CreateDirectory(larp);Directory.CreateDirectory(game);File.WriteAllText(Path.Combine(game,LocalFiles.GameExe),"copy");
        var runtime=new VodkaRuntime(root,service.Feed);
        var quiet=new Quiet();
        Check(!VodkaRuntime.ValidTag("../v1.2.3") && !VodkaRuntime.ValidTag("v1.2.3-beta") && VodkaRuntime.ValidTag(source.Tag),"stable release tag boundary");
        Check(VodkaRuntime.Card([Radeon])==null && VodkaRuntime.Card([new("GeForce GTX 1080",GpuPlatform.Nvidia)])==null,"AMD and GTX compatibility gate");
        Check(VodkaRuntime.Card([Old,Blackwell,Ada])==Ada,"mixed RTX machines restrict generation to native");
        Reject(()=>new VodkaRuntime(game,service.Feed).ValidateLocation(larp,game),"game directory protected");
        Reject(()=>new VodkaRuntime(Path.Combine(larp,"data"),service.Feed).ValidateLocation(larp,game),"LARP child excluded");
        Reject(()=>new VodkaRuntime(home,service.Feed).ValidateLocation(larp,game),"parent excluded");
        Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"personal.txt"),"user");
        Reject(()=>runtime.ValidateLocation(larp,game),"unknown nonempty directory excluded");
        File.Delete(Path.Combine(root,"personal.txt"));
        string unsafeZip=Path.Combine(home,"invalid.zip");
        using(var z=ZipFile.Open(unsafeZip,ZipArchiveMode.Create))z.CreateEntry("../escape");
        Reject(()=>VodkaRuntime.Extract(unsafeZip,root,default),"archive traversal rejected");
        var offer=runtime.Latest(default).GetAwaiter().GetResult();
        Check(offer.Sha256==source.Digest && offer.Tag==source.Tag,"official platform asset and digest");
        runtime.Install(offer,larp,game,Old,quiet,default).GetAwaiter().GetResult();
        var first=runtime.Installed()!;
        Check(runtime.Ready(first) && first.LegacyFrames && File.Exists(Path.Combine(runtime.BuildPath(first),"mfg","MFGUnlocker.dll")),"complete RTX 20 deployment");
        var d3d=Path.Combine(runtime.BuildPath(first),"D3D12");
        var redirected=Path.Combine(home,"externalD3D12");
        Directory.Move(d3d,redirected);
        SaveJunction.Create(d3d,redirected);
        try
        {
            Reject(()=>runtime.Ready(first),"redirected runtime directory cannot be launched");
            Check(!new VodkaRuntime(d3d,service.Feed).Managed,"unrelated links without an installation marker do not block LARP saves");
        }
        finally { Directory.Delete(d3d,false); Directory.Move(redirected,d3d); }
        int requests=source.Requests;
        string editable=Path.Combine(runtime.BuildPath(first),"RTX40MFG-UI.ini");
        LocalFiles.Text(editable,"personal");
        runtime.Install(null,larp,game,Old,quiet,default).GetAwaiter().GetResult();
        runtime.Install(offer,larp,game,Old,quiet,default).GetAwaiter().GetResult();
        Check(source.Requests==requests && runtime.Installed()==first && File.ReadAllText(editable)=="personal","repeated healthy repair works offline and preserves the active build");
        string dependency=Path.Combine(runtime.BuildPath(first),"streamline","sl.common.dll");
        File.WriteAllText(dependency,"");
        Check(!runtime.Ready(first),"empty Streamline dependency blocks launch");
        File.Delete(dependency);
        Check(!runtime.Ready(first),"missing Streamline dependency blocks launch");
        File.WriteAllText(dependency,"xxxx");
        runtime.Install(null,larp,game,Old,quiet,default).GetAwaiter().GetResult();
        first=runtime.Installed()!;
        Check(source.Requests>requests && runtime.Ready(first) && File.ReadAllText(Path.Combine(runtime.BuildPath(first),"streamline","sl.common.dll"))=="test","same-size damaged dependency triggers verified repair");
        string inventory=Path.Combine(runtime.BuildPath(first),".oneclick-files.json");
        var files=LocalFiles.Read<Dictionary<string,string>>(inventory);
        var layout=Path.Combine(runtime.BuildPath(first),"RTX40MFG-UI-layout.ini");
        LocalFiles.Text(layout,"custom layout");
        string extra=Path.Combine(runtime.BuildPath(first),"dlss","extra.dll");
        LocalFiles.Text(extra,"unrelated");
        files[@"dlss\broken."]=files["SDL3.dll"];
        files[@"dlss\extra.dll"]=LocalFiles.Hash(extra);
        LocalFiles.Save(inventory,files);
        runtime.Install(offer,larp,game,Old,quiet,default).GetAwaiter().GetResult();
        first=runtime.Installed()!;
        Check(runtime.Ready(first) && !File.Exists(Path.Combine(runtime.BuildPath(first),"dlss","extra.dll")) &&
            File.ReadAllText(Path.Combine(runtime.BuildPath(first),"RTX40MFG-UI-layout.ini"))=="custom layout",
            "malformed dependency path cannot block repair, inject extra files or reset the MFG layout");
        string userSave=Path.Combine(runtime.Data,"save"),cache=Path.Combine(runtime.Cache,"shader");
        LocalFiles.Text(userSave,"progress");LocalFiles.Text(cache,"compiled");
        var sentinel=Path.Combine(runtime.BuildPath(first),"my-file.txt");LocalFiles.Text(sentinel,"custom");
        var customized=Path.Combine(runtime.BuildPath(first),"shader-replace","example.dxil");LocalFiles.Text(customized,"custom shader");
        string oldUltrawide=Path.Combine(runtime.BuildPath(first),"ultrawide","uw-options.ini");LocalFiles.Text(oldUltrawide,"custom fov");
        source.Tag="v0.5.6";var updated=runtime.Latest(default).GetAwaiter().GetResult();
        source.Corrupt=true;
        Reject(()=>runtime.Install(updated,larp,game,Ada,quiet,default).GetAwaiter().GetResult(),"corrupt update rejected");
        Check(runtime.Installed()==first && runtime.Ready(first),"failed update leaves playable build");
        source.Corrupt=false;
        using(var cancelled=new CancellationTokenSource())
        {
            cancelled.Cancel();
            Reject(()=>runtime.Install(updated,larp,game,Ada,quiet,cancelled.Token).GetAwaiter().GetResult(),"cancellation before activation");
        }
        runtime.Install(updated,larp,game,Ada,quiet,default).GetAwaiter().GetResult();
        var second=runtime.Installed()!;
        Check(second.Tag==updated.Tag && runtime.Ready(second) && !second.LegacyFrames && !Directory.Exists(Path.Combine(runtime.BuildPath(second),"mfg")),"RTX 40 official-only dependency installation");
        Check(File.ReadAllText(userSave)=="progress" && File.ReadAllText(cache)=="compiled" && File.Exists(sentinel) && File.ReadAllText(customized)=="custom shader" &&
            File.ReadAllText(Path.Combine(runtime.BuildPath(second),"ultrawide","uw-options.ini"))=="custom fov","save, cache, custom files and ultrawide settings survive update");
        Reject(()=>runtime.Install(offer,larp,game,Ada,quiet,default).GetAwaiter().GetResult(),"older release cannot replace active build");
        string? inherited=Environment.GetEnvironmentVariable("LARP_MFG_UNLOCKER");
        try
        {
            Environment.SetEnvironmentVariable("LARP_MFG_UNLOCKER","inherited");
            var newer=runtime.Command(second,game,"series-x","2560x1600","community4",Ada);
            Check(!newer.Environment.ContainsKey("LARP_MFG_UNLOCKER") && newer.Environment["LARP_FRAME_GENERATION"]=="2x" &&
                newer.Environment["LARP_FRAME_GENERATOR"]=="dlss" && newer.Environment["LARP_RESOLUTION"]=="2560x1600" &&
                newer.ArgumentList.SequenceEqual(new[]{"run",Path.Combine(game,LocalFiles.GameExe),"--execute","--console","series-x"}),"40 series native launch and CLI routes");
            var newest=runtime.Command(second,game,"series-s","ultrawide","community4",Blackwell);
            Check(newest.Environment["LARP_FRAME_GENERATION"]=="4x" && newest.Environment["LARP_ULTRAWIDE"]=="1" &&
                !newest.Environment.ContainsKey("LARP_MFG_UNLOCKER"),"50 series native 4x and ultrawide");
            var older=runtime.Command(first,game,"series-s","auto","community2",Old);
            Check(older.Environment["LARP_MFG_UNLOCKER"]==Path.Combine(runtime.BuildPath(first),"mfg","MFGUnlocker.dll") &&
                older.Environment["LARP_DATA_DIR"]==runtime.Data && older.Environment["LARP_CACHE_DIR"]==runtime.Cache &&
                older.Environment["LARP_MNK_BINDINGS"]==Path.Combine(runtime.Data,"bindings.ini"),"legacy provider, saves, cache and bindings isolated");
            Check(!runtime.Command(first,game,"series-s","auto","fsr2",Old).Environment.ContainsKey("LARP_MFG_UNLOCKER") &&
                runtime.Command(first,game,"series-s","auto","off",Ada).Environment["LARP_FRAME_GENERATION"]=="off","off and FSR do not load community provider");
        }
        finally{Environment.SetEnvironmentVariable("LARP_MFG_UNLOCKER",inherited);}
        string prefsFile=Path.Combine(home,"preferences.json");
        File.WriteAllText(prefsFile,"null");
        Check(Preferences.Load(home).Engine=="larp" && File.ReadAllText(prefsFile)=="null","null preferences recover to defaults without overwriting the original");
        LocalFiles.Text(prefsFile,JsonSerializer.Serialize(new{InstallRoot=larp,GameDir=game,Console="series-x",Input="auto"}));
        var prefs=LocalFiles.Read<Preferences>(prefsFile);
        Check(prefs.Engine=="larp","old preferences default to LarpCity");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var window=new MainWindow(prefs,service,false,home,[Ada]);
        var combo=(ComboBox)window.FindName("EngineBox"); var tabs=(TabControl)window.FindName("Tabs");
        combo.SelectedIndex=1;
        var saved=LocalFiles.Read<Preferences>(prefsFile);
        Check(saved.Engine=="vodka" && saved.Console=="series-x" && saved.Input=="auto" && tabs.SelectedItem==window.FindName("VodkaTab") &&
            ((TabItem)window.FindName("SavesTab")).Visibility==Visibility.Visible &&
            ((Button)window.FindName("PlayButton")).IsEnabled,"engine switch persists without touching LARP settings and selects playable runtime");
        combo.SelectedIndex=0;
        Check(tabs.Visibility==Visibility.Visible && LocalFiles.Read<Preferences>(prefsFile).Engine=="larp","switch back restores LARP UI");
        window.Close();
        prefs.Platform="amd";
        var mixed=new MainWindow(prefs,service,false,home,[Radeon,Ada]);
        var switcher=(ComboBox)mixed.FindName("EngineBox"); var header=(TextBlock)mixed.FindName("GpuLabel");
        switcher.SelectedIndex=1;
        Check(header.Text.Contains("4080"),"VODKA displays its RTX device on a mixed system");
        switcher.SelectedIndex=0;
        Check(header.Text.Contains("7900"),"returning to LARP restores its selected Radeon device");
        mixed.Close();
        using (var observer=Process.GetCurrentProcess())
        {
            Check(!GameWindow.HasRenderedFrame("Americas 60 fps 0 draws/frame") && GameWindow.HasRenderedFrame("Americas 54 fps 1,024 draws/frame"),
                "zero draw frames do not announce a rendered game window");
            Check(!GameWindow.WaitForGame(observer,default,TimeSpan.Zero).GetAwaiter().GetResult(),"a live process without a rendered window is reported as waiting");
            Reject(()=>GameWindow.WaitForGame(observer,new CancellationToken(true)).GetAwaiter().GetResult(),"closing launcher cancels observation without stopping the game");
        }
        using (var exited=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/c exit 7") { UseShellExecute=false, CreateNoWindow=true })!)
        {
            exited.WaitForExit();
            try { GameWindow.WaitForGame(exited).GetAwaiter().GetResult(); throw new Exception("early exit accepted"); }
            catch(IOException ex) { Check(ex.Message.Contains("7"),"early exit reports the actual process exit code"); }
        }
        prefs.Engine="vodka";var amdWindow=new MainWindow(prefs,service,false,home,[Radeon]);
        Check(!((Button)amdWindow.FindName("PlayButton")).IsEnabled && !((Button)amdWindow.FindName("InstallButton")).IsEnabled &&
            ((TextBlock)amdWindow.FindName("ReleaseNote")).Text.Contains("RTX"),"unsupported hardware explains available engine and blocks launch");
        amdWindow.Close(); app.Shutdown();
        LocalFiles.Text(Path.Combine(root,"active.json"),"{}");
        Check(runtime.ReadInstalled(out bool damaged)==null && damaged,"unreadable activation receipt allows repair");
        runtime.Install(updated,larp,game,Ada,quiet,default).GetAwaiter().GetResult();
        Check(runtime.Ready(runtime.Installed()) && File.ReadAllText(userSave)=="progress","repair recovers a damaged receipt while preserving progress");
    }
}
