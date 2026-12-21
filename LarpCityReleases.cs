using System.Net;
using System.Text.RegularExpressions;

namespace LarpManager;

// LarpCity publishes on its own Gitea instance. Build every request from the
// known repository path, never from API-provided URLs, IDs or pagination links.
internal sealed partial class GitHubReleases
{
    internal const string LarpHost = "git.larpcity.xyz";
    internal const string LarpReleases = "https://" + LarpHost + "/" + Larp + "/releases";
    internal const string LarpApi = "https://" + LarpHost + "/api/v1/repos/" + Larp + "/releases";

    static bool IsTestTag(string tag) => Regex.IsMatch(tag, @"-(rc|alpha|beta)\b", RegexOptions.IgnoreCase);

    async Task<GitHubAsset> VerifyLarpManifest(GitHubAsset asset, CancellationToken ct)
    {
        using var res = await Request(DownloadUrl(Larp, asset.Tag, "SHA256SUMS.txt"), "text/plain", ct).ConfigureAwait(false);
        if (res.Content.Headers.ContentType?.MediaType == "text/html")
            throw new InvalidDataException("LarpCity 返回了网页，未取得校验清单。");
        string sums = await Text(res, ct, 256 * 1024).ConfigureAwait(false);
        string? hash = null;
        foreach (var line in sums.TrimStart('\uFEFF').Split('\n'))
        {
            var match = Regex.Match(line.Trim(), @"\A([a-fA-F0-9]{64})[ \t]+\*?([^/\\\s]+)\z");
            if (!match.Success || match.Groups[2].Value != asset.Name) continue;
            if (hash != null) throw new InvalidDataException("LarpCity 校验清单中存在同名的重复记录。");
            hash = match.Groups[1].Value.ToLowerInvariant();
        }
        if (hash == null) throw new InvalidDataException("LarpCity 校验清单缺少所选显卡完整包的 SHA-256。");
        if (asset.Sha256.Length != 0 && !hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("LarpCity 发布信息与校验清单不一致。");
        return asset with { Sha256 = hash };
    }

    async Task<GitHubAsset?> LarpFromWeb(bool preview, Func<string,bool> supportsTag,
        Func<string,string,bool> matches, CancellationToken ct)
    {
        for (int page = 1; page <= 12; page++)
        {
            using var response = await Request($"{LarpReleases}?page={page}", "text/html", ct).ConfigureAwait(false);
            string html = await Text(response, ct).ConfigureAwait(false);
            var titles = Regex.Matches(html, """<div\s+class="release-title-wrap">\s*<h4>\s*<a href="/larpcity/larp/releases/tag/([^"/]+)">""");
            GitHubAsset? best = null;
            for (int i = 0; i < titles.Count; i++)
            {
                var title = titles[i];
                string tag = title.Groups[1].Value;
                if (!supportsTag(tag) || !preview && IsTestTag(tag)) continue;
                string row = html[title.Index..(i+1 < titles.Count ? titles[i+1].Index : html.Length)];
                var stamp = Regex.Match(row, @"<relative-time\b[^>]*\bdatetime=""([^""]+)""");
                if (!stamp.Success || !DateTimeOffset.TryParse(stamp.Groups[1].Value, out var published)) continue;
                string labels = row[..stamp.Index];
                if (Regex.IsMatch(labels, @">\s*Draft\s*</span>", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(labels, @">\s*Pre-release\s*</span>", RegexOptions.IgnoreCase) != preview) continue;
                string prefix = Regex.Escape($"/{Larp}/releases/download/{tag}/");
                foreach (Match link in Regex.Matches(row, @"href=""(?:https://git\.larpcity\.xyz)?" + prefix + @"([^""/]+)"""))
                {
                    string name = link.Groups[1].Value;
                    if (!matches(tag,name)) continue;
                    var plain = Regex.Replace(row, @"</(?:h[1-6]|li|p)>", "\n", RegexOptions.IgnoreCase);
                    var lines = WebUtility.HtmlDecode(Regex.Replace(plain, "<[^>]+>", "")).Split('\n');
                    best = Newer(best, new(tag,preview,published,name,0,0,"",CacheImpact(lines)));
                    break;
                }
            }
            if (best != null)
            {
                using var file = await Request(DownloadUrl(Larp,best.Tag,best.Name), "application/octet-stream", ct, head:true).ConfigureAwait(false);
                if (file.Content.Headers.ContentLength is not (> 0 and <= MaxAsset) || file.Content.Headers.ContentType?.MediaType == "text/html")
                    throw new InvalidDataException("LarpCity 发布页未提供有效的完整包大小。");
                return best with { Bytes = file.Content.Headers.ContentLength.Value };
            }
            if (!html.Contains($"/{Larp}/releases?page={page+1}&",StringComparison.Ordinal)) break;
        }
        return null;
    }
}
