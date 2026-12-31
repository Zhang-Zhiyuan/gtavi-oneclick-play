using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpManager;

internal enum PackageSource { Online, Embedded, VerifiedCache, Missing }

public sealed record ReleaseInfo(string Tag, bool Preview, DateTimeOffset Published, string Asset, long AssetId, long Bytes,
    string Sha256, string CacheNote, DateTimeOffset Checked)
{
    public GpuPlatform Platform => Asset.EndsWith("-windows-amd-FULL.zip",StringComparison.OrdinalIgnoreCase) ? GpuPlatform.Amd : GpuPlatform.Nvidia;
    public string BuildTag => PlatformTag(Tag, Platform);
    internal static string PlatformTag(string tag, GpuPlatform? platform) =>
        platform == GpuPlatform.Amd && !tag.Contains("-amd",StringComparison.OrdinalIgnoreCase)
            ? Regex.Replace(tag, @"^(v[\d.]+)", "$1-amd", RegexOptions.IgnoreCase) : tag;
    // v1.4-rc.1 omits the patch number. Keep the real tag for downloads and BUILD.txt.
    internal const string BuildPattern = @"\bv\d+\.\d+(?:\.\d+|(?=(?:-amd)?-rc\.\d+\b))(?:[.-][0-9A-Za-z]+)*";
    internal static bool Supports(string tag, GpuPlatform platform) =>
        tag.Length <= 80 && Regex.IsMatch(tag, @"\Av\d{1,8}\.\d{1,8}(?:(?:-amd)?-rc\.\d{1,8}|\.\d{1,8}(?:\.\d{1,8})?(?:-amd(?:\.\d+)?)?(?:-(?:rc|alpha|beta)(?:[.-][a-z0-9]+)*)?)\z", RegexOptions.IgnoreCase) &&
        (platform == GpuPlatform.Amd || !tag.Contains("-amd",StringComparison.OrdinalIgnoreCase));
    internal static bool Matches(string tag,string name,GpuPlatform platform)
    {
        if (!Supports(tag, platform)) return false;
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
    public string Page => GitHubReleases.LarpReleases+"/tag/"+Uri.EscapeDataString(Tag);
    public void Validate()
    {
        if(string.IsNullOrEmpty(Tag) || string.IsNullOrEmpty(Asset) || CacheNote==null || !Matches(Tag,Asset,Platform) ||
           !Preview && GitHubReleases.IsTestTag(Tag) ||
           !GitHubReleases.ValidHash(Sha256) || AssetId<0 || Bytes<=0 || Bytes>GitHubReleases.MaxAsset)
            throw new InvalidDataException("官方发布信息或完整包的 SHA-256 不完整。");
    }
    public bool SeparateCache(string? current)
    {
        if(current==null || current.Equals(BuildTag,StringComparison.OrdinalIgnoreCase)) return false;
        if(current.Contains("-amd",StringComparison.OrdinalIgnoreCase) != (Platform==GpuPlatform.Amd)) return true;
        if(CacheNote.Contains("FULL",StringComparison.OrdinalIgnoreCase) || CacheNote.Contains("PARTIAL",StringComparison.OrdinalIgnoreCase)) return true;
        if(CacheNote.Contains("NONE",StringComparison.OrdinalIgnoreCase))
        {
            var versions=Regex.Matches(CacheNote,BuildPattern,RegexOptions.IgnoreCase).Select(x=>x.Value).ToArray();
            return !versions.Contains(current,StringComparer.OrdinalIgnoreCase);
        }
        return true;
    }
    public static int CompareVersions(string a,string b)
    {
        static (Version core,string suffix) Parts(string tag)
        {
            var m=Regex.Match(tag.Replace("-amd","",StringComparison.OrdinalIgnoreCase),@"^[vV](\d+\.\d+(?:\.\d+){0,2})(?:-(.*))?$");
            return (Version.TryParse(m.Groups[1].Value, out var v) ? new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision)) : new Version(0,0),m.Groups[2].Value);
        }
        var x=Parts(a);var y=Parts(b);var result=x.core.CompareTo(y.core);if(result!=0)return result;
        if(x.suffix=="" || y.suffix=="")return (x.suffix=="").CompareTo(y.suffix=="");
        static string[] Tokens(string suffix)=>Regex.Matches(suffix,@"[0-9]+|[a-zA-Z]+").Select(m=>m.Value).ToArray();
        var xs=Tokens(x.suffix);var ys=Tokens(y.suffix);
        for(int i=0;i<Math.Min(xs.Length,ys.Length);i++)
        {
            string left=xs[i],right=ys[i];
            bool ln=char.IsAsciiDigit(left[0]),rn=char.IsAsciiDigit(right[0]);
            if(ln!=rn)return ln?-1:1;
            if(ln)
            {
                left=left.TrimStart('0');right=right.TrimStart('0');
                result=left.Length.CompareTo(right.Length);
                if(result!=0)return result;
            }
            result=string.Compare(left,right,StringComparison.OrdinalIgnoreCase);
            if(result!=0)return result;
        }
        return xs.Length.CompareTo(ys.Length);
    }
}
public sealed record WorkProgress(string Text,int Percent=-1);

