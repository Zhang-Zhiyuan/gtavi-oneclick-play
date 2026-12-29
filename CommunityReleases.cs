using System.Text.Json;

namespace LarpManager;

internal sealed partial class GitHubReleases
{
    internal const string HubHost = "git.gtahub.st";
    internal const string Hub = "https://" + HubHost;
    internal const string Continued = "ClemEsBot1/vodka-continued";
    internal const string Anachronic = "LITH/anachronic";
    internal static bool IsHub(string repo) => repo is Continued or Anachronic;

    // Forgejo redirects attachments to a CDN whose path carries the same
    // project, tag, numeric attachment ID and filename. Do not trust other paths.
    static bool HubAttachment(string original, Uri target, long id)
    {
        if (target.AbsoluteUri == original) return true;
        if (id <= 0 || target.Host != "lucia.st") return false;
        var parts = new Uri(original).AbsolutePath.Split('/');
        if (parts is not ["", var owner, var project, "releases", "download", var tag, var file] ||
            !IsHub(owner + "/" + project)) return false;
        return target.AbsoluteUri == $"https://lucia.st/git/{owner}/{project}/{tag}/{id}/{file}";
    }

    // Local build records have canonical vX.Y.Z tags. The Continued project
    // uses a different prefix on the server, including its checksum URLs.
    static string PublishedTag(string repo, string tag) =>
        repo == Continued ? "vodka-continued-" + tag[1..] : tag;

    internal async Task<GitHubAsset> HubRelease(string engine, CancellationToken ct)
    {
        string repo = VodkaRuntime.Source(engine);
        if (!IsHub(repo)) throw new ArgumentOutOfRangeException(nameof(engine));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            string api = $"{Hub}/api/v1/repos/{repo}/releases/latest";
            using var response = await Request(api, "application/json", deadline.Token).ConfigureAwait(false);
            if (response.RequestMessage?.RequestUri?.AbsoluteUri != api)
                throw new InvalidDataException("项目发布地址发生变化，请先核对维护者。");
            using var json = JsonDocument.Parse(await Text(response, deadline.Token, 1024 * 1024).ConfigureAwait(false));
            var release = json.RootElement;
            if (release.ValueKind != JsonValueKind.Object) throw new InvalidDataException("发布记录格式无效。");
            var raw = Field(release, "tag_name");
            const string prefix = "vodka-continued-";
            var tag = repo == Continued && raw.StartsWith(prefix, StringComparison.Ordinal) ? "v" + raw[prefix.Length..] : raw;
            if (!VodkaRuntime.ValidTag(tag) || PublishedTag(repo, tag) != raw ||
                Field(release,"html_url") != $"{Hub}/{repo}/releases/tag/{raw}")
                throw new InvalidDataException("无法确认社区项目和正式版本。");
            string file = VodkaRuntime.Package(engine, tag);
            var asset = SelectApi(release, false, (t,n) => t == raw && n == file, hasManifest:true)
                ?? throw new InvalidDataException($"正式版缺少 {file}。");
            var attachments = release.GetProperty("assets").EnumerateArray().ToArray();
            long sumsId = 0;
            foreach (var name in new[] { file, Sums })
            {
                var matches = attachments.Where(a => a.ValueKind == JsonValueKind.Object && Field(a,"name") == name).ToArray();
                if (matches.Length != 1 || Number(matches[0], "id") <= 0 || Field(matches[0],"browser_download_url") != DownloadUrl(repo, tag, name))
                    throw new InvalidDataException($"发布附件重复、缺失或来源不一致。{name}");
                if (name == Sums) sumsId = Number(matches[0], "id");
            }
            return await VerifyManifest(repo, asset with { Tag = tag }, deadline.Token, sumsId).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException("社区项目更新检查超时。");
        }
    }
}
