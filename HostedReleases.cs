using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed partial class GitHubReleases
{
    internal const string VodkaHost = "git.vodka.build";
    internal const string VodkaDownloads = "download.vodka.build";
    internal const string VodkaApi = "https://" + VodkaHost + "/api/v1/repos/" + Vodka + "/releases";
    const string Sums = "SHA256SUMS.txt";

    static string VodkaDownloadUrl(string tag) =>
        $"https://{VodkaDownloads}/{Uri.EscapeDataString(tag)}/{VodkaRuntime.AssetName}";

    // Both Gitea sites publish checksums separately. An API attachment id or
    // size is not a checksum. Require exactly one entry for the expected file.
    async Task<GitHubAsset> VerifyManifest(string repo, GitHubAsset asset, CancellationToken ct, long sumsId = 0)
    {
        string url = repo == Vodka && asset.Id == 0
            ? $"https://{VodkaDownloads}/{asset.Tag}/{Sums}" : DownloadUrl(repo, asset.Tag, Sums);
        using var res = await Request(url, "text/plain", ct, hubId:sumsId).ConfigureAwait(false);
        var uri = res.RequestMessage!.RequestUri!;
        if (repo == Vodka && uri.AbsolutePath != (uri.Host == VodkaHost
            ? $"/{Vodka}/releases/download/{asset.Tag}/{Sums}" : $"/{asset.Tag}/{Sums}"))
            throw new InvalidDataException("VODKA 校验清单的版本与发布记录不一致。");
        if (IsHub(repo) && !HubAttachment(url, uri, sumsId))
            throw new InvalidDataException("社区项目的校验清单跳转到了不同的地址。");
        string source = repo switch { Larp => "LarpCity", Vodka => "VODKA", _ => repo };
        string hash = await ReadChecksum(res, source, asset.Name, ct).ConfigureAwait(false);
        if (asset.Sha256.Length != 0 && !hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("发布信息与校验清单不一致。");
        return asset with { Sha256 = hash };
    }

    static async Task<string> ReadChecksum(HttpResponseMessage res, string source, string name, CancellationToken ct)
    {
        if (res.Content.Headers.ContentType?.MediaType == "text/html")
            throw new InvalidDataException($"{source} 返回了网页，未取得校验清单。");
        string sums = await Text(res, ct, 256 * 1024).ConfigureAwait(false);
        string? hash = null;
        foreach (var line in sums.TrimStart('\uFEFF').Split('\n'))
        {
            var match = Regex.Match(line.Trim(), @"\A([a-fA-F0-9]{64})[ \t]+\*?([^/\\\s]+)\z");
            if (!match.Success || match.Groups[2].Value != name) continue;
            if (hash != null) throw new InvalidDataException($"{source} 校验清单中存在同名的重复记录。");
            hash = match.Groups[1].Value.ToLowerInvariant();
        }
        return hash ?? throw new InvalidDataException($"{source} 校验清单缺少 {name} 的 SHA-256。");
    }

    // The official download site redirects /latest to a specific stable tag.
    // Pin that tag for HEAD, download and resume even if a new release appears.
    async Task<GitHubAsset> VodkaFromDownloads(CancellationToken ct)
    {
        using var res = await Request($"https://{VodkaDownloads}/latest/{Sums}", "text/plain", ct).ConfigureAwait(false);
        var uri = res.RequestMessage!.RequestUri!;
        string[] parts = uri.AbsolutePath.Split('/');
        if (uri.Host != VodkaDownloads || parts.Length != 3 || parts[2] != Sums || !VodkaRuntime.ValidTag(parts[1]))
            throw new InvalidDataException("VODKA 下载站未提供明确的正式版本，已停止更新。");
        string tag = parts[1];
        string hash = await ReadChecksum(res, "VODKA", VodkaRuntime.AssetName, ct).ConfigureAwait(false);
        using var file = await Request(VodkaDownloadUrl(tag), "application/octet-stream", ct, head:true).ConfigureAwait(false);
        if (file.Content.Headers.ContentLength is not (> 0 and <= MaxAsset) || file.Content.Headers.ContentType?.MediaType == "text/html")
            throw new InvalidDataException("VODKA 下载站未提供有效的 Windows 完整包大小。");
        return new(tag, false, DateTimeOffset.MinValue, VodkaRuntime.AssetName, 0, file.Content.Headers.ContentLength.Value, hash, "");
    }
}