public sealed class Releases
{
    readonly string home;
    internal GitHubReleases Feed { get; }
    public Releases(string? home=null, HttpClient? client=null)
    {
        this.home=home??LocalFiles.UserFolder;
        Feed=new GitHubReleases(client);
    }
    internal string Home => home;
    static readonly IReadOnlyList<ReleaseInfo> pins = LoadPins("stable");
    internal static T Catalog<T>(string name) where T : class
    {
        using var data=typeof(Releases).Assembly.GetManifestResourceStream($"LarpManager.{name}.json")!;
        return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException("缺少内置版本清单。");
    }
    static IReadOnlyList<ReleaseInfo> LoadPins(string name)
    {
        var rows=Catalog<List<ReleaseInfo>>(name);
        foreach(var r in rows) r.Validate();
        return rows;
    }
    public static ReleaseInfo BuiltIn(GpuPlatform platform) => pins.Single(r => r.Platform == platform);
    internal static bool CanReturnToStable(string? current, ReleaseInfo target) =>
        Packaged && target == BuiltIn(target.Platform) && current != null &&
        ReleaseInfo.Supports(current, target.Platform) &&
        GitHubReleases.IsTestTag(current) &&
        ReleaseInfo.CompareVersions(current, target.BuildTag) > 0;

