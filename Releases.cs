using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpManager;

public sealed record ReleaseInfo(string Tag, bool Preview, DateTimeOffset Published, string Asset, long AssetId, long Bytes,
    string Sha256, string CacheNote, DateTimeOffset Checked)
{
    public GpuPlatform Platform => Asset.EndsWith("-windows-amd-FULL.zip",StringComparison.OrdinalIgnoreCase) ? GpuPlatform.Amd : GpuPlatform.Nvidia;
    public string BuildTag => Platform == GpuPlatform.Amd && !Tag.Contains("-amd",StringComparison.OrdinalIgnoreCase)
        ? Regex.Replace(Tag, @"^(v[\d.]+)", "$1-amd", RegexOptions.IgnoreCase) : Tag;
    internal static bool Matches(string tag,string name,GpuPlatform platform)
    {
        if (!Regex.IsMatch(tag, @"\Av\d+\.\d+\.\d+(?:\.\d+)?(?:-amd(?:\.\d+)?)?(?:-(?:rc|alpha|beta)(?:[.-][a-z0-9]+)*)?\z", RegexOptions.IgnoreCase)) return false;
        if (platform == GpuPlatform.Nvidia)
            return !tag.Contains("-amd",StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(name,@"\Alarp-"+Regex.Escape(tag)+@"-windows(?:-nvidia)?-FULL\.zip\z",RegexOptions.IgnoreCase);
        var match = Regex.Match(name,@"\Alarp-(v[0-9a-z.-]+)-windows-amd-FULL\.zip\z",RegexOptions.IgnoreCase);
        if (!match.Success) return false;
        string prefix = match.Groups[1].Value;
        string normal = tag.Replace("-amd","",StringComparison.OrdinalIgnoreCase);
        return prefix.Equals(tag,StringComparison.OrdinalIgnoreCase) || prefix.Equals(normal,StringComparison.OrdinalIgnoreCase) ||
            prefix.Equals(Regex.Replace(normal,@"^(v[\d.]+)","$1-amd"),StringComparison.OrdinalIgnoreCase);
    }
    public string Page => "https://github.com/larpcity/larp/releases/tag/"+Uri.EscapeDataString(Tag);
    public void Validate()
    {
        if(string.IsNullOrEmpty(Tag) || string.IsNullOrEmpty(Asset) || !Matches(Tag,Asset,Platform) ||
           string.IsNullOrEmpty(Sha256) || !Regex.IsMatch(Sha256,@"\A[0-9a-fA-F]{64}\z") || AssetId<1 || Bytes<=0 || Bytes>2L*1024*1024*1024)
            throw new InvalidDataException("官方发布信息或完整包的 SHA-256 不完整。");
    }
    public bool SeparateCache(string? current)
    {
        if(current==null || current.Equals(BuildTag,StringComparison.OrdinalIgnoreCase)) return false;
        if(CacheNote.Contains("FULL",StringComparison.OrdinalIgnoreCase) || CacheNote.Contains("PARTIAL",StringComparison.OrdinalIgnoreCase)) return true;
        if(CacheNote.Contains("NONE",StringComparison.OrdinalIgnoreCase))
        {
            var versions=Regex.Matches(CacheNote,@"\bv\d+\.\d+\.\d+(?:[-.][a-zA-Z0-9]+)*").Select(x=>x.Value.TrimEnd('.')).ToArray();
            return !versions.Contains(current,StringComparer.OrdinalIgnoreCase);
        }
        return true;
    }
    public static int CompareVersions(string a,string b)
    {
        static (Version core,string suffix) Parts(string tag)
        {
            var m=Regex.Match(tag.Replace("-amd","",StringComparison.OrdinalIgnoreCase),@"^[vV](\d+\.\d+\.\d+(?:\.\d+)?)(?:-(.*))?$");
            return (m.Success?Version.Parse(m.Groups[1].Value):new Version(0,0),m.Groups[2].Value);
        }
        var x=Parts(a);var y=Parts(b);var result=x.core.CompareTo(y.core);if(result!=0)return result;
        if(x.suffix=="" || y.suffix=="")return (x.suffix=="").CompareTo(y.suffix=="");
        var xs=x.suffix.Split('.');var ys=y.suffix.Split('.');
        for(int i=0;i<Math.Min(xs.Length,ys.Length);i++)
        {
            result=int.TryParse(xs[i],out int xi)&&int.TryParse(ys[i],out int yi)?xi.CompareTo(yi):string.Compare(xs[i],ys[i],StringComparison.OrdinalIgnoreCase);
            if(result!=0)return result;
        }
        return xs.Length.CompareTo(ys.Length);
    }
}
public sealed record WorkProgress(string Text,int Percent=-1);

public sealed class Releases
{
    const string Api="https://api.github.com/repos/larpcity/larp";
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,AutomaticDecompression=DecompressionMethods.All}){Timeout=Timeout.InfiniteTimeSpan};
    readonly string home;
    public Releases(string? home=null){this.home=home??LocalFiles.UserFolder;}
    static readonly IReadOnlyList<ReleaseInfo> pins = LoadPins();
    static IReadOnlyList<ReleaseInfo> LoadPins()
    {
        using var data=typeof(Releases).Assembly.GetManifestResourceStream("LarpManager.stable.json")!;
        var rows=JsonSerializer.Deserialize<List<ReleaseInfo>>(data) ?? throw new InvalidDataException("缺少内置版本清单。");
        foreach(var r in rows) r.Validate();
        return rows;
    }
    public static ReleaseInfo BuiltIn(GpuPlatform platform) => pins.Single(r=>r.Platform==platform);
    public static bool Packaged => LarpRuntimeBundles.Content.Included;
    string Index(string channel,GpuPlatform platform)=>Path.Combine(home,(channel=="preview"?"preview":"stable")+(platform==GpuPlatform.Amd?"-amd":"")+".json");
    public ReleaseInfo? Cached(string channel,GpuPlatform platform=GpuPlatform.Nvidia)
    {
        try
        {
            var r=LocalFiles.Read<ReleaseInfo>(Index(channel,platform)); r.Validate();
            return r.Platform==platform && r.Preview==(channel=="preview")?r:null;
        }catch(Exception e) when(e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException) {return null;}
    }
    static async Task<HttpResponseMessage> Request(string url,string accept,CancellationToken ct)
    {
        var uri=new Uri(url);
        for(int i=0;i<7;i++)
        {
            if(uri.Scheme!="https" || !(uri.Host is "github.com" or "api.github.com" || uri.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("下载跳转到了非 GitHub 地址。");
            using var req=new HttpRequestMessage(HttpMethod.Get,uri);
            req.Headers.UserAgent.ParseAdd("LarpManager/1.0");req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
            var res=await Client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
            if((int)res.StatusCode is >=300 and <400 && res.Headers.Location!=null){uri=new Uri(uri,res.Headers.Location);res.Dispose();continue;}
            if(!res.IsSuccessStatusCode){var status=(int)res.StatusCode;res.Dispose();throw new HttpRequestException($"GitHub 返回 HTTP {status}。",null,(HttpStatusCode)status);}
            return res;
        }
        throw new HttpRequestException("GitHub 下载跳转次数过多。");
    }
    static async Task<ReleaseInfo?> FindRelease(string endpoint,bool preview,GpuPlatform platform,CancellationToken ct)
    {
        using var response=await Request(endpoint,"application/vnd.github+json",ct).ConfigureAwait(false);
        using var stream=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc=await JsonDocument.ParseAsync(stream,cancellationToken:ct).ConfigureAwait(false);
        return SelectRelease(doc.RootElement,preview,platform);
    }
    internal static ReleaseInfo? SelectRelease(JsonElement root,bool preview,GpuPlatform platform)
    {
        var rows=root.ValueKind==JsonValueKind.Array?root.EnumerateArray().ToArray():[root];
        var found=new List<ReleaseInfo>();
        foreach(var row in rows)
        {
            bool pre=row.GetProperty("prerelease").GetBoolean();
            if(row.GetProperty("draft").GetBoolean()||pre!=preview)continue;
            var tag=row.GetProperty("tag_name").GetString()??"";
            string body=row.GetProperty("body").GetString()??"";
            foreach(var a in row.GetProperty("assets").EnumerateArray())
            {
                var name=a.GetProperty("name").GetString()??"";
                if(!ReleaseInfo.Matches(tag,name,platform))continue;
                var digest=a.TryGetProperty("digest",out var d)?d.GetString()??"":"";
                string sha=digest.StartsWith("sha256:",StringComparison.OrdinalIgnoreCase)?digest[7..]:"";
                if(sha=="")
                {
                    var line=body.Split('\n').FirstOrDefault(v=>v.Contains(name,StringComparison.OrdinalIgnoreCase)&&Regex.IsMatch(v,@"\b[0-9a-fA-F]{64}\b"));
                    if(line!=null)sha=Regex.Match(line,@"\b[0-9a-fA-F]{64}\b").Value;
                }
                var note=body.Split('\n').FirstOrDefault(x=>x.Contains("shader cache impact",StringComparison.OrdinalIgnoreCase))??"";
                var candidate=new ReleaseInfo(tag,pre,row.GetProperty("published_at").GetDateTimeOffset(),name,a.GetProperty("id").GetInt64(),
                    a.GetProperty("size").GetInt64(),sha.ToLowerInvariant(),note.Trim(),DateTimeOffset.Now);
                try { candidate.Validate(); found.Add(candidate); } catch(InvalidDataException) { }
            }
        }
        var selected=found.OrderByDescending(r=>r.Published).FirstOrDefault();
        selected?.Validate();
        return selected;
    }
    public async Task<ReleaseInfo> Check(string channel,CancellationToken ct,GpuPlatform platform=GpuPlatform.Nvidia)
    {
        bool preview=channel=="preview";
        Exception? last=null;
        for(int attempt=0;attempt<3;attempt++)
        {
            try
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(22));
                ReleaseInfo? selected=null;
                if(!preview)
                {
                    try { selected=await FindRelease(Api+"/releases/latest",false,platform,deadline.Token).ConfigureAwait(false); }
                    catch(HttpRequestException ex) when(ex.StatusCode==HttpStatusCode.NotFound) { }
                }
                selected??=await FindRelease(Api+"/releases?per_page=50",preview,platform,deadline.Token).ConfigureAwait(false);
                if(selected==null)throw new InvalidDataException("官方列表没有可验证的 Windows "+platform.Label()+" 完整包。");
                LocalFiles.Save(Index(channel,platform),selected);
                return selected;
            }
            catch(Exception e) when((e is HttpRequestException or IOException or OperationCanceledException) && !ct.IsCancellationRequested)
            { last=e;if(attempt<2)await Task.Delay(500*(attempt+1),ct).ConfigureAwait(false); }
        }
        throw new IOException("无法检查官方发布。"+last?.Message,last);
    }
    public async Task<string> Package(ReleaseInfo release,IProgress<WorkProgress> progress,CancellationToken ct,string? localZip=null)
    {
        release.Validate();
        var dir=Path.Combine(home,"packages");Directory.CreateDirectory(dir);
        var dest=Path.Combine(dir,release.Sha256+"-"+release.Asset);
        if(localZip!=null){progress.Report(new("正在校验本地完整包"));await Verify(localZip,release,ct);return localZip;}
        if(File.Exists(dest))
        {
            progress.Report(new("正在校验已下载的安装包"));
            try{await Verify(dest,release,ct);return dest;}catch(InvalidDataException){/* Re-download a damaged cache entry. */}
        }
        var pin=BuiltIn(release.Platform);
        if(Packaged && release.Asset.Equals(pin.Asset,StringComparison.OrdinalIgnoreCase) && release.Sha256.Equals(pin.Sha256,StringComparison.OrdinalIgnoreCase))
        {
            progress.Report(new("正在读取并核验内置 "+release.Platform.Label()+" 完整包"));
            return await Task.Run(async () =>
            {
                string part=dest+"."+Guid.NewGuid().ToString("N")+".partial";
                try
                {
                    using var input=LarpRuntimeBundles.Content.Open(pin.Asset) ?? throw new InvalidDataException("启动器缺少内置完整包。");
                    using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                        await input.CopyToAsync(output,131072,ct).ConfigureAwait(false);
                    await Verify(part,release,ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested(); File.Move(part,dest,true); return dest;
                }
                finally { if(File.Exists(part))File.Delete(part); }
            },ct).ConfigureAwait(false);
        }
        string tag=Uri.EscapeDataString(release.Tag), name=Uri.EscapeDataString(release.Asset);
        string[] urls=[$"https://github.com/larpcity/larp/releases/download/{tag}/{name}",$"{Api}/releases/assets/{release.AssetId}"];
        Exception? last=null;
        for(int i=0;i<4;i++)
        {
            string part=dest+"."+Guid.NewGuid().ToString("N")+".partial";
            try
            {
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(45));
                var url=urls[i%2]+(i%2==1?"?download="+DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():"");
                using var res=await Request(url,"application/octet-stream",deadline.Token).ConfigureAwait(false);
                using var stream=await res.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                long count=0; int previous=-1;
                using(var f=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                {
                    var buf=new byte[131072]; int n;
                    while((n=await stream.ReadAsync(buf,deadline.Token).ConfigureAwait(false))>0)
                    {
                        deadline.CancelAfter(TimeSpan.FromSeconds(45)); count+=n;
                        if(count>release.Bytes)throw new InvalidDataException("下载数据超过官方文件大小。");
                        hash.AppendData(buf,0,n);await f.WriteAsync(buf.AsMemory(0,n),ct).ConfigureAwait(false);
                        int percent=(int)(count*100/release.Bytes);
                        if(percent!=previous){previous=percent;progress.Report(new($"下载 {release.Tag} · {count/1048576:N0} / {release.Bytes/1048576:N0} MB",percent));}
                    }
                    await f.FlushAsync(ct).ConfigureAwait(false);
                }
                if(count!=release.Bytes || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("安装包 SHA-256 校验失败。");
                File.Move(part,dest,true);return dest;
            }
            catch(Exception e) when((e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException) && !ct.IsCancellationRequested)
            {last=e;progress.Report(new("下载中断，正在重试官方来源"));if(i<3)await Task.Delay(600,ct).ConfigureAwait(false);}
            finally{if(File.Exists(part))File.Delete(part);}
        }
        throw new IOException("下载未完成。可以重试，或选择同一版本的官方完整 ZIP。"+last?.Message,last);
    }
    public static async Task Verify(string path,ReleaseInfo r,CancellationToken ct)
    {
        if(new FileInfo(path).Length!=r.Bytes)throw new InvalidDataException("ZIP 大小与所选官方完整包不一致。");
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        if(!Convert.ToHexString(await SHA256.HashDataAsync(f,ct).ConfigureAwait(false)).Equals(r.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("ZIP 的 SHA-256 与官方发布记录不一致。");
    }
}
