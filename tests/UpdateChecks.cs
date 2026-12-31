using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LarpManager;

internal static partial class UpdateChecks
{
    sealed class Stub(Func<HttpRequestMessage,HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Requests.Add(request.RequestUri!);
            return Task.FromResult(respond(request));
        }
    }
    sealed class BlockApi : DelegatingHandler
    {
        public BlockApi() : base(new HttpClientHandler { AllowAutoRedirect=false, AutomaticDecompression=DecompressionMethods.All }) { }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) =>
            request.RequestUri!.Host=="api.github.com" || request.RequestUri.AbsolutePath.StartsWith("/api/v1/")
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)) : base.SendAsync(request,ct);
    }
    sealed class Quiet : IProgress<WorkProgress> { public void Report(WorkProgress update) { } }
    static readonly Quiet Progress = new();
    static readonly string Hash = new('a',64);
    static void Check(bool condition,string message)
    {
        if (!condition) throw new Exception("FAIL " + message);
        Console.WriteLine("PASS " + message);
    }
    static HttpResponseMessage Body(string text) => new(HttpStatusCode.OK) { Content=new StringContent(text) };
    static object Asset(string name,long size,string digest,string state="uploaded") => new { name, size, id=22, digest, state };
    static object Row(string tag,bool preview,string date,params object[] files) =>
        new { tag_name=tag, prerelease=preview, draft=false, published_at=date, body="", assets=files };
    static string LauncherRow(string tag) => JsonSerializer.Serialize(Row(tag,false,"2026-01-01T00:00:00Z",
        Asset("different.exe",55,"sha256:"+Hash),Asset(LauncherUpdate.Asset,123,"sha256:"+Hash)));
    static string RuntimeName(string tag) => "larp-"+tag+"-windows-FULL.zip";
    static async Task PortableFeeds(string home)
    {
        foreach (string key in new[] { "continued", "reborn", "anachronic", "lmb", "clancy" })
        {
            var pin = VodkaRuntime.Baseline(key)!;
            string alias = "v0" + pin.Tag[1..];
            var changed = pin with { Tag=alias, Name=VodkaRuntime.Package(key, alias), Sha256=Hash };
            try { VodkaRuntime.Offer(key, changed); throw new Exception("accepted repack of " + key); }
            catch (InvalidDataException) { }
            Check(ReleaseInfo.CompareVersions(alias, pin.Tag)==0 && VodkaRuntime.Offer(key, pin)==pin,
                key+" rejects same-version replacements even when the tag contains leading zeroes");
        }
        foreach (string key in new[] { "tequila", "emu" })
        {
            var stub = new Stub(_ => throw new Exception("an archived engine attempted a network request"));
            using var http = new HttpClient(stub);
            var runtime = new VodkaRuntime(Path.Combine(home,key),new GitHubReleases(http),key);
            var pin = VodkaRuntime.Baseline(key)!;
            var renamed = pin with { Tag="v9.8.7",Name=VodkaRuntime.Package(key,"v9.8.7") };
            Check(VodkaRuntime.Offer(key,renamed)==pin,key+" ignores offers from the renamed repository");
            try { await runtime.Latest(default); throw new Exception("unexpected release check for "+key); }
            catch (InvalidOperationException ex)
            { Check(ex.Message.Contains(pin.Name) && stub.Requests.Count==0,key+" directs users to local import without contacting the old feed"); }
        }
        foreach (string key in new[] { "lmb", "clancy", "reborn" })
        {
            string repo=VodkaRuntime.Source(key), tag="v9.8.7", file=VodkaRuntime.Package(key,tag);
            string prefix=$"/{repo}/releases/";
            bool limited=false;
            var stub=new Stub(r=>{
                var u=r.RequestUri!;
                if (u.Host=="api.github.com" && u.AbsolutePath=="/repos"+prefix+"latest")
                {
                    if (limited) return new HttpResponseMessage(HttpStatusCode.Forbidden);
                    return Body(JsonSerializer.Serialize(Row(tag,false,"2026-12-23T19:00:00Z",
                        Asset("update-patch.zip",50,"sha256:"+Hash), Asset(file,123,"sha256:"+Hash))));
                }
                if (u.Host!="github.com") throw new Exception("unexpected engine source");
                if (key=="reborn" && u.AbsolutePath==prefix+"download/"+tag+"/SHA256SUMS.txt")
                    return Body(Hash+"  "+file+"\n");
                if (u.AbsolutePath==prefix+"latest")
                    return new HttpResponseMessage(HttpStatusCode.Found){Headers={Location=new Uri("https://github.com"+prefix+"tag/"+tag)}};
                if (u.AbsolutePath==prefix+"tag/"+tag) return Body("");
                if (u.AbsolutePath==prefix+"expanded_assets/"+tag)
                    return Body($"<li><a href=\"{prefix}download/{tag}/{file}\">ZIP</a><span>sha256:{Hash}</span></li>");
                if (r.Method==HttpMethod.Head && u.AbsolutePath==prefix+"download/"+tag+"/"+file)
                {
                    var response=Body("");
                    response.Content.Headers.ContentLength=123;
                    return response;
                }
                throw new Exception(u.AbsolutePath);
            });
            using var http=new HttpClient(stub);
            var runtime=new VodkaRuntime(Path.Combine(home,key),new GitHubReleases(http),key);
            var api=await runtime.Latest(default);
            Check(api.Id==22 && api.Name==file && api.Tag==tag,key+" update skips patch attachments and selects the full build");
            Check(VodkaRuntime.Offer(key,api)==api,key+" full stable updates remain selectable");
            limited=true;
            var web=await runtime.Latest(default);
            Check(web.Id==0 && web.Tag==api.Tag && web.Bytes==api.Bytes && web.Sha256==api.Sha256 && web.Name==file,
                key+" website fallback matches API data when rate limited");
        }
    }

    static async Task VodkaFeed(string home)
    {
        const string api="https://git.vodka.build/api/v1/repos/skuza/vodka/releases/latest";
        const string release="https://git.vodka.build/skuza/vodka/releases/download/v9.2.1/";
        const string mirror="https://download.vodka.build/v9.2.1/";
        const string latest="https://download.vodka.build/latest/SHA256SUMS.txt";
        const string zip="vodka-win64.zip", sums="SHA256SUMS.txt";
        byte[] bytes=[1,2,3,4];
        string sha=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        string manifest=$"{Hash}  VODKA-Setup.exe\n{sha} *{zip}\n";
        string tag="v9.2.1", digest="", redirect=mirror+sums;
        bool limited=false, failedManifest=false, mirrorDown=true;
        var handler=new Stub(req=>req.RequestUri!.AbsoluteUri switch {
            api when limited => new(HttpStatusCode.Forbidden),
            api => Body(JsonSerializer.Serialize(Row(tag,false,"2026-12-23T03:38:38Z",
                new {name=zip,size=bytes.Length,id=10,digest,browser_download_url="https://example.org/bad.zip"}))),
            release+sums when failedManifest => new(HttpStatusCode.ServiceUnavailable),
            release+sums or mirror+sums => Body(manifest),
            latest => new(HttpStatusCode.Found) { Headers={ Location=new Uri(redirect) } },
            "https://download.vodka.build/v9.2.1-rc1/"+sums => Body(manifest),
            mirror+zip when mirrorDown => new(HttpStatusCode.ServiceUnavailable),
            release+zip or mirror+zip => new(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)},
            _ when Releases.BundledVodka is {} pin && req.RequestUri.AbsoluteUri==
                $"https://git.vodka.build/skuza/vodka/releases/download/{pin.Tag}/{sums}" => Body(manifest),
            _ => throw new Exception("Unexpected VODKA request: "+req.RequestUri)
        });
        using var http=new HttpClient(handler);
        var feed=new GitHubReleases(http);
        var runtime=new VodkaRuntime(Path.Combine(home,"vodka-feed"),feed);
        var offer=await runtime.Latest(default);
        Check(offer.Tag==tag && offer.Id==10 && offer.Sha256==sha && handler.Requests.Count==2,
            "VODKA reads Gitea and the matching official checksum, ignoring arbitrary download URLs");
        string dest=Path.Combine(home,"vodka-retry.zip");
        await feed.Download(GitHubReleases.Vodka,offer,dest,Progress,default);
        Check(LocalFiles.Hash(dest)==sha && handler.Requests[^2].AbsoluteUri==mirror+zip &&
            handler.Requests[^1].AbsoluteUri==release+zip,"VODKA retries the same verified ZIP on the official release host");
        mirrorDown=false;
        async Task Reject(string message)
        {
            try { await runtime.Latest(default); throw new Exception("FAIL "+message); }
            catch(InvalidDataException) { Check(true,message); }
        }
        string valid=manifest;
        manifest=valid+valid;
        await Reject("VODKA rejects duplicate ZIP hashes");
        manifest=$"{sha}  other-{zip}";
        await Reject("VODKA rejects manifests without the exact Windows asset");
        manifest=valid; digest="sha256:"+Hash;
        await Reject("VODKA rejects conflicting API and manifest hashes");
        digest="";
        if(Releases.BundledVodka is {} pin)
        {
            tag=pin.Tag;
            await Reject("VODKA rejects changed contents under the bundled version");
            tag="v9.2.1";
        }
        failedManifest=true;
        var alternate=await runtime.Latest(default);
        Check(alternate==offer with {Id=0} && handler.Requests[^1].AbsoluteUri==mirror+sums &&
            !handler.Requests.Any(u=>u.AbsoluteUri==latest),"a manifest outage keeps the API tag pinned");
        limited=true;
        var fallback=await runtime.Latest(default);
        Check(fallback.Tag==tag && fallback.Sha256==sha && fallback.Id==0 && fallback.Bytes==bytes.Length,
            "VODKA recovers from API limits using a stable-tag redirect, checksum and archive size");
        int count=handler.Requests.Count;
        await feed.Download(GitHubReleases.Vodka,fallback,dest,Progress,default);
        Check(handler.Requests.Count==count+1 && handler.Requests[^1].AbsoluteUri==mirror+zip,
            "download site discovery fetches the versioned ZIP directly");
        redirect="https://example.org/v9.2.1/"+sums;
        await Reject("VODKA blocks cross-site redirects");
        redirect="https://download.vodka.build/v9.2.1-rc1/"+sums;
        await Reject("VODKA download site cannot offer a preview as stable");
    }
    static async Task Feeds(string home)
    {
        bool bad=false;
        var handler=new Stub(r=>{
            if(r.RequestUri!.Host!="api.github.com" || bad) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return Body(LauncherRow("v9.12.1"));
        });
        using var http=new HttpClient(handler);
        var updates=new LauncherUpdate(new Releases(home,http));
        var offer=await updates.Check(default);
        Check(offer.Tag=="v9.12.1" && offer.IsNewer && offer.Bytes==123 && updates.Cached()==offer,"launcher selects and caches the exact stable x64 asset");
        Check(LauncherUpdate.VersionOf("v1.9.0")==new Version(1,9,0,0) && LauncherUpdate.VersionOf("v1.9.0-rc.1")==null &&
            LauncherUpdate.VersionOf("../v9.0.0")==null && LauncherUpdate.VersionOf("v01.09.0")==null,"launcher version and unsafe tag handling");
        Check(LauncherUpdate.Recent(offer.Checked) && !LauncherUpdate.Recent(offer.Checked.AddMinutes(-16)) &&
            !LauncherUpdate.Recent(offer.Checked.AddHours(1)),"only recent successful checks qualify for automatic reuse");
        bad=true;
        try { await updates.Check(default); throw new Exception("offline unexpectedly succeeded"); } catch(HttpRequestException) { }
        Check(updates.Cached()==offer,"offline check preserves prior good metadata");
        var blocked=new Stub(_=>new(HttpStatusCode.UnavailableForLegalReasons));
        using var restricted=new HttpClient(blocked);
        try { await new Releases(home,restricted).Check("stable",default); throw new Exception("restricted feed accepted"); }
        catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.UnavailableForLegalReasons)
        {
            Check(e.Message.Contains("451") && blocked.Requests.Count==1,"HTTP 451 is reported without a misleading website 404");
        }

        int requests = 0;
        using var intermittent = new HttpClient(new Stub(r =>
        {
            if (++requests <= 2)
                throw new HttpRequestException(HttpRequestError.SecureConnectionError, "TLS handshake interrupted", new IOException("EOF"));
            return Body(LauncherRow("v9.12.2"));
        }));
        var recovered = await new LauncherUpdate(new Releases(home,intermittent)).Check(default);
        Check(requests == 3 && recovered.Tag == "v9.12.2", "release metadata recovers from interrupted TLS handshakes");
        using var cancel = new CancellationTokenSource();
        int cancelledRequests = 0;
        using var interrupted = new HttpClient(new Stub(r =>
        {
            cancelledRequests++;
            cancel.Cancel();
            throw new HttpRequestException(HttpRequestError.ConnectionError, "interrupted");
        }));
        try { await new LauncherUpdate(new Releases(home,interrupted)).Check(cancel.Token); throw new Exception("cancelled check succeeded"); }
        catch (OperationCanceledException) { }
        Check(cancelledRequests == 1, "cancelling a release check prevents further transport attempts");

        object Entry(string t,string time)=>Row(t,true,time,Asset(RuntimeName(t),101,"sha256:"+Hash));
        var pages=new Stub(r=>{
            if(r.RequestUri!.AbsolutePath.EndsWith("SHA256SUMS.txt")) return Body($"{Hash}  {RuntimeName("v1.4.0-rc.10")}\n");
            string path=r.RequestUri!.Query;
            if(path.Contains("page=2")) return Body(JsonSerializer.Serialize(new[]{Entry("v1.4.0-rc.10","2024-01-01T00:00:00Z")}));
            var response=Body(JsonSerializer.Serialize(new object[]{new {draft=false},Entry("v1.4.0-rc.2","2025-01-01T00:00:00Z"),
                Row("v1.4.0-rc.11",true,"2026-05-01T00:00:00Z",Asset(RuntimeName("v1.4.0-rc.11"),102,"sha256:"+Hash,"starter")),
                Row("v1.4.0-rc.12",true,"2026-06-01T00:00:00Z",Asset("larp-v1.4.0-rc.12-windows-UPDATE.zip",102,"sha256:"+Hash))}));
            response.Headers.Add("Link","<https://git.larpcity.xyz/api/v1/repos/larpcity/larp/releases?limit=50&page=2>; rel=\"next\"");
            return response;
        });
        using var paging=new HttpClient(pages);
        var latest=await new Releases(home,paging).Check("preview",default);
        Check(latest.Tag=="v1.4.0-rc.10" && pages.Requests.Count==3 && pages.Requests.All(u=>u.Host=="git.larpcity.xyz") &&
            pages.Requests[0].Query.Contains("limit=50") && pages.Requests[2].AbsolutePath.EndsWith("/v1.4.0-rc.10/SHA256SUMS.txt"),
            "LarpCity API pages, numeric RC order, incomplete and incremental assets");
        Check(ReleaseInfo.CompareVersions("v1.4.0-rc.3-test10","v1.4.0-rc.10")<0 &&
            ReleaseInfo.CompareVersions("v1.4.0-rc.3-test10","v1.4.0-rc.3-test2")>0,"numbered test builds compare naturally");

        string build = Path.Combine(home, "BUILD.txt");
        var shortRc = Releases.BuiltIn(GpuPlatform.Nvidia) with
            { Tag="v1.4-rc.1", Preview=true, Asset=RuntimeName("v1.4-rc.1"), Sha256=Hash, CacheNote="FULL" };
        var shortAmd = shortRc with { Tag="v1.4-amd-rc.1", Asset="larp-v1.4-amd-rc.1-windows-amd-FULL.zip" };
        var beforeRc = shortRc with { Tag="v1.3.1-rc.4", Asset=RuntimeName("v1.3.1-rc.4") };
        var withdrawn = shortRc with { Tag="v1.4.0-rc.1", Asset=RuntimeName("v1.4.0-rc.1") };
        var later = shortRc with { Tag="v1.4-rc.2", Asset=RuntimeName("v1.4-rc.2") };
        Check(ReleaseInfo.CompareVersions(shortRc.Tag, "v1.3.1") > 0 &&
              ReleaseInfo.CompareVersions(shortRc.Tag, "v1.4.0") < 0 &&
              ReleaseInfo.CompareVersions(shortRc.Tag, withdrawn.Tag) == 0 &&
              ReleaseInfo.CompareVersions(shortAmd.BuildTag, shortRc.Tag) == 0 &&
              ReleaseInfo.CompareVersions("v1.4-amd-rc.10", later.Tag) > 0,
              "compact RCs compare with patch zero, numeric suffixes and the AMD release");
        Check(!ReleaseInfo.Supports("v1.4",GpuPlatform.Nvidia) && !ReleaseInfo.Supports("v1.4-rc.1/other",GpuPlatform.Amd) &&
              !ReleaseInfo.Supports("v1.4-amd-rc.1",GpuPlatform.Nvidia) &&
              !ReleaseInfo.Matches(shortRc.Tag,shortAmd.Asset,GpuPlatform.Nvidia) &&
              !ReleaseInfo.Matches(shortRc.Tag,shortRc.Asset.Replace("FULL","UPDATE"),GpuPlatform.Nvidia),
              "short tags only admit supported RC full packages on their own platform");
        var candidates = JsonSerializer.SerializeToElement(new[]{
            Entry(beforeRc.Tag,"2026-12-13T00:00:00Z"),
            Row(shortRc.Tag,true,"2026-12-14T06:07:15Z",Asset(shortRc.Asset,shortRc.Bytes,"sha256:"+shortRc.Sha256),
                Asset(shortAmd.Asset,shortAmd.Bytes,"sha256:"+shortAmd.Sha256))});
        foreach(var pin in new[]{shortRc,shortAmd})
        {
            var selected = Releases.SelectRelease(candidates,true,pin.Platform)!;
            File.WriteAllText(build,$"LarpCity {pin.BuildTag} - Windows {pin.Platform} (FULL) [Test]\nBranch: main");
            Check(pin.Preview && selected.BuildTag==pin.BuildTag && LocalFiles.BuildVersion(home)==pin.BuildTag &&
                !Releases.IsBundled(selected) && !Releases.IsBundled(selected with {Preview=false}) &&
                !Releases.IsBundled(selected with {Sha256=Releases.BuiltIn(pin.Platform).Sha256}) &&
                Releases.SelectRelease(candidates,false,pin.Platform)==null && selected.SeparateCache("v1.3.1"),
                $"{pin.Platform} preview channel, installed header, exact package and stable channel isolation");
        }
        if(Releases.Packaged)
        {
            ReleaseInfo? Pick(ReleaseInfo? version) => Releases.PreferredOffer(version,GpuPlatform.Nvidia,"preview");
            var stable = Releases.BuiltIn(GpuPlatform.Nvidia);
            Check(Pick(null)==null && Pick(stable)==null && Pick(shortAmd)==null && Pick(shortRc)==shortRc && Pick(later)==later &&
                Releases.PreferredOffer(later,GpuPlatform.Nvidia,"stable")==stable &&
                !Releases.CanReturnToStable(shortRc.BuildTag,stable) && !Releases.CanReturnToStable("v1.4.0",stable) &&
                Releases.CanReturnToStable("v1.5-rc.1",stable) &&
                !Releases.CanReturnToStable("v1.5-rc.1",stable with { Sha256=Hash }),
                "only stable is embedded, online RCs stay opt-in and only pinned stable can replace a newer RC");
        }
        File.WriteAllText(build, "LarpCity v1.3.1 - Windows AMD (FULL)");
        Check(LocalFiles.BuildVersion(home) == "v1.3.1-amd" && GraphicsAdapters.Installed(home) == GpuPlatform.Amd,
            "a shared release tag with an AMD build header identifies the Radeon package");
        File.WriteAllText(build, "LarpCity v1.3.1-amd-rc.4 - Windows AMD (FULL)");
        Check(LocalFiles.BuildVersion(home) == "v1.3.1-amd-rc.4", "an existing AMD version suffix is retained exactly once");
        File.WriteAllText(build, "LarpCity v1.3.1 - Windows NVIDIA (FULL)");
        Check(LocalFiles.BuildVersion(home) == "v1.3.1" && GraphicsAdapters.Installed(home) == GpuPlatform.Nvidia,
            "the NVIDIA package keeps the shared version without the Radeon suffix");
        const string notes = "### Shader cache impact\n- **Coming from `v1.3.1-rc.4` (any platform): NONE.**\n- **Coming from `v1.3.0` or older: FULL, once.**";
        string amdFile = "larp-v1.3.1-amd-windows-amd-FULL.zip";
        JsonElement WithNotes(string body) => JsonSerializer.SerializeToElement(new {
            tag_name="v1.3.1", draft=false, prerelease=false, published_at="2026-12-11T00:00:00Z", body,
            assets=new[] { Asset(amdFile,123,"sha256:"+Hash), Asset(RuntimeName("v1.3.1"),234,"sha256:"+Hash) }
        });
        var combined = WithNotes(notes);
        var amd = Releases.SelectRelease(combined, false, GpuPlatform.Amd)!;
        var nv = Releases.SelectRelease(combined, false, GpuPlatform.Nvidia)!;
        Check(!amd.SeparateCache("v1.3.1-amd-rc.4") && !nv.SeparateCache("v1.3.1-rc.4") &&
            amd.SeparateCache("v1.3.1-rc.4") && nv.SeparateCache("v1.3.1-amd-rc.4") &&
            amd.SeparateCache("v1.3.0-amd") && nv.SeparateCache("v1.3.0") && nv.SeparateCache("v1.3.1-rc.3"),
            "per-version cache reuse requires the exact compatible source and the same GPU platform");
        const string more = "\n- Coming from v1.3.1-rc.3 (any platform): NONE.\n- Coming from v1.3.1-rc.2: NONE.";
        var several = WithNotes(notes + more + "\n### Older releases\n- Coming from v1.3.1-rc.1: NONE.");
        var multiNv = Releases.SelectRelease(several,false,GpuPlatform.Nvidia)!;
        var multiAmd = Releases.SelectRelease(several,false,GpuPlatform.Amd)!;
        Check(!multiNv.SeparateCache("v1.3.1-rc.4") && !multiNv.SeparateCache("v1.3.1-rc.3") &&
            !multiAmd.SeparateCache("v1.3.1-amd-rc.3") && !multiNv.SeparateCache("v1.3.1-rc.2") &&
            multiAmd.SeparateCache("v1.3.1-amd-rc.2") && multiNv.SeparateCache("v1.3.1-rc.1"),
            "all explicit cache reuse rules apply within the section and only to their named platforms");
        var conflict = WithNotes(notes + more + "\n- Coming from v1.3.1-rc.3 (any platform): FULL.\n- Coming from v1.3.1-rc.2: unknown");
        var restrictedCache = Releases.SelectRelease(conflict,false,GpuPlatform.Nvidia)!;
        Check(!restrictedCache.SeparateCache("v1.3.1-rc.4") && restrictedCache.SeparateCache("v1.3.1-rc.3") &&
            restrictedCache.SeparateCache("v1.3.1-rc.2"),"conflicting or unknown cache rules prevent accidental reuse");
        string larpPrefix="/" + GitHubReleases.Larp + "/releases/";
        using var website = new HttpClient(new Stub(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host!="git.larpcity.xyz") throw new Exception("LARP queried the wrong host");
            if (uri.AbsolutePath.StartsWith("/api/v1/")) return new(HttpStatusCode.Forbidden);
            var embedded = Releases.BuiltIn(GpuPlatform.Amd);
            if (uri.AbsolutePath.EndsWith("SHA256SUMS.txt")) return Body($"{embedded.Sha256.ToUpperInvariant()}  {amdFile}\r\n");
            if (request.Method==HttpMethod.Head) { var response=Body(""); response.Content.Headers.ContentLength=embedded.Bytes; return response; }
            if (uri.Query=="?page=1") return Body($"<a href=\"/{GitHubReleases.Larp}/releases?page=2\">Next</a>");
            if (uri.Query=="?page=2") return Body("<a href='?filter=all&amp;page=3'>Next</a>");
            if (uri.Query!="?page=3") throw new Exception("unexpected LarpCity page "+uri);
            return Body($"<div class=\"release-title-wrap\"><h4><a href=\"{larpPrefix}tag/v1.3.1\">LarpCity</a></h4>" +
                "<relative-time datetime=\"2026-12-12T00:00:00Z\"></relative-time>" +
                "<h3>Shader cache impact</h3><ul><li><strong>Coming from <code>v1.3.1-rc.4</code> (any platform): NONE.</strong></li></ul>" +
                $"<a href=\"{larpPrefix}download/v1.3.1/{amdFile}\">zip</a>");
        }));
        var fromWeb = await new Releases(home, website).Check("stable", default, GpuPlatform.Amd);
        Check(fromWeb.CacheNote == amd.CacheNote, "website fallback follows plain and escaped page links and preserves the shader cache rule");
        await LarpCityChecks(home);

        string prefix="/"+GitHubReleases.Launcher+"/releases/";
        bool wrongSite=false;
        var web=new Stub(r=>{
            var u=r.RequestUri!;
            if(u.Host=="api.github.com") return new(HttpStatusCode.TooManyRequests);
            if(u.AbsolutePath.EndsWith("/latest"))
            {
                var redirect=new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location=new Uri(wrongSite?"https://invalid.example/a":"https://github.com"+prefix+"tag/v2.0.0");
                return redirect;
            }
            if(u.AbsolutePath.Contains("expanded_assets"))
                return Body($"<li><a href=\"{prefix}download/v2.0.0/other.exe\">x</a><span>sha256:{new string('b',64)}</span></li>"+
                    $"<li><a href=\"{prefix}download/v2.0.0/{LauncherUpdate.Asset}\">x</a><span>sha256:{Hash}</span></li>");
            if(r.Method==HttpMethod.Head){var res=Body("");res.Content.Headers.ContentLength=951;return res;}
            return Body("");
        });
        using var site=new HttpClient(web);
        var fallback=new LauncherUpdate(new Releases(home,site));
        var fromWebsite=await fallback.Check(default);
        Check(fromWebsite.Tag=="v2.0.0" && fromWebsite.Bytes==951 && fromWebsite.AssetId==0 && fromWebsite.Sha256==Hash,"429 falls back to matching website attachment digest and exact HEAD size");
        wrongSite=true;
        try {await fallback.Check(default);throw new Exception("bad redirect accepted");} catch(InvalidDataException) {}
        Check(web.Requests.All(uri=>uri.Host!="invalid.example") && fallback.Cached()==fromWebsite,"foreign redirect rejected before the request");
    }
    static async Task LarpCityChecks(string home)
    {
        const string host="https://git.larpcity.xyz";
        const string tag="v1.4-rc.2", file="larp-v1.4-amd-rc.2-windows-amd-FULL.zip";
        const string api=host+"/api/v1/repos/larpcity/larp/releases";
        const string releases=host+"/larpcity/larp/releases";
        string hashList=$"\uFEFF{Hash.ToUpperInvariant()}  {file}\r\n{new string('b',64)}  {RuntimeName(tag)}\r\n";
        string digest="";
        var transport=new Stub(r=>{
            var uri=r.RequestUri!;
            if (uri.AbsoluteUri==releases+"/download/"+tag+"/SHA256SUMS.txt")return Body(hashList);
            if (uri.GetLeftPart(UriPartial.Path)!=api)throw new Exception("Unexpected LarpCity URL "+uri);
            return Body(JsonSerializer.Serialize(new[]{
                Row(tag,true,"2026-12-16T22:00:53Z",
                    new {id=505,name=file,size=140268208,digest,browser_download_url="https://invalid.example/zip"},
                    new {id=511,name=RuntimeName(tag),size=141559351}),
                Row("v1.5.0",false,"2026-12-17T00:00:00Z",Asset(RuntimeName("v1.5.0"),99,"sha256:"+Hash))
            }));
        });
        using var http=new HttpClient(transport);
        var service=new Releases(Path.Combine(home,"gitea"),http);
        var offer=await service.Check("preview",default,GpuPlatform.Amd);
        Check(offer is { Tag:tag, BuildTag:"v1.4-amd-rc.2", Asset:file, Bytes:140268208 } &&
              offer.Sha256==Hash && offer.Page==releases+"/tag/"+tag &&
              GitHubReleases.DownloadUrl(GitHubReleases.Larp,tag,file)==releases+"/download/"+tag+"/"+file,
              "Gitea assets without a digest use the exact GPU entry and shared release tag for links");
        foreach (var bad in new[]{ $"{Hash}  {RuntimeName(tag)}", $"{Hash}  folder/{file}", $"{Hash}  {file}.bak",
            $"{Hash}  {file}\n{Hash}  {file}", "<html>not an attachment</html>",new string('x',262145),"conflict" })
        {
            digest=bad=="conflict"?"sha256:"+new string('b',64):"";
            hashList=bad=="conflict"?$"{Hash}  {file}":bad;
            try {await service.Check("preview",default,GpuPlatform.Amd);throw new Exception("bad checksums accepted");}
            catch (InvalidDataException) { }
        }
        Check(service.Cached("preview",GpuPlatform.Amd)==offer && transport.Requests.All(u=>u.Host==GitHubReleases.LarpHost),
            "wrong GPU, suffix, path, duplicate, HTML, oversize and conflicting digests cannot replace verified metadata");
        var redirect=new Stub(_=>new(HttpStatusCode.Redirect){Headers={Location=new Uri("https://github.com/larpcity/larp/releases")}});
        using var redirected=new HttpClient(redirect);
        try {await new GitHubReleases(redirected).Request(releases,"text/html",default);throw new Exception("foreign host allowed");}
        catch (InvalidDataException) { }
        Check(redirect.Requests.Count==1,"LarpCity cannot redirect to the old GitHub endpoint");
        var pin=Releases.BuiltIn(GpuPlatform.Nvidia);
        var conflicting = pin with { Sha256=Hash, Checked=DateTimeOffset.UtcNow };
        LocalFiles.Save(Path.Combine(home,"gitea","stable.json"),conflicting);
        Check(service.Cached("stable")==null && Releases.PreferredOffer(conflicting,pin.Platform,"stable")==pin,
            "cached metadata cannot substitute a different build of the same stable version");
        foreach (string testTag in new[] { "v9.0-rc.1", "v9.0.0-alpha", "v9.0.0-BETA.2" })
        {
            var mislabeled = pin with { Tag=testTag, Asset=RuntimeName(testTag), Sha256=Hash };
            LocalFiles.Save(Path.Combine(home,"gitea","stable.json"), new {
                mislabeled.Tag, mislabeled.Asset, mislabeled.Bytes, mislabeled.AssetId, mislabeled.Sha256, mislabeled.CacheNote
            });
            var row = JsonSerializer.SerializeToElement(Row(testTag,false,"2026-12-16T22:00:53Z",
                Asset(mislabeled.Asset,mislabeled.Bytes,"sha256:"+Hash)));
            Check(service.Cached("stable")==null && Releases.PreferredOffer(mislabeled,pin.Platform,"stable")==pin &&
                Releases.SelectRelease(row,false,pin.Platform)==null,
                testTag+" stays out of stable offers even when the prerelease flag is missing or false");
        }
        LocalFiles.Save(Path.Combine(home,"gitea","stable.json"),pin);
        Check(service.Cached("stable")==pin, "the pinned archive remains usable offline");
        using var altered=new HttpClient(new Stub(r=>r.RequestUri!.AbsolutePath.EndsWith("SHA256SUMS.txt")
            ? Body($"{Hash}  {pin.Asset}") : Body(JsonSerializer.Serialize(Row(pin.Tag,false,"2026-12-11T19:04:15Z",Asset(pin.Asset,pin.Bytes,"sha256:"+Hash))))));
        try {await new Releases(home,altered).Check("stable",default);throw new Exception("replaced stable accepted");}
        catch(InvalidDataException e) {Check(e.Message.Contains("内置清单"),"same-tag replacement cannot override the stable pin");}
    }

    static async Task Files(string home)
    {
        var contents=Encoding.UTF8.GetBytes("test release content");
        var asset=new GitHubAsset("v1.4.0",false,default,RuntimeName("v1.4.0"),1,contents.Length,Convert.ToHexString(SHA256.HashData(contents)),"");
        int phase=0, tries=0;
        var cts=new CancellationTokenSource();
        using var http=new HttpClient(new Stub(r=>{
            tries++;
            if(phase==1 && tries==1) return new(HttpStatusCode.ServiceUnavailable);
            if(phase==2) cts.Cancel();
            return new(HttpStatusCode.OK){ Content=new ByteArrayContent(phase==0?new byte[contents.Length]:contents) };
        }));
        var feed=new GitHubReleases(http);
        string dest=Path.Combine(home,"files","package.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllText(dest,"existing");
        try {await feed.Download(GitHubReleases.Larp,asset,dest,Progress,default);throw new Exception("bad digest accepted");} catch(IOException) {}
        Check(File.ReadAllText(dest)=="existing" && Directory.GetFiles(Path.GetDirectoryName(dest)!).Length==1,"bad digest keeps prior file and removes partial downloads");
        phase=1;tries=0;
        await feed.Download(GitHubReleases.Larp,asset,dest,Progress,default);
        Check(File.ReadAllBytes(dest).SequenceEqual(contents) && tries==2,"successful retry commits verified contents");
        foreach (var repository in new[] { GitHubReleases.Larp, GitHubReleases.Launcher })
        foreach (string scenario in new[] { "resume", "ignored", "wrong-range", "416", "cancel" })
        {
            const int split = 5;
            int calls = 0;
            using var cancel = new CancellationTokenSource();
            using var interrupted = new HttpClient(new Stub(request => {
                calls++;
                if (repository == GitHubReleases.Larp && request.RequestUri!.Host!="git.larpcity.xyz")
                    throw new Exception("LARP download retry left the official host");
                long? offset = request.Headers.Range?.Ranges.Single().From;
                if (calls == 1)
                {
                    var incomplete = new ByteArrayContent(contents[..split]);
                    incomplete.Headers.ContentLength = contents.Length;
                    return new(HttpStatusCode.OK) { Content = incomplete };
                }
                if (calls == 2 && offset != split) throw new Exception("Lost verified transfer offset");
                if (scenario == "cancel") { cancel.Cancel(); cancel.Token.ThrowIfCancellationRequested(); }
                if (scenario == "416" && calls == 2) return new(HttpStatusCode.RequestedRangeNotSatisfiable);
                if (scenario == "ignored" || calls == 3 && scenario != "resume")
                {
                    if (calls == 3 && offset.HasValue) throw new Exception("Invalid partial file was reused");
                    return new(HttpStatusCode.OK) { Content = new ByteArrayContent(contents) };
                }
                if (calls == 2 && scenario == "resume")
                    return new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(repository==GitHubReleases.Larp
                        ? "https://git.larpcity.xyz/attachments/verified" : "https://release-assets.githubusercontent.com/verified") } };
                if (offset != split) throw new Exception("Range lost across redirect");
                var tail = new ByteArrayContent(contents[split..]);
                tail.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(scenario == "wrong-range" ? 0 : split, contents.Length-1, contents.Length);
                return new(HttpStatusCode.PartialContent) { Content = tail };
            }));
            File.WriteAllText(dest,"previous package");
            try { await new GitHubReleases(interrupted).Download(repository,asset,dest,Progress,cancel.Token); }
            catch (OperationCanceledException) when (scenario == "cancel") { }
            Check((scenario == "cancel" ? File.ReadAllText(dest)=="previous package" : File.ReadAllBytes(dest).SequenceEqual(contents)) &&
                Directory.GetFiles(Path.GetDirectoryName(dest)!).Length==1,repository+" interrupted transfer handles "+scenario);
        }
        File.WriteAllBytes(dest,contents);
        var pin=Releases.BuiltIn(GpuPlatform.Nvidia) with { Bytes=contents.Length };
        var selected=pin with { Tag=asset.Tag,Asset=asset.Name,Sha256=asset.Sha256 };
        Check(await Releases.IdentifyZip(dest,selected,pin,default)==selected,"same-sized local packages select the release by SHA-256");
        var blocked=new Stub(_=>new(HttpStatusCode.UnavailableForLegalReasons));
        using var restricted=new HttpClient(blocked);
        var service=new Releases(home,restricted);
        try {await service.Feed.Download(GitHubReleases.Larp,asset,dest,Progress,default);throw new Exception("blocked download succeeded");}
        catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.UnavailableForLegalReasons) { }
        Check(blocked.Requests.Count==1 && File.ReadAllBytes(dest).SequenceEqual(contents),"blocked asset is not retried and preserves the previous file");
        string cache=Path.Combine(home,"packages",selected.Sha256+"-"+selected.Asset);
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        Check(await service.OfflineSource(null,default)==PackageSource.Missing &&
            await service.OfflineSource(selected,default)==PackageSource.Missing,"a version record alone cannot be deployed offline");
        File.WriteAllBytes(cache,contents);
        Check(await service.OfflineSource(selected,default)==PackageSource.VerifiedCache &&
            await service.Package(selected,Progress,default,offline:true)==cache,"offline deployment verifies the downloaded installer");
        File.WriteAllBytes(cache,new byte[contents.Length]);
        Check(await service.OfflineSource(selected,default)==PackageSource.Missing,"offline detection rejects same-length corrupted bytes");
        try {await service.Package(selected,Progress,default,offline:true);throw new Exception("replaced package accepted");}
        catch(IOException) { }
        Check(blocked.Requests.Count==1 && await service.Package(selected,Progress,default,dest,offline:true)==dest,
            "replaced offline package does not trigger a download and verified ZIP import still works");
        phase=2;
        try {await feed.Download(GitHubReleases.Larp,asset,dest,Progress,cts.Token);throw new Exception("cancelled download committed");} catch(OperationCanceledException) {}
        Check(File.ReadAllBytes(dest).SequenceEqual(contents) && Directory.GetFiles(Path.GetDirectoryName(dest)!).Length==1,"download cancellation preserves the existing file");
        string staged=dest+".new", backup=dest+".previous";
        string original=LocalFiles.Hash(dest);
        File.WriteAllText(staged,"new executable image");
        string updated=LocalFiles.Hash(staged);
        File.Replace(staged,dest,backup,true);
        Check(LauncherUpdate.RestoreOriginal(dest,original,backup,updated) && LocalFiles.Hash(dest)==original && !File.Exists(backup),
            "verified backup atomically restores a failed launcher update");
        File.Move(dest,backup);
        Check(LauncherUpdate.RestoreOriginal(dest,original,backup,updated) && LocalFiles.Hash(dest)==original && !File.Exists(backup),
            "rollback recovers a missing launcher from a verified original");
        File.Move(dest,backup);
        File.WriteAllText(dest,"changed by another process");
        Check(!LauncherUpdate.RestoreOriginal(dest,original,backup,updated) && File.ReadAllText(dest)=="changed by another process" && File.Exists(backup),
            "rollback preserves files changed by another process");
        File.Delete(dest);
        File.WriteAllText(backup,"original but changed");
        Check(!LauncherUpdate.RestoreOriginal(dest,original,backup,updated) && !File.Exists(dest) && File.Exists(backup),
            "rollback refuses a corrupt backup even when the launcher is missing");
    }
    static void Ui(string home)
    {
        string tag="v9.0.0";
        bool blocked=true;
        bool githubDown=false;
        var testRelease=Releases.BuiltIn(GpuPlatform.Nvidia);
        var pin=Releases.BundledVodka;
        using var http=new HttpClient(new Stub(r=>
        {
            var uri=r.RequestUri!;
            HttpResponseMessage Release(string version,string name,long bytes,string hash) =>
                uri.AbsolutePath.EndsWith("SHA256SUMS.txt") ? Body($"{hash}  {name}") :
                Body(JsonSerializer.Serialize(Row(version,false,"2026-01-01T00:00:00Z",Asset(name,bytes,"sha256:"+hash))));
            if (uri.Host is GitHubReleases.VodkaHost or GitHubReleases.VodkaDownloads)
                return blocked || pin==null ? new(HttpStatusCode.Forbidden) : Release(pin.Tag,pin.Name,pin.Bytes,pin.Sha256);
            if (uri.Host==GitHubReleases.LarpHost)
                return blocked ? new(HttpStatusCode.UnavailableForLegalReasons) :
                    Release(testRelease.Tag,testRelease.Asset,testRelease.Bytes,testRelease.Sha256);
            return githubDown ? new(HttpStatusCode.ServiceUnavailable) : Body(LauncherRow(tag));
        }));
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var root=Directory.CreateDirectory(Path.Combine(home,"ui")).FullName;
        var win=new MainWindow(new Preferences{InstallRoot=root},new Releases(Path.Combine(home,"ui-cache"),http),false,home,[])
            {ShowInTaskbar=false,ShowActivated=false,WindowState=WindowState.Minimized};
        win.Show();
        var check=(Button)win.FindName("CheckButton");
        var apply=(Button)win.FindName("UpdateLauncherButton");
        var message=(TextBlock)win.FindName("LauncherStatus");
        void ClickAndWait(Button? action = null)
        {
            (action ?? check).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var stop=DateTime.UtcNow.AddSeconds(10);
            while(!check.IsEnabled && DateTime.UtcNow<stop)
                app.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
            if(!check.IsEnabled) throw new TimeoutException("Update UI did not finish");
        }
        Check(check.IsEnabled,"launcher checks available without a detected GPU");
        ClickAndWait();
        Check(apply.Visibility==Visibility.Visible && message.Text.Contains(tag),"manual check offers install and restart for a newer launcher");
        githubDown=true;
        ClickAndWait(apply);
        Check(apply.Visibility==Visibility.Collapsed && message.Text.Contains("失败"),
            "an unavailable release at install time invalidates the previous launcher offer");
        githubDown=false;
        ClickAndWait();
        Check(apply.Visibility==Visibility.Visible && message.Text.Contains(tag),"retry restores the update action after a failed install check");
        tag="v1.0.0";
        ClickAndWait(apply);
        Check(apply.Visibility==Visibility.Collapsed && message.Text.Contains("高于正式版") &&
            ((TextBlock)win.FindName("StatusText")).Text.Contains("无需更新"),
            "a withdrawn release does not trigger a downgrade or label a local build as the latest release");
        tag="v"+LauncherUpdate.Current.ToString(3);ClickAndWait();
        Check(apply.Visibility==Visibility.Collapsed && message.Text.Contains("最新正式版"),"manual refresh discovers the current version and clears stale update action");
        win.Close();
        var cache=Path.Combine(home,"ui-cache");
        LocalFiles.Save(Path.Combine(cache,"stable.json"),testRelease with { Checked=DateTimeOffset.UtcNow });
        win=new MainWindow(new Preferences{InstallRoot=root,Platform="nvidia"},new Releases(cache,http),false,home,[])
            {ShowInTaskbar=false,ShowActivated=false,WindowState=WindowState.Minimized};
        win.Show();
        check=(Button)win.FindName("CheckButton");
        var install=(Button)win.FindName("InstallButton");
        var note=(TextBlock)win.FindName("NetworkNote");
        message=(TextBlock)win.FindName("LauncherStatus");
        apply=(Button)win.FindName("UpdateLauncherButton");
        var releaseNote=(TextBlock)win.FindName("ReleaseNote");
        Check(message.Text.Contains("上次核对") && !message.Text.Contains("最新正式版"),
            "a cached launcher version is dated rather than announced as a live result");
        ClickAndWait();
        Check(note.Text.Contains("451") && (!Releases.Packaged || install.IsEnabled && note.Text.Contains("内置")),
            "a matching cached release is recognized as the embedded stable build after HTTP 451");
        Check(message.Text.Contains("最新正式版") && releaseNote.Text.Contains("未能确认 LARP"),
            "a successful manual launcher check is separate from an unavailable LARP feed");
        LocalFiles.Save(Path.Combine(cache,"stable.json"),testRelease with { Tag="v8.0.0", Asset=RuntimeName("v8.0.0"), Sha256=Hash });
        ClickAndWait();
        Check(!install.IsEnabled && ((Button)win.FindName("ZipButton")).IsEnabled && note.Text.Contains("451"),
            "metadata without its package disables direct deployment but keeps local import available");
        blocked=false;
        ClickAndWait();
        Check(install.IsEnabled && !note.Text.Contains("451") && !releaseNote.Text.Contains("未能确认"),
            "a recovered official feed clears the offline state");
        if(pin!=null)
        {
            ((ComboBox)win.FindName("EngineBox")).SelectedIndex=1;
            tag="v9.0.1"; blocked=true;
            ClickAndWait();
            Check(apply.Visibility==Visibility.Visible && message.Text.Contains(tag) &&
                releaseNote.Text.Contains("403") && releaseNote.Text.Contains("未能确认"),
                "a missing GPU or blocked VODKA site cannot hide the engine error or block a launcher update");
            blocked=false; githubDown=true;
            ClickAndWait();
            Check(apply.Visibility==Visibility.Collapsed && message.Text.Contains("失败") &&
                ((TextBlock)win.FindName("ChannelCaption")).Text=="官方稳定版" &&
                releaseNote.Text.Contains("与内置包一致") && !releaseNote.Text.Contains("403"),
                "an independent VODKA success is shown when GitHub fails and stale update actions are hidden");
            githubDown=false;
            var retry=(Task)typeof(MainWindow).GetMethod("CheckLauncher",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(win,[true])!;
            Check(retry.IsCompletedSuccessfully && apply.Visibility==Visibility.Visible && message.Text.Contains(tag),
                "a previous launcher failure cannot suppress a fresh check via a recent cached success");
        }
        win.Close();app.Shutdown();
    }
    internal static void Run(string home)
    {
        PortableFeeds(home).GetAwaiter().GetResult();
        CommunityFeeds(home).GetAwaiter().GetResult();
        VodkaFeed(home).GetAwaiter().GetResult();
        Feeds(home).GetAwaiter().GetResult();
        Files(home).GetAwaiter().GetResult();
        Ui(home);
    }
    internal static async Task Live(string home)
    {
        var api=new Releases(Path.Combine(home,"api"));
        using var limited=new HttpClient(new BlockApi());
        var site=new Releases(Path.Combine(home,"website"),limited);
        var launcher=await new LauncherUpdate(api).Check(default);
        var fallback=await new LauncherUpdate(site).Check(default);
        Check(launcher.Tag==fallback.Tag && launcher.Bytes==fallback.Bytes && launcher.Sha256==fallback.Sha256,
            "live launcher API and rate-limited website agree: "+launcher.Tag);
        foreach (string engine in new[] { "lmb", "clancy" })
        {
            var folder=Path.Combine(home,engine);
            var latest=await new VodkaRuntime(folder,api.Feed,engine).Latest(default);
            var fromWeb=await new VodkaRuntime(folder,site.Feed,engine).Latest(default);
            Check(fromWeb.Id==0 && fromWeb.Tag==latest.Tag && latest.Name==fromWeb.Name &&
                latest.Bytes==fromWeb.Bytes && latest.Sha256==fromWeb.Sha256,
                $"live {engine} release and website agree: {latest.Tag} ({latest.Bytes} bytes)");
        }
        Check(VodkaRuntime.Offer("emu",null) is {Tag:"v0.0.4",Name:"EMU-XBOX-v0.0.4-portable-windows-x64.zip",Bytes:194712764} pin &&
            GitHubReleases.ValidHash(pin.Sha256),"renamed EMU-XBOX retains the portable ZIP identity");
        await LiveVodka(home,api,site);
        await LiveLarp(home,api,site);
    }
    static async Task LiveVodka(string home, Releases api, Releases site)
    {
        var folder=Path.Combine(home,"vodka");
        GitHubAsset official;
        try { official=await new VodkaRuntime(folder,api.Feed).Latest(default); }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Gone
            or HttpStatusCode.UnavailableForLegalReasons or HttpStatusCode.TooManyRequests)
        {
            // An unavailable VODKA feed must not prevent the unrelated LARP checks.
            Console.WriteLine($"SKIP VODKA remote metadata and download: HTTP {(int)ex.StatusCode.Value}");
            if (Releases.BundledVodka is not {} pin) throw;
            var path=Path.Combine(home,"vodka-embedded.zip");
            Check(await Releases.CopyBundledVodka(pin,path,default) && new FileInfo(path).Length==pin.Bytes &&
                LocalFiles.Hash(path)==pin.Sha256, "offline VODKA archive matches embedded size and digest: "+pin.Tag);
            return;
        }
        var fallbackVodka=await new VodkaRuntime(folder,site.Feed).Latest(default);
        if (official.Id==0) Console.WriteLine("SKIP VODKA API comparison: only the official download site responded");
        Check(fallbackVodka.Id==0 && !official.Preview && !fallbackVodka.Preview &&
            official.Tag==fallbackVodka.Tag && official.Name==VodkaRuntime.AssetName &&
            fallbackVodka.Name==VodkaRuntime.AssetName && official.Bytes==fallbackVodka.Bytes &&
            official.Sha256==fallbackVodka.Sha256,
            $"live VODKA {(official.Id>0?"Gitea and download site agree":"download site recheck")}: {official.Tag} ({official.Bytes} bytes)");
        if (Releases.BundledVodka?.Tag==official.Tag)
            Check(Releases.IsBundledVodka(official), "VODKA release matches the embedded archive");
        var archive=await api.Feed.Download(GitHubReleases.Vodka,official,Path.Combine(home,"vodka-live.zip"),Progress,default);
        Check(new FileInfo(archive).Length==official.Bytes && LocalFiles.Hash(archive)==official.Sha256,
            "live VODKA Windows download passes the release SHA-256 check");
    }
    static async Task LiveLarp(string home, Releases api, Releases site)
    {
        foreach(var gpu in new[]{GpuPlatform.Nvidia,GpuPlatform.Amd})
        foreach(var channel in new[]{"stable","preview"})
        {
            ReleaseInfo live;
            try { live=await api.Check(channel,default,gpu); }
            catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.UnavailableForLegalReasons)
            {
                Console.WriteLine("SKIP LARP online release comparison and preview upgrade: HTTP 451");
                if(!Releases.Packaged)throw;
                foreach(var platform in new[]{GpuPlatform.Nvidia,GpuPlatform.Amd})
                {
                    var pin=Releases.BuiltIn(platform);
                    var offlineRoot=Path.Combine(home,"offline-"+platform);
                    var offline=new Installer(offlineRoot);
                    var package=await api.Package(pin,Progress,default,offline:true);
                    await offline.Install(package,pin,null,Progress,default);
                    string keys=Path.Combine(offlineRoot,"controls.ini");
                    File.AppendAllText(keys,"\n; Offline repair probe\n");
                    string expected=LocalFiles.Hash(keys);
                    await offline.Install(package,pin,null,Progress,default);
                    Check(LocalFiles.VersionAt(offlineRoot)==pin.BuildTag && LocalFiles.Hash(keys)==expected,
                        $"{platform} offline install and repair preserve controls: {pin.BuildTag}");
                }
                return;
            }
            ReleaseInfo[] pair=[live,await site.Check(channel,default,gpu)];
            Check(pair[0].Platform==gpu && pair[0].BuildTag==pair[1].BuildTag && pair[0].Bytes==pair[1].Bytes && pair[0].Sha256==pair[1].Sha256,
                $"live API and fallback {gpu} {channel}: {pair[0].BuildTag} ({pair[0].Bytes} bytes)");
            if (channel=="stable" && pair[0].BuildTag==Releases.BuiltIn(gpu).BuildTag)
                Check(Releases.IsBundled(pair[0]), $"{gpu} stable release matches the embedded archive");
        }
        foreach(var gpu in new[]{GpuPlatform.Nvidia,GpuPlatform.Amd})
            await LiveUpgrade(home,api,gpu);
    }

    static async Task LiveUpgrade(string home,Releases api,GpuPlatform gpu)
    {
        var root=Path.Combine(home,"runtime-"+gpu);
        var installer=new Installer(root);
        var stable=Releases.BuiltIn(gpu);
        var preview=api.Cached("preview",gpu)!;
        // Once the RC is superseded the only valid upgrade is RC -> stable.
        // Never bypass the production downgrade guard to exercise the live feed.
        var (first, next) = ReleaseInfo.CompareVersions(stable.BuildTag,preview.BuildTag)>0
            ? (preview, stable) : (stable, preview);
        await installer.Install(await api.Package(first,Progress,default),first,null,Progress,default);
        string controls=Path.Combine(root,"controls.ini");
        File.AppendAllText(controls,"\n; Update audit\n");
        string before=LocalFiles.Hash(controls);
        string marker=Path.Combine(root,"cache","upgrade-test.txt");
        LocalFiles.Text(marker,first.BuildTag);
        bool separate = next.SeparateCache(first.BuildTag);
        await installer.Install(await api.Package(next,Progress,default),next,null,Progress,default);
        Check(LocalFiles.VersionAt(root)==next.BuildTag && LocalFiles.Hash(controls)==before &&
              (separate ? !File.Exists(marker) : File.ReadAllText(marker)==first.BuildTag),
              $"official {gpu} upgrade preserves controls and applies the cache policy: {first.BuildTag} -> {next.BuildTag}");
        string probe=Path.Combine(root,"cache","after-upgrade.txt");
        LocalFiles.Text(probe,next.BuildTag);
        installer.Rollback();
        Check(LocalFiles.VersionAt(root)==first.BuildTag && LocalFiles.Hash(controls)==before &&
              File.ReadAllText(marker)==first.BuildTag &&
              (separate ? !File.Exists(probe) : File.ReadAllText(probe)==next.BuildTag),
              $"{gpu} rollback restores {first.BuildTag}, controls and the correct cache");
    }
}