    internal static ReleaseInfo? PreferredOffer(ReleaseInfo? online, GpuPlatform platform, string channel)
    {
        // Preview builds are available only from an explicit online channel.
        if (channel == "preview") return online is { Preview: true } && online.Platform == platform ? online : null;
        var pin = BuiltIn(platform);
        return online == null || online.Platform != platform || online.Preview || GitHubReleases.IsTestTag(online.Tag) || ConflictsWithPin(online) ||
            ReleaseInfo.CompareVersions(online.BuildTag, pin.BuildTag) < 0
            ? pin : online;
    }
    internal static bool IsBundled(ReleaseInfo release) => pins.Any(pin =>
        pin.Preview == release.Preview && pin.Tag == release.Tag && pin.Asset == release.Asset && pin.Bytes == release.Bytes &&
        pin.Sha256.Equals(release.Sha256,StringComparison.OrdinalIgnoreCase));
    public static bool Packaged => LarpRuntimeBundles.Content.Included;
    internal static GitHubAsset? BundledVodka { get; } = Packaged ? Catalog<GitHubAsset>("vodka") : null;
    internal static bool IsBundledVodka(GitHubAsset offer) =>
        BundledVodka is {} pin && !offer.Preview && !pin.Preview && pin.Name == VodkaRuntime.AssetName &&
        offer.Tag == pin.Tag && offer.Name == pin.Name && offer.Bytes == pin.Bytes &&
        pin.Sha256.Equals(offer.Sha256,StringComparison.OrdinalIgnoreCase);
    internal static async Task<bool> CopyBundledVodka(GitHubAsset offer,string destination,CancellationToken ct)
    {
        if (!IsBundledVodka(offer)) return false;
        ct.ThrowIfCancellationRequested();
        string part=destination+"."+Guid.NewGuid().ToString("N")+".partial";
        try
        {
            using var input=LarpRuntimeBundles.Content.Open(offer.Name);
            using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                await input.CopyToAsync(output,131072,ct).ConfigureAwait(false);
            await VerifyFile(part,offer.Bytes,offer.Sha256,ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(part,destination);
            return true;
        }
        finally { if(File.Exists(part))File.Delete(part); }
    }
    string Index(string channel,GpuPlatform platform)=>Path.Combine(home,(channel=="preview"?"preview":"stable")+(platform==GpuPlatform.Amd?"-amd":"")+".json");
    static bool ConflictsWithPin(ReleaseInfo release) => !release.Preview &&
        ReleaseInfo.CompareVersions(release.BuildTag, BuiltIn(release.Platform).BuildTag) == 0 && !IsBundled(release);
    public ReleaseInfo? Cached(string channel,GpuPlatform platform=GpuPlatform.Nvidia)
    {
        try
        {
            var r=LocalFiles.Read<ReleaseInfo>(Index(channel,platform)); r.Validate();
            return r.Platform==platform && r.Preview==(channel=="preview") && !ConflictsWithPin(r) ? r : null;
        }catch(Exception e) when(e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException) {return null;}
    }
    static ReleaseInfo Runtime(GitHubAsset a) => new(a.Tag, a.Preview, a.Published, a.Name, a.Id, a.Bytes, a.Sha256, a.CacheNote, DateTimeOffset.UtcNow);
    internal static ReleaseInfo? SelectRelease(JsonElement root,bool preview,GpuPlatform platform) =>
        GitHubReleases.SelectApi(root, preview, (tag,name)=>ReleaseInfo.Matches(tag,name,platform) &&
            (preview || !GitHubReleases.IsTestTag(tag))) is {} found ? Runtime(found) : null;

    public async Task<ReleaseInfo> Check(string channel,CancellationToken ct,GpuPlatform platform=GpuPlatform.Nvidia)
    {
        var found=await Feed.Find(GitHubReleases.Larp, channel=="preview", tag=>ReleaseInfo.Supports(tag,platform),
            (tag,name)=>ReleaseInfo.Matches(tag,name,platform),ct).ConfigureAwait(false);
        var result=Runtime(found);
        result.Validate();
        if (ConflictsWithPin(result))
            throw new InvalidDataException("LarpCity 同版本完整包与内置清单不一致，已保留原版本。");
        ct.ThrowIfCancellationRequested();
        LocalFiles.Save(Index(channel,platform),result);
        return result;
    }
    string PackagePath(ReleaseInfo release) => Path.Combine(home,"packages",release.Sha256+"-"+release.Asset);

    internal async Task<PackageSource> OfflineSource(ReleaseInfo? release,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(release==null)return PackageSource.Missing;
        release.Validate();
        if(Packaged && IsBundled(release))return PackageSource.Embedded;
        try
        {
            var path=PackagePath(release);
            LocalFiles.NoLinks(path);
            await Verify(path,release,ct).ConfigureAwait(false);
            return PackageSource.VerifiedCache;
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return PackageSource.Missing;
        }
    }

    public async Task<string> Package(ReleaseInfo release,IProgress<WorkProgress> progress,CancellationToken ct,string? localZip=null,bool offline=false)
    {
        release.Validate();
        if(localZip!=null){progress.Report(new("正在校验本地完整包"));await Verify(localZip,release,ct);return localZip;}
        var dest=PackagePath(release);
        LocalFiles.NoLinks(dest);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if(File.Exists(dest))
        {
            progress.Report(new("正在校验已下载的安装包"));
            try{await Verify(dest,release,ct);return dest;}catch(InvalidDataException){/* Re-download a damaged cache entry. */}
        }
        if(Packaged && IsBundled(release))
        {
            progress.Report(new("正在读取并核验内置 "+release.Platform.Label()+" 完整包"));
            return await Task.Run(async () =>
            {
                string part=dest+"."+Guid.NewGuid().ToString("N")+".partial";
                try
                {
                    using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                        await LarpRuntimeBundles.Content.CopyLarp(release.Asset,release.Bytes,output,ct).ConfigureAwait(false);
                    await Verify(part,release,ct).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested(); File.Move(part,dest,true); return dest;
                }
                finally { if(File.Exists(part))File.Delete(part); }
            },ct).ConfigureAwait(false);
        }
        if(offline)throw new IOException("本地完整包缺失或未通过校验，请重新检查更新或选择匹配的本地 ZIP。");
        var asset = new GitHubAsset(release.Tag,release.Preview,release.Published,release.Asset,release.AssetId,release.Bytes,release.Sha256,release.CacheNote);
        return await Feed.Download(GitHubReleases.Larp,asset,dest,progress,ct).ConfigureAwait(false);
    }
    public static Task Verify(string path,ReleaseInfo r,CancellationToken ct) => VerifyFile(path,r.Bytes,r.Sha256,ct);
    static async Task VerifyFile(string path,long bytes,string digest,CancellationToken ct)
    {
        if(new FileInfo(path).Length!=bytes)throw new InvalidDataException("ZIP 大小与所选官方完整包不一致。");
        using var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        if(!Convert.ToHexString(await SHA256.HashDataAsync(f,ct).ConfigureAwait(false)).Equals(digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("ZIP 的 SHA-256 与官方发布记录不一致。");
    }
    internal static async Task<ReleaseInfo> IdentifyZip(string path, ReleaseInfo? selected, ReleaseInfo pin, CancellationToken ct)
    {
        long size=new FileInfo(path).Length;
        var candidates = new[] { selected, pin }.OfType<ReleaseInfo>().Where(r=>r.Bytes==size)
            .DistinctBy(r=>r.Sha256,StringComparer.OrdinalIgnoreCase).ToArray();
        if(candidates.Length==1) return candidates[0];
        if(candidates.Length>1)
        {
            using var input=File.OpenRead(path);
            string sha=Convert.ToHexString(await SHA256.HashDataAsync(input,ct).ConfigureAwait(false));
            if(candidates.FirstOrDefault(r=>r.Sha256.Equals(sha,StringComparison.OrdinalIgnoreCase)) is {} found)return found;
        }
        throw new InvalidDataException("此 ZIP 与所选通道或内置版的官方完整包不匹配。");
    }
}
