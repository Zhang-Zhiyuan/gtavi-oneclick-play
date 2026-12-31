using System.Net.Http;
using System.Text.Json;
using LarpManager;

internal static class RebornChecks
{
    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception("Failed: " + description);
        Console.WriteLine("PASS Reborn " + description);
    }

    static void Reject(Action action, string description)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidDataException or IOException) { Check(true, description); return; }
        throw new Exception("Unexpected success: " + description);
    }

    // Replay the release endpoints while reading the original ZIPs locally.
    sealed class Files(string folder, GitHubAsset pin) : HttpMessageHandler
    {
        public bool Mismatch;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var uri = request.RequestUri!;
            HttpContent content = uri.AbsoluteUri switch
            {
                "https://api.github.com/repos/leoH967/VodkaReborn/releases/latest" => new StringContent(JsonSerializer.Serialize(new
                {
                    tag_name=pin.Tag, draft=false, prerelease=false, published_at=pin.Published,
                    assets = new[]{ new { name=pin.Name, id=pin.Id, size=pin.Bytes, digest="sha256:"+pin.Sha256 } }
                })),
                var url when url == $"https://github.com/leoH967/VodkaReborn/releases/download/{pin.Tag}/SHA256SUMS.txt" =>
                    new StringContent($"{(Mismatch ? new string('0',64) : pin.Sha256)}  {pin.Name}\n"),
                "https://github.com/libsdl-org/SDL/releases/download/release-3.4.20/SDL3-3.4.20-win32-x64.zip" or
                "https://github.com/dashdogy/MFG-Unlocker/releases/download/v1.7.3/MFGUnlocker-v1.7.3.zip" =>
                    new StreamContent(File.OpenRead(Path.Combine(folder,Path.GetFileName(uri.AbsolutePath)))),
                _ => throw new Exception("Unexpected URL: " + uri)
            };
            return Task.FromResult(new HttpResponseMessage { Content=content });
        }
    }

    internal static void Run(string home, string folder)
    {
        var pin = VodkaRuntime.Baseline("reborn")!;
        var handler = new Files(folder,pin);
        using var client = new HttpClient(handler);
        var runtime = new VodkaRuntime(Path.Combine(home,"Vodka Reborn"),new GitHubReleases(client),"reborn");
        Check(runtime.Latest(default).GetAwaiter().GetResult()==pin, "matches release metadata and SHA256SUMS");
        handler.Mismatch = true;
        Reject(()=>runtime.Latest(default).GetAwaiter().GetResult(), "refuses contradictory SHA256SUMS");
        var original = Path.Combine(home,"Larp");
        var game = Path.Combine(home,"Game");
        LocalFiles.Text(Path.Combine(original,LocalFiles.PrivateFolder,"manager.json"),"{}");
        LocalFiles.Text(Path.Combine(original,"controls.ini"),"profile = classic\n");
        LocalFiles.Text(Path.Combine(game,LocalFiles.GameExe),"fixture");
        var turing = new GraphicsCard("NVIDIA GeForce RTX 2080 Ti",GpuPlatform.Nvidia);
        var progress = new Progress<WorkProgress>();
        void Install() => runtime.Install(pin,original,game,turing,progress,default,Path.Combine(folder,pin.Name)).GetAwaiter().GetResult();
        Install();
        var build = runtime.Installed()!;
        var dir = runtime.BuildPath(build);
        Check(runtime.Ready(build) && VodkaRuntime.IsWorker("--run-reborn") && runtime.Managed &&
            VodkaRuntime.IsVerifiedRebornLoader(runtime.Executable(build)), "verifies the package, dependencies and built-in VISE");
        Reject(()=>new VodkaRuntime(runtime.Root,new GitHubReleases()).ValidateLocation(original,game), "rejects original VODKA over Reborn");
        var link = NativeSaves.Profile(runtime.Root);
        try
        {
            SharedSaves.Connect(original,runtime,game,default);
            var cmd = runtime.Command(build,game,"series-s","1920x1080","community2",turing,"auto",lazyPipelines:true);
            Check(cmd.FileName==Path.Combine(dir,"vodka-reborn.exe") && cmd.ArgumentList.Contains("--execute") &&
                cmd.Environment["LARP_DATA_DIR"]==runtime.Data && cmd.Environment["LARP_CACHE_DIR"]==runtime.CacheFor(build) &&
                new DirectoryInfo(link).LinkTarget==NativeSaves.Profile(original), "shares only game progress and keeps an independent cache");
            Check(cmd.Environment["LARP_FRAME_GENERATION"]=="2x" && File.Exists(cmd.Environment["LARP_MFG_UNLOCKER"]) &&
                cmd.Environment["LARP_LAZY_PIPELINES"]=="1" && cmd.Environment["LARP_MODS_DIR_ONLY"]=="1", "Turing 2x and lazy pipelines");
            var keys = VodkaBindings.ApplyLocked(original,runtime,"auto",true);
            Check(keys.EndsWith("-bindings.ini") && File.ReadAllText(keys).StartsWith(VodkaBindings.Header),
                "LARP keys use the VODKA format");
            Check(VodkaRuntime.SupportsResolution("reborn","ultrawide") &&
                runtime.Command(build,game,"series-s","5120x1440","off",turing).Environment["LARP_RESOLUTION"]=="5120x1440",
                "uses Reborn's extended output sizes");
            foreach (var model in new[]{"RTX 4070","RTX 5080"})
            {
                var card = new GraphicsCard("NVIDIA GeForce "+model,GpuPlatform.Nvidia);
                var env = runtime.Command(build,game,"series-x","auto","community2",card,"pad").Environment;
                Check(!env.ContainsKey("LARP_MFG_UNLOCKER") && env["LARP_FRAME_GENERATOR"]=="dlss" && env["LARP_MNK"]=="0",
                    model+" uses official frame generation and controller input");
            }
            using var trainerClient = OfflinePackageHandler.TrainerClient(folder);
            StoryTrainer.Install(original,progress,default,trainerClient,runtime).GetAwaiter().GetResult();
            StoryTrainer.PrepareVodka(original,runtime,build,cmd);
            Check(File.Exists(Path.Combine(cmd.Environment["LARP_MODS_DIR"]!,"ViceHook.dll")),
                "stock VISE works alongside the shared private trainer directory");
            LocalFiles.Text(Path.Combine(dir,"xinput1_4.dll"),"foreign");
            Reject(()=>StoryTrainer.PrepareVodka(original,runtime,build,cmd), "still refuses an unknown xinput loader");
            Install();
            var recovered = runtime.Installed()!;
            Check(VodkaRuntime.IsVerifiedRebornLoader(runtime.Executable(recovered)) &&
                new DirectoryInfo(link).LinkTarget==NativeSaves.Profile(original), "repairs VISE without disconnecting progress");
        }
        finally { if (new DirectoryInfo(link).LinkTarget==NativeSaves.Profile(original)) Directory.Delete(link,false); }
    }
}
