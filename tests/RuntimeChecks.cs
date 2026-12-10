using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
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
        var win=new MainWindow(prefs,service,false,home,[new("AMD Radeon RX (fixture)",GpuPlatform.Amd),new("NVIDIA RTX 4080 (fixture)",GpuPlatform.Nvidia)])
            {ShowInTaskbar=false,ShowActivated=false};
        T Field<T>(string name) where T:class => (T)win.FindName(name);
        bool Has(ComboBox box,string term)=>box.Items.Cast<object>().Any(o=>o.ToString()!.Contains(term));
        win.Show();
        var scale=Field<ComboBox>("Upscaler");var framegen=Field<ComboBox>("FrameGen");var choice=Field<ComboBox>("PlatformBox");
        var offline=Field<Button>("OfflineButton");
        Check(offline.IsEnabled && Field<TextBlock>("ChannelCaption").Text=="内置稳定版" &&
            scale.SelectedItem?.ToString()=="AMD FSR" && !Has(scale,"DLSS") && Has(framegen,"FSR") && !Has(framegen,"DLSS") &&
            !Field<ComboBox>("Reflex").IsEnabled,"offline first-run UI and Radeon graphics");
        choice.SelectedItem=choice.Items.Cast<object>().Single(o=>o.ToString()=="NVIDIA");
        Check(Has(scale,"DLSS") && Has(framegen,"DLSS") && Field<ComboBox>("Reflex").IsEnabled,"explicit override on hybrid system");
        choice.SelectedItem=choice.Items.Cast<object>().Single(o=>o.ToString()=="自动识别");
        offline.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WaitUntil(()=>offline.IsEnabled);
        var status=Field<TextBlock>("StatusText").Text;
        Check(status.Contains("已部署") && LocalFiles.VersionAt(root)=="v1.3.0-amd" && Picture.Load(root).Upscaler=="fsr" &&
            Field<Button>("PlayButton").IsEnabled,"actual offline button deploys AMD and saves FSR defaults ("+status+")");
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
        win.Close();app.Shutdown();
    }
    internal static void Run(string home)
    {
        var service=new Releases(Path.Combine(home,"cache"));
        var amd=Releases.BuiltIn(GpuPlatform.Amd);var nv=Releases.BuiltIn(GpuPlatform.Nvidia);
        Check(Releases.Packaged && amd.BuildTag=="v1.3.0-amd" && nv.BuildTag=="v1.3.0","both built-in catalog entries");
        var combined=Release("v1.3.0",false,nv,amd);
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
        string engine=Path.Combine(root,"bin","larp.exe");
        var engineHash=LocalFiles.Hash(engine);
        Check(LocalFiles.VersionAt(root)==amd.BuildTag && engineHash=="31dc46a7a7c46732b7b8bca0a7e2efe91008fc9c763eca566b15e85564d41e4b","deployed AMD runtime matches official build");
        var settings=Path.Combine(root,"options.ini");File.AppendAllText(settings,"\nfsr_fg_version = 3.1\n");
        var launch=Game.Engine(root,game,"series-s","mnk","AMD Radeon");
        Check(launch.Environment["LARP_FSR_FG_VERSION"]=="3.1" && !launch.Environment.ContainsKey("LARP_DLSS_PRESET") &&
            launch.Environment["LARP_MOUSE_CAMERA"]=="direct","native AMD launch arguments and FSR version");
        LocalFiles.Text(Path.Combine(root,"cache","before.txt"),"AMD cache");
        LocalFiles.Text(Path.Combine(root,"data","user-file"),"user data");
        installer.Install(n,nv,game,Progress,Token).GetAwaiter().GetResult();
        Check(installer.RollbackVersion()==amd.BuildTag && LocalFiles.VersionAt(root)==nv.BuildTag &&
            !File.Exists(Path.Combine(root,"cache","before.txt")) && LocalFiles.Hash(engine)=="486050ec3b81a4688138f298db549116249ffe67e558eeb55b51638903c4115c","switch to original NVIDIA runtime with separate shader cache");
        Check(Game.Engine(root,game,"series-s","mnk","NVIDIA GeForce RTX 2080 Ti").Environment["LARP_DLSS_PRESET"]=="K","existing RTX 20 settings retained");
        var picture=Picture.Load(root);
        foreach(var invalid in new[]{"0","-1","59","60.5","061","1001","uncap","100\n120"})
            Check(!FrameRates.Valid(invalid),"reject unsupported frame rate "+invalid.Replace("\n","/"));
        foreach(var hz in new[]{"61","120","144","173","240","1000"})
        {
            (picture with {Fps=hz}).Store(root);
            var high=Game.Engine(root,game,"series-s","mnk","RTX 2080 Ti");
            Check(Picture.Load(root).Fps==hz && high.Environment["LARP_FRAME_RATE"]==hz && HighFpsRuntime.IsEngine(root,high.FileName) &&
                IniFile.Read(Path.Combine(root,"options.ini"),"")["frame_rate"]=="60","high-rate round trip, NVIDIA clock and compatible stock scripts at "+hz);
        }
        var highPath=Game.Engine(root,game,"series-s","mnk","RTX 2080 Ti").FileName;
        HighFpsRuntime.Prepare(root);
        string shadow=Path.GetDirectoryName(highPath)!;
        Check(File.Exists(Path.Combine(shadow,"D3D12","D3D12Core.dll")) && Directory.EnumerateFiles(Path.Combine(shadow,"shader-replace")).Any() &&
            LocalFiles.Hash(highPath)!=LocalFiles.Hash(engine),"high-refresh executable with render dependencies in separate bin");
        File.WriteAllText(highPath,"incomplete");
        HighFpsRuntime.Prepare(root);
        Check(new FileInfo(highPath).Length>1_000_000 && LocalFiles.Hash(engine)=="486050ec3b81a4688138f298db549116249ffe67e558eeb55b51638903c4115c",
            "high-refresh engine repaired without changing stock binary");
        try { (picture with {Fps="40"}).Store(root,saveLanguage:()=>throw new IOException("test")); }
        catch(IOException) { }
        Check(Picture.Load(root).Fps=="1000","frame cap rolls back if another settings write fails");
        (picture with {Fps="40"}).Store(root);
        Check(Picture.Load(root).Fps=="40" && Game.Engine(root,game,"series-x","mnk","RTX 2080 Ti").FileName==engine &&
            IniFile.Read(Path.Combine(root,"options.ini"),"")["frame_rate"]=="40","legacy cap restores original NVIDIA engine and original .cmd value");
        installer.Rollback();
        Check(LocalFiles.Hash(engine)==engineHash && File.Exists(Path.Combine(root,"cache","before.txt")) &&
            File.ReadAllText(Path.Combine(root,"data","user-file"))=="user data","rollback restores Radeon runtime/cache and keeps user data");
        var cards=GraphicsAdapters.Detect();
        Console.WriteLine("Host DXGI: "+string.Join(", ",cards.Select(c=>c.Name)));
        using(var sensors=new HardwareSensors(GpuPlatform.Amd))Check(sensors.Read().Length>0,"Radeon monitoring degrades gracefully when a driver or metric is missing");
        using(var sensors=new HardwareSensors(GpuPlatform.Nvidia))Check(sensors.Read().Length>0,"NVIDIA monitoring still produces output");
        Ui(home,game,service);
    }
}
