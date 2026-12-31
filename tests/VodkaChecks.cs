using System.IO.Compression;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LarpManager;

internal static partial class VodkaChecks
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
        public bool Offline;
        public HttpStatusCode? Restriction;
        public int RestrictedRequests;
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Requests++;
            var uri = req.RequestUri!;
            if (Offline || uri.AbsolutePath.Contains("/"+GitHubReleases.Launcher+"/"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if (Restriction is {} restriction)
            {
                RestrictedRequests++;
                return Task.FromResult(new HttpResponseMessage(restriction));
            }
            if (uri.Host == "git.vodka.build" && uri.AbsolutePath == "/api/v1/repos/skuza/vodka/releases/latest")
            {
                var assets = new[]{ new { name="vodka-win64.zip",size=Zip.Length,id=1 } };
                var text=JsonSerializer.Serialize(new{tag_name=Tag,draft=false,prerelease=false,published_at="2026-12-11T07:00:00Z",assets});
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(text)});
            }
            var release = $"https://git.vodka.build/skuza/vodka/releases/download/{Tag}/";
            if (uri.AbsoluteUri == release+"SHA256SUMS.txt")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent($"{Digest}  vodka-win64.zip\n")});
            if (uri.AbsoluteUri != release+"vodka-win64.zip" && uri.AbsoluteUri != $"https://download.vodka.build/{Tag}/vodka-win64.zip")
                throw new Exception("Wrong release repository: "+uri);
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

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern uint GetPrivateProfileInt(string section, string key, int fallback, string path);

    static void CommunityMenu(string home, VodkaRuntime runtime, VodkaBuild build, string game)
    {
        string folder = Directory.CreateDirectory(Path.Combine(home, "MFG test")).FullName;
        string file = Path.Combine(folder, "RTX40MFG-UI.ini");
        string privateProfile = Path.Combine(folder, ".oneclick-mfg.json");
        string standalone = Path.Combine(folder, "RTXMFG-Universal.json");
        const string manual = """{"followGame":false,"mode":"fixed","multiplier":4}""";
        LocalFiles.Text(standalone, manual);
        ProcessStartInfo Start(string mode, GraphicsCard card)
        {
            var start = runtime.Command(build, game, "series-s", "auto", mode, card);
            start.WorkingDirectory = folder;
            start.FileName = Path.Combine(folder, "vodka.exe");
            return start;
        }
        uint Read(string key) => GetPrivateProfileInt("Overlay", key, -1, file);
        foreach (var (mode, card) in new[] { ("off", Old), ("fsr2", Old), ("community2", Ada), ("community4", Blackwell) })
            Check(VodkaRuntime.PrepareCommunityFrames(Start(mode, card)) == null && !File.Exists(file) && !File.Exists(privateProfile),
                $"{card.Name} {mode} non-community launch never creates MFG preferences");
        var first = Start("community2", Old);
        first.Environment["RTX_MFG_CONFIG_PATH"] = standalone;
        first.Environment["RTX_MFG_ACTIVE_MULTIPLIER"] = "4";
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 45,
            "clean launch sets the two values read by MFG through Windows profile APIs");
        Check(first.Environment["RTX_MFG_CONFIG_PATH"] == privateProfile && !first.Environment.ContainsKey("RTX_MFG_ACTIVE_MULTIPLIER") &&
            File.ReadAllText(standalone) == manual && File.ReadAllText(privateProfile).Contains("\"multiplier\":2"),
            "the launcher's 2x choice takes precedence without editing standalone 4x preferences");
        var before = File.GetLastWriteTimeUtc(file);
        LocalFiles.Text(privateProfile, manual);
        foreach (var mode in new[] { "community2", "community3", "community4" })
        {
            var start = Start(mode, new("NVIDIA GeForce RTX 3070", GpuPlatform.Nvidia));
            var env = start.Environment;
            var warning = VodkaRuntime.PrepareCommunityFrames(start);
            var config = LocalFiles.Read<JsonElement>(privateProfile);
            Check(env["LARP_FRAME_GENERATION"] == mode[^1]+"x" && env["LARP_FRAME_GENERATOR"] == "dlss" &&
                env["LARP_UPSCALER"] == "dlss" && env["LARP_REFLEX"] == "on" &&
                warning == null && File.GetLastWriteTimeUtc(file) == before && config.GetProperty("followGame").GetBoolean() &&
                config.GetProperty("mode").GetString() == "follow" && config.GetProperty("multiplier").GetInt32() == mode[^1]-'0',
                $"{mode} follows launcher multiplier without rewriting prepared preferences");
        }
        var repeated = File.GetLastWriteTimeUtc(privateProfile);
        Check(VodkaRuntime.PrepareCommunityFrames(Start("community4", Old)) == null &&
            File.GetLastWriteTimeUtc(privateProfile) == repeated, "unchanged MFG profile is reused");
        Check(VodkaRuntime.PrepareCommunityFrames(first, "Home") == null && Read("ToggleKey") == 145,
            "community menu avoids ViceHook plugin reload on Insert with an enabled trainer");
        Check(VodkaRuntime.PrepareCommunityFrames(first, "Scroll Lock") == null && Read("ToggleKey") == 19,
            "MFG avoids a Scroll Lock trainer shortcut");
        Check(VodkaRuntime.PrepareCommunityFrames(first, "Pause") == null && Read("ToggleKey") == 145,
            "MFG moves off Pause when the trainer claims the fallback key");
        string trainerRoot = Path.Combine(home,"custom-hooks");
        string hook = Path.Combine(StoryTrainer.Folder(trainerRoot),"mods","ViceHook.ini");
        LocalFiles.Text(hook,"[keys]\nreload_key=Insert\nconsole_key=Scroll Lock\n");
        Check(VodkaRuntime.PrepareCommunityFrames(first,"Pause",TrainerMenuKey.ViceHookKeys(trainerRoot)) == null &&
            Read("ToggleKey")==35, "MFG avoids both ViceHook actions and the trainer shortcut");
        LocalFiles.Text(hook,"[keys]\nreload_key=none\nconsole_key=End\n");
        Check(VodkaRuntime.PrepareCommunityFrames(first,"Home",TrainerMenuKey.ViceHookKeys(trainerRoot)) == null &&
            Read("ToggleKey")==45, "MFG can use Insert when ViceHook reload is explicitly disabled");
        foreach (var (trainerKey, code) in new[]{("Home","36"),("Home","0x24"),("F4","115"),("Page Down","0X22"),("Num +","107")})
        {
            LocalFiles.Text(file, $"[Overlay]\r\nToggleKey={code} ; retain note\r\n");
            Check(VodkaRuntime.PrepareCommunityFrames(first, trainerKey) == null && Read("ToggleKey") == 145 &&
                File.ReadAllText(file).Contains("; retain note"), $"MFG respects the trainer's {trainerKey} ({code})");
        }
        var separate = Start("community2", Old);
        separate.FileName = Path.Combine(folder, "bin", "larp.exe");
        string other = Path.Combine(folder, "bin", "RTX40MFG-UI.ini");
        LocalFiles.Text(file, "[Overlay]\r\nToggleKey=36\r\n");
        Check(VodkaRuntime.PrepareCommunityFrames(separate, "Home") == null && Read("ToggleKey")==36 &&
            GetPrivateProfileInt("Overlay","ToggleKey",-1,other)==145 && separate.Environment["RTX_MFG_CONFIG_PATH"]==privateProfile,
            "Anachronic writes the menu beside bin/larp.exe and keeps the private profile in the working directory");
        LocalFiles.Text(file, "[Overlay]\r\nToggleKey=119\r\n");
        Check(VodkaRuntime.PrepareCommunityFrames(first, "Home") == null && Read("ToggleKey") == 119,
            "trainer migration preserves a custom MFG shortcut");
        const string original = "[Other]\r\nFirstLaunchMenuShown=0\r\n[overlay]\r\nFirstLaunchMenuShown=0\r\nToggleKey=8\r\nLayoutScale=1.333333\r\n[Keybinds]\r\n; keep this\r\n";
        LocalFiles.Text(file, original);
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 45 &&
            File.ReadAllText(file) == original.Replace("0\r\nToggleKey=8","1\r\nToggleKey=45"),
            "existing first-run flag and Backspace are fixed without touching layout or other sections");
        File.WriteAllText(file, "[Overlay]\r\nToggleKey = 119\r\n[Custom]\r\nNote=保留\r\n", System.Text.Encoding.Unicode);
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 119 &&
            File.ReadAllText(file).Contains("Note=保留"), "explicit hotkey and Unicode settings survive");
        const string bom = "[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=118\r\n; 已设置\r\n";
        File.WriteAllText(file, bom, System.Text.Encoding.UTF8);
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 118 &&
            File.ReadAllText(file) == bom, "Win32 can read an existing first section originally hidden by a UTF-8 BOM");
        const string duplicateKeys = "[Overlay]\r\nFirstLaunchMenuShown=0\r\nToggleKey=8 ; original\r\nFirstLaunchMenuShown=1\r\nToggleKey=119\r\n";
        LocalFiles.Text(file, duplicateKeys);
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 45 &&
            File.ReadAllText(file) == duplicateKeys.Replace("=0\r\nToggleKey=8", "=1\r\nToggleKey=45"),
            "duplicate MFG keys update only the first occurrence read by Windows");
        const string second = "[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=8\r\n";
        const string effective = "[ overlay ] ; active\r\nToggleKey=119\r\n; custom\r\n";
        LocalFiles.Text(file, effective + second);
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 119 &&
            File.ReadAllText(file).StartsWith(effective) && File.ReadAllText(file).EndsWith(second),
            "missing keys are added to the first Overlay section without changing the active custom hotkey");
        const string configured = "[Overlay]\r\nFirstLaunchMenuShown=1\r\nToggleKey=119\r\n[Overlay]\r\nFirstLaunchMenuShown=0\r\nToggleKey=8";
        LocalFiles.Text(file, configured);
        Check(VodkaRuntime.PrepareCommunityFrames(first) == null && Read("FirstLaunchMenuShown") == 1 && Read("ToggleKey") == 119 &&
            File.ReadAllText(file) == configured, "an inactive duplicate section causes no preference rewrites");
        File.WriteAllBytes(file, [0xfe, 0x80, 0xff]);
        Check(VodkaRuntime.PrepareCommunityFrames(first) != null && File.ReadAllBytes(file).SequenceEqual(new byte[]{0xfe,0x80,0xff}),
            "unreadable MFG preferences are left intact with a non-fatal notice");
        var redirected = Path.Combine(home, "MFG redirected");
        DirectoryJunction.Create(redirected, folder);
        try
        {
            var linked = Start("community3", Old);
            linked.WorkingDirectory = redirected;
            Reject(() => VodkaRuntime.PrepareCommunityFrames(linked), "a redirected MFG profile directory is never written");
        }
        finally { Directory.Delete(redirected, false); }
        Check(VodkaRuntime.FrameNotice("DLSS frame generation: on, 1 generated to each frame of the title (2x)") == null &&
            VodkaRuntime.FrameNotice("DLSS frame generation: running status=0x0 presented_each=1") == null &&
            VodkaRuntime.FrameNotice("DLSS frame generation: running status=0x2 presented_each=2") == null &&
            VodkaRuntime.FrameNotice("DLSS frame generation: running status=0x0 presented_each=2")?.Contains("2×") == true &&
            VodkaRuntime.FrameNotice("MFG Unlocker: could not load the DLL")?.Contains("未能加载") == true,
            "only healthy runtime readings confirm a multiplier, never a request or menu frame");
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
        Check(VodkaRuntime.ValidTag("v0.0.0") && VodkaRuntime.ValidTag("v12345.10.0") &&
            new[]{"v00.9.2","v0.09.2","v0.9.02","v0.9.000","v0.9.123456"}.All(tag=>!VodkaRuntime.ValidTag(tag)),
            "VODKA tags require canonical decimal components without leading zeroes");
        Check(VodkaRuntime.Card([Radeon])==Radeon && VodkaRuntime.Card([new("AMD Radeon RX 5700 XT", GpuPlatform.Amd), new("GeForce GTX 1080",GpuPlatform.Nvidia)])==null,"only recognized RDNA 2+ or RTX hardware passes the compatibility gate");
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
        if (Releases.BundledVodka is {} pin)
        {
            int initialRequests=source.Requests;
            var future=offer with {Tag="v9.0.0"};
            Check(pin.Tag=="v0.9.2" && pin.Name=="vodka-win64.zip" && !pin.Preview &&
                VodkaRuntime.PreferredOffer(null)==pin && VodkaRuntime.PreferredOffer(offer)==pin,
                "offline and stale feeds prefer the bundled stable VODKA");
            Check(VodkaRuntime.PreferredOffer(future)==future &&
                VodkaRuntime.PreferredOffer(pin with {Id=0, Published=default, Sha256=pin.Sha256.ToUpperInvariant()})==pin,
                "newer online VODKA wins and matching web metadata uses the embedded archive");
            var repacked = pin with { Sha256=source.Digest };
            Reject(()=>runtime.Install(repacked,larp,game,Ada,quiet,default).GetAwaiter().GetResult(),
                "a conflicting first-install archive cannot bypass the bundled VODKA digest");
            Check(source.Requests==initialRequests && !runtime.Managed && VodkaRuntime.PreferredOffer(repacked)==pin,
                "same-version conflicts retain the pinned VODKA offer without writing or downloading");
            var v072 = new VodkaBuild("v0.7.2", Guid.NewGuid().ToString("N"),
                "1409b689d96a380bb0b36298226e581eb538212732ccae8a753325f211e23760", true);
            var oldPin = pin with { Tag = "v0.7.3", Sha256 = "6fc2091e7f894448ae57934873c2848472aa63996b9678ff5eb25769fbb61047" };
            Check(VodkaRuntime.ReusesShaderCache(v072,oldPin) &&
                  !VodkaRuntime.ReusesShaderCache(v072 with {ArchiveHash=source.Digest},oldPin) &&
                  !VodkaRuntime.ReusesShaderCache(v072,oldPin with {Sha256=source.Digest}) &&
                  !VodkaRuntime.ReusesShaderCache(v072,oldPin with {Tag="v0.7.4"}) &&
                  VodkaRuntime.SupportsTrainer(v072 with {Tag=pin.Tag}),
                  "bundled VODKA supports native trainer plugins and 0.7.3 reuses only verified 0.7.2 caches");
            var v073 = v072 with { Tag = oldPin.Tag, ArchiveHash = oldPin.Sha256 };
            var v074 = pin with { Tag = "v0.7.4", Sha256 = "68840b0ab0dfd82e68d96279dc5f6e663bf672932fbd152afbe37ad07d847e4b" };
            var v075 = pin with { Tag = "v0.7.5", Sha256 = "7470b853d01d175240aa90221274b3f174489d6c28a905cfe10da053b3536607" };
            var installed074 = v072 with { Tag = v074.Tag, ArchiveHash = v074.Sha256.ToUpperInvariant() };
            Check(VodkaRuntime.ReusesShaderCache(v072, v074) && VodkaRuntime.ReusesShaderCache(v073, v074) &&
                  VodkaRuntime.ReusesShaderCache(v072, v075) && VodkaRuntime.ReusesShaderCache(v073, v075) &&
                  VodkaRuntime.ReusesShaderCache(installed074, v075), "verified 0.7.4 and 0.7.5 upgrades reuse VSH5 and PSOs across skipped versions");
            Check(!VodkaRuntime.ReusesShaderCache(v073, v075 with { Name = "source.zip" }) &&
                  !VodkaRuntime.ReusesShaderCache(v073, v075 with { Preview = true }) &&
                  !VodkaRuntime.ReusesShaderCache(v073, v075 with { Sha256 = v074.Sha256 }) &&
                  !VodkaRuntime.ReusesShaderCache(v073 with { ArchiveHash = v074.Sha256 }, v075) &&
                  !VodkaRuntime.ReusesShaderCache(v073, v075 with { Tag = "v0.7.6" }) &&
                  !VodkaRuntime.ReusesShaderCache(installed074, oldPin), "cache sharing rejects mismatches, previews, unknown builds and downgrades");
            var v076 = pin with { Tag = "v0.7.6", Sha256 = "7424562edf1573cb1d5254295c37c36cba9babbf3b1a753a00c5515a9a706b72" };
            var v077 = pin with { Tag = "v0.7.7", Sha256 = "33adef9bf127396137a40876e6ff0eae59da65ca95745c61224234db10961971" };
            var v080 = pin with { Tag = "v0.8.0", Sha256 = "a5aff08c3e97dff451f5f7031378986ee25431abc7934e6fcfe13f7d9730c907" };
            var v081 = pin with { Tag = "v0.8.1", Sha256 = "e12bd35aa927ef22825e6ae130b85f83de66baf06bf6e869c755f0d3662de040" };
            var v090 = pin with { Tag = "v0.9.0", Sha256 = "c748557fd805ee45d5ee331cae6b08790b490f0882333018be9ce4759eaa437e" };
            VodkaBuild Installed(GitHubAsset a) => v072 with { Tag=a.Tag, ArchiveHash=a.Sha256.ToUpperInvariant() };
            var v091 = pin with { Tag = "v0.9.1", Sha256 = "4d03d6493c246b33a69490f38fe852b56cd525ea1ff137b9d4b28b870410e068" };
            Check(VodkaRuntime.ReusesShaderCache(Installed(v091),pin) && !VodkaRuntime.ReusesShaderCache(Installed(pin),v091)
                  && !VodkaRuntime.ReusesShaderCache(Installed(v091),pin with { Sha256=source.Digest }),
                  "0.9.2 reuses only verified 0.9.1 caches, never on rollback");
            Check(VodkaRuntime.ReusesShaderCache(Installed(v090),pin) && !VodkaRuntime.ReusesShaderCache(Installed(pin),v090)
                  && !VodkaRuntime.ReusesShaderCache(Installed(v090) with {ArchiveHash=source.Digest},pin),
                  "0.9.2 reuses verified 0.9.0 shaders only on upgrade");
            Check(VodkaRuntime.ReusesShaderCache(Installed(v081),pin) && VodkaRuntime.ReusesShaderCache(Installed(v077),pin)
                  && !VodkaRuntime.ReusesShaderCache(Installed(v076),pin) && !VodkaRuntime.ReusesShaderCache(Installed(pin),v081)
                  && !VodkaRuntime.ReusesShaderCache(Installed(v081),pin with {Sha256=source.Digest}),
                  "verified 0.9.2 upgrade keeps compatible shaders while old formats, repacks and downgrades remain isolated");
            Check(VodkaRuntime.ReusesShaderCache(v072,v076) && VodkaRuntime.ReusesShaderCache(Installed(v075),v076),
                "0.7.6 retains compatible 0.7.2 through 0.7.5 caches");
            Check(!VodkaRuntime.ReusesShaderCache(Installed(v076),v077) && !VodkaRuntime.ReusesShaderCache(Installed(v076),v081)
                  && !VodkaRuntime.ReusesShaderCache(v073,v080), "per-profile digest transition isolates old shaders even across skipped releases");
            Check(VodkaRuntime.ReusesShaderCache(Installed(v077),v080) && VodkaRuntime.ReusesShaderCache(Installed(v080),v081)
                  && VodkaRuntime.ReusesShaderCache(Installed(v077),v081), "verified 0.7.7 through 0.8.1 upgrades reuse compatible shaders");
            Check(!VodkaRuntime.ReusesShaderCache(Installed(v081),v080) && !VodkaRuntime.ReusesShaderCache(Installed(v077),v081 with {Preview=true})
                  && !VodkaRuntime.ReusesShaderCache(Installed(v077),v081 with {Sha256=source.Digest})
                  && !VodkaRuntime.ReusesShaderCache(Installed(v077 with {Tag="v0.8.2"}),v081 with {Tag="v0.8.3"}),
                  "unknown cache families cannot match and new hashes, previews and downgrades remain isolated");
            var zip=Path.Combine(home,"embedded-vodka.zip");
            Check(!Releases.CopyBundledVodka(pin with {Sha256=source.Digest},zip,default).GetAwaiter().GetResult() &&
                !Releases.CopyBundledVodka(pin with {Bytes=pin.Bytes-1},zip,default).GetAwaiter().GetResult() && !File.Exists(zip),
                "same VODKA tag cannot substitute a different hash or size");
            Reject(()=>Releases.CopyBundledVodka(pin,zip,new CancellationToken(true)).GetAwaiter().GetResult(),
                "cancelled embedded archive extraction");
            Check(!File.Exists(zip) && Releases.CopyBundledVodka(pin,zip,default).GetAwaiter().GetResult() &&
                LocalFiles.Hash(zip)==pin.Sha256.ToLowerInvariant() && new FileInfo(zip).Length==pin.Bytes,
                "embedded VODKA roundtrip matches release SHA-256 and length");
            var extracted=Path.Combine(home,"embedded-vodka");
            VodkaRuntime.Extract(zip,extracted,default);
            Check(File.Exists(Path.Combine(extracted,"vodka.exe")) && File.Exists(Path.Combine(extracted,"scripts","get-runtimes.ps1")) &&
                Directory.EnumerateFiles(Path.Combine(extracted,"shader-replace"),"*.dxil").Any() && source.Requests==initialRequests,
                "real embedded VODKA core, verifier and shaders extract without a release request");
        }
        runtime.Install(offer,larp,game,Old,quiet,default).GetAwaiter().GetResult();
        var first=runtime.Installed()!;
        Check(runtime.Ready(first) && first.LegacyFrames && File.Exists(Path.Combine(runtime.BuildPath(first),"mfg","MFGUnlocker.dll")),"complete RTX 20 deployment");
        var d3d=Path.Combine(runtime.BuildPath(first),"D3D12");
        var redirected=Path.Combine(home,"externalD3D12");
        Directory.Move(d3d,redirected);
        DirectoryJunction.Create(d3d,redirected);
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
        runtime.Install(offer,larp,game,Old,quiet,default).GetAwaiter().GetResult();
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
        int beforeConflict=source.Requests;
        Reject(()=>runtime.Install(updated with {Sha256=new string('1',64)},larp,game,Ada,quiet,default).GetAwaiter().GetResult(),
            "same-tag VODKA with a different archive cannot replace the active build");
        Reject(()=>runtime.Install(updated with {Tag="v0.05.6"},larp,game,Ada,quiet,default).GetAwaiter().GetResult(),
            "alternate spelling of the installed version cannot cause a fresh activation");
        Check(source.Requests==beforeConflict && runtime.Installed()==second,
            "same-tag conflict does not download or change the activation receipt");
        LocalFiles.Text(customized,"test"); // Restore the original shader so rollback verification can pass.
        runtime.Restore(quiet,default,true);
        var restored=runtime.Installed()!;
        Check(restored.Id==first.Id && restored.Rollback?.Id==second.Id,"VODKA rollback keeps the newer build available");
        LocalFiles.Text(oldUltrawide,"new fov");
        Reject(()=>runtime.Install(updated with {Sha256=new string('1',64)},larp,game,Ada,quiet,default).GetAwaiter().GetResult(),
            "a changed archive cannot replace a saved rollback target with the same tag");
        Check(source.Requests==beforeConflict && runtime.Installed()==restored,"rollback hash conflict leaves both builds intact");
        source.Corrupt=true;
        Reject(()=>runtime.Install(updated,larp,game,Old,quiet,default).GetAwaiter().GetResult(),
            "RTX 20 cannot reactivate an RTX 40 build without the required community components");
        Check(source.Requests>beforeConflict && runtime.Installed()==restored,"an incompatible saved build still needs a verified package");
        string savedDll=Path.Combine(runtime.BuildPath(second),"streamline","sl.common.dll");
        LocalFiles.Text(savedDll,"xxxx");
        Reject(()=>runtime.Install(updated,larp,game,Ada,quiet,default).GetAwaiter().GetResult(),
            "a damaged rollback target cannot activate without a verified replacement");
        Check(runtime.Installed()==restored,"a failed repair keeps the current release and rollback order");
        LocalFiles.Text(savedDll,"test");
        source.Corrupt=false;
        source.Offline=true;
        int beforeReuse=source.Requests;
        runtime.Install(updated,larp,game,Ada,quiet,default).GetAwaiter().GetResult();
        source.Offline=false;
        Check(runtime.Installed()==second && source.Requests==beforeReuse &&
            File.ReadAllText(Path.Combine(runtime.BuildPath(second),"ultrawide","uw-options.ini"))=="new fov",
            "VODKA update after rollback reuses verified files offline, carries settings and retains one rollback");
        LocalFiles.Text(customized,"custom shader");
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
            CommunityMenu(home, runtime, first, game);
            Check(older.Environment["LARP_MFG_UNLOCKER"]==Path.Combine(runtime.BuildPath(first),"mfg","MFGUnlocker.dll") &&
                older.Environment["LARP_DATA_DIR"]==runtime.Data && older.Environment["LARP_CACHE_DIR"]==runtime.Cache &&
                older.Environment["LARP_MNK_BINDINGS"]==Path.Combine(runtime.Data,"bindings.ini"),"legacy provider, saves, cache and bindings isolated");
            Check(!runtime.Command(first,game,"series-s","auto","fsr2",Old).Environment.ContainsKey("LARP_MFG_UNLOCKER") &&
                runtime.Command(first,game,"series-s","auto","off",Ada).Environment["LARP_FRAME_GENERATION"]=="off","off and FSR do not load community provider");
            Reject(()=>runtime.Command(second,game,"series-s","auto","community2",Old),
                "a direct command also rejects an unavailable community provider");
            Check(!runtime.Command(second,game,"series-s","auto","off",Ada).Environment.ContainsKey("LARP_LAZY_PIPELINES")
                && runtime.Command(second,game,"series-s","auto","off",Ada,lazyPipelines:true).Environment["LARP_LAZY_PIPELINES"]=="1",
                "VODKA uses native startup by default and enables selective warmup only on request");
            var relative=runtime.Command(second,Path.GetRelativePath(Environment.CurrentDirectory,game),"series-s","auto","off",Ada);
            Check(relative.Environment["LARP_GAME_DIR"]==game && relative.ArgumentList[1]==Path.Combine(game,LocalFiles.GameExe),
                "relative game paths are resolved before switching to the versioned build directory");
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
        Check(saved.Engine=="vodka" && saved.Console=="series-x" && saved.Input=="auto" && tabs.SelectedItem==window.FindName("GraphicsTab") &&
            ((TabItem)window.FindName("SavesTab")).Visibility==Visibility.Visible &&
            ((Button)window.FindName("PlayButton")).IsEnabled,"engine switch persists without touching LARP settings and selects playable runtime");
        Check(new[] { "LaunchTab", "GraphicsTab", "SavesTab", "InstallationTab" }.All(name =>
            ((TabItem)window.FindName(name)).Visibility == Visibility.Visible) &&
            ((FrameworkElement)window.FindName("VodkaPanel")).Visibility == Visibility.Visible &&
            ((FrameworkElement)window.FindName("LarpPanel")).Visibility == Visibility.Collapsed,
            "VODKA shows all four tabs with the right maintenance tools");
        if (Releases.BundledVodka is {} bundled)
        {
            var action=(Button)window.FindName("InstallButton");
            var check=(Button)window.FindName("CheckButton");
            var version=(TextBlock)window.FindName("OnlineVersion");
            var note=(TextBlock)window.FindName("ReleaseNote");
            void CheckUpdates()
            {
                check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var stop=DateTime.UtcNow.AddSeconds(10);
                while (!check.IsEnabled && DateTime.UtcNow<stop)
                    app.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
                if(!check.IsEnabled)throw new TimeoutException("VODKA update check did not finish");
            }
            Check(((TextBlock)window.FindName("ChannelCaption")).Text.Contains("内置") &&
                version.Text==bundled.Tag && action.IsEnabled && (string)action.Content=="一键更新" && note.Text.Contains("运行库"),
                "offline VODKA UI offers an upgrade and distinguishes required runtime downloads");
            CheckUpdates();
            Check(version.Text==bundled.Tag && action.IsEnabled,"older official index cannot hide the bundled VODKA");
            source.Tag="v9.0.0";
            CheckUpdates();
            Check(version.Text==source.Tag && action.IsEnabled,"newer official VODKA overrides the bundle");
            foreach(var status in new[]{HttpStatusCode.UnavailableForLegalReasons,HttpStatusCode.Forbidden,
                HttpStatusCode.Gone,HttpStatusCode.TooManyRequests})
            {
                source.Restriction=status;
                source.RestrictedRequests=0;
                CheckUpdates();
                var expected=status==HttpStatusCode.UnavailableForLegalReasons?1:2;
                Check(source.RestrictedRequests==expected && version.Text==bundled.Tag && note.Text.Contains($"HTTP {(int)status}") &&
                    note.Text.Contains("未能确认最新版本") && ((TextBlock)window.FindName("ChannelCaption")).Text.Contains("内置") &&
                    action.IsEnabled && ((Button)window.FindName("PlayButton")).IsEnabled,
                    $"VODKA HTTP {(int)status} clears stale online offers, preserves play and respects the fallback policy");
                var automatic=(Task)typeof(MainWindow).GetMethod("CheckVodka",
                    System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(window,[true])!;
                Check(automatic.IsCompletedSuccessfully && source.RestrictedRequests==expected && note.Text.Contains($"HTTP {(int)status}"),
                    $"VODKA HTTP {(int)status} cooldown skips automatic retries");
                source.Restriction=null;
                CheckUpdates();
                Check(version.Text==source.Tag && !note.Text.Contains("未能确认") && !((TextBlock)window.FindName("StatusText")).Text.Contains("暂停"),
                    $"manual VODKA check after HTTP {(int)status} can recover immediately and clears the warning");
            }
            source.Offline=true;
            CheckUpdates();
            Check(version.Text==bundled.Tag && action.IsEnabled && note.Text.Contains("失败"),
                "failed refresh returns to the embedded VODKA offer instead of a stale network download");
            source.Offline=false;
            source.Tag=updated.Tag;
            foreach (var tag in new[]{bundled.Tag,"v9.0.0"})
            {
                combo.SelectedIndex=0;
                LocalFiles.Save(Path.Combine(root,"active.json"),second with {Tag=tag});
                combo.SelectedIndex=1;
                Check(!action.IsEnabled && ((Button)window.FindName("PlayButton")).IsEnabled &&
                    (string)action.Content==(tag==bundled.Tag ? "校验值不同" : "本机版本较新"),
                    "offline VODKA UI preserves a different active archive at "+tag);
            }
            LocalFiles.Save(Path.Combine(root,"active.json"),second);
        }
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
        prefs.Engine="vodka"; prefs.VodkaFrames="community2";
        var changed=new MainWindow(prefs,service,false,home,[Old]);
        var modes=(ComboBox)changed.FindName("FrameGen");
        var play=(Button)changed.FindName("PlayButton");
        var reason=(TextBlock)changed.FindName("ReleaseNote");
        Check(!play.IsEnabled && ((Button)changed.FindName("InstallButton")).IsEnabled && reason.Text.Contains("社区插帧组件"),
            "a 20 series card cannot start community FG with a native-only installation but can repair it");
        modes.SelectedIndex=1;
        Check(play.IsEnabled && !reason.Text.Contains("社区插帧组件"),"FSR immediately restores play without reinstalling VODKA");
        modes.SelectedIndex=4;
        Check(!play.IsEnabled && reason.Text.Contains("社区插帧组件"),"switching to community 4x repeats the dependency check");
        modes.SelectedIndex=0;
        Check(play.IsEnabled && !reason.Text.Contains("社区插帧组件"),"turning off FG also restores play");
        ((TextBox)changed.FindName("GameBox")).Text="";
        modes.SelectedIndex=1;
        Check(!play.IsEnabled && reason.Text.Contains("游戏本体目录") && !reason.Text.Contains("已就绪"),
            "VODKA explains a missing game directory even when its own files are complete");
        changed.Close();
        string crash=EngineCrash.Log(root);
        string record="unix time 1797102701, process 29608\r\nlarp: unhandled exception 0x80000003 at larp-image-b99f876b74d4a77f.dll+0x19f4f58";
        foreach (var (offset, hint) in new[]{("19f4f58","原目录"),("3e42541","ttdb_graphics.ttpf"),("2237178","appdata0.rpf"),
            ("2237320","appdata0.rpf"),("1ce6e13",".rpf"),("29defb1",".rpf"),("2219650","DLAA"),("2215c35","编译超时"),("23cf683","编译超时")})
        {
            LocalFiles.Text(crash, record.Replace("19f4f58",offset)+"\r\n");
            var last=EngineCrash.Latest(root)!;
            Check(last.Description(true).Contains(hint) && !last.Description().Contains(hint),
                "VODKA v0.6.3 fault advice applies only to the matching title site "+offset);
        }
        LocalFiles.Text(crash,record.Replace("0x80000003","0xc0000005").Replace("19f4f58","2215c35")+"\r\n");
        Check(EngineCrash.Latest(root)!.Description(true).Contains("编译超时"),"known VODKA timeout can also report an access violation");
        foreach (var (name,other) in new[]{("longer offset",record+"0"),("different build",record.Replace("b99f876b","b99f876c")),
            ("different code",record.Replace("0x80000003","0xc0000005")),
            ("stack frame",record.Replace("19f4f58","22106e0")+"\r\n  #1  larp-image-b99f876b74d4a77f.dll+0x2237178")})
        {
            File.AppendAllText(crash,other+"\r\n");
            Check(EngineCrash.Latest(root)!.Description(true).Contains("不能单独确定原因"),
                "ignore a mismatched VODKA fault site in a "+name);
        }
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
        prefs.Engine="vodka";var amdWindow=new MainWindow(prefs,service,false,home,[new("Radeon RX 5700 XT",GpuPlatform.Amd)]);
        Check(!((Button)amdWindow.FindName("PlayButton")).IsEnabled && !((Button)amdWindow.FindName("InstallButton")).IsEnabled &&
            ((TextBlock)amdWindow.FindName("ReleaseNote")).Text.Contains("RTX"),"unsupported hardware explains available engine and blocks launch");
        amdWindow.Close();
        EngineChoices(home,game,service);
        var parityRoot = Path.Combine(home, "parity");
        try { Parity(parityRoot, game, app); }
        finally
        {
            var link = NativeSaves.Profile(Path.Combine(parityRoot, "Vodka"));
            if (new DirectoryInfo(link).LinkTarget == NativeSaves.Profile(Path.Combine(parityRoot, "Larp")))
                Directory.Delete(link, false);
            app.Shutdown();
        }
        LocalFiles.Text(Path.Combine(root,"active.json"),"{}");
        Check(runtime.ReadInstalled(out bool damaged)==null && damaged,"unreadable activation receipt allows repair");
        runtime.Install(updated,larp,game,Ada,quiet,default).GetAwaiter().GetResult();
        Check(runtime.Ready(runtime.Installed()) && File.ReadAllText(userSave)=="progress","repair recovers a damaged receipt while preserving progress");
    }
}
