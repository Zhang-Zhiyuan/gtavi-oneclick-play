using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed record GitHubAsset(string Tag, bool Preview, DateTimeOffset Published, string Name,
    long Id, long Bytes, string Sha256, string CacheNote);

internal sealed partial class GitHubReleases
{
    internal const string Larp = "larpcity/larp";
    internal const string Vodka = "skuza/vodka";
    internal const string Reborn = "leoH967/VodkaReborn";
    internal const string Launcher = "Zhang-Zhiyuan/gtavi-oneclick-play";
    internal const long MaxAsset = 2L * 1024 * 1024 * 1024;
    static readonly HttpClient Shared = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All
    }) { Timeout = Timeout.InfiniteTimeSpan };
    readonly HttpClient client;
    internal GitHubReleases(HttpClient? client = null) => this.client = client ?? Shared;
    internal static string DownloadUrl(string repo, string tag, string name) =>
        (repo switch { Larp => LarpReleases, Vodka => VodkaRuntime.Repository + "/releases",
            Continued or Anachronic => $"{Hub}/{repo}/releases",
            _ => $"https://github.com/{repo}/releases" }) +
        $"/download/{Uri.EscapeDataString(PublishedTag(repo, tag))}/{Uri.EscapeDataString(name)}";

    internal async Task<HttpResponseMessage> Request(string url, string accept, CancellationToken ct, bool head = false, long offset = 0, long hubId = 0)
    {
        var uri = new Uri(url);
        bool larp = uri.Host == LarpHost;
        bool vodka = uri.Host is VodkaHost or VodkaDownloads;
        bool hub = uri.Host == HubHost;
        string source = larp ? "LarpCity" : vodka ? "VODKA" : hub ? "GTA Hub" : "GitHub";
        for (int i = 0; i < 8; i++)
        {
            if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                !(hub ? HubAttachment(url, uri, hubId) : larp ? uri.Host == LarpHost : vodka ? uri.Host is VodkaHost or VodkaDownloads :
                    uri.Host is "github.com" or "api.github.com" ||
                    uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"发布文件跳转到了非 {source} 地址。");
            var response = await Headers(uri, accept, head, offset, ct).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is {} location)
            {
                response.Dispose();
                uri = new Uri(uri, location);
                continue;
            }
            if (response.IsSuccessStatusCode) return response;
            var status = response.StatusCode;
            response.Dispose();
            if (status == HttpStatusCode.UnavailableForLegalReasons)
                throw new HttpRequestException($"{source} 已限制访问此发布源（HTTP 451）。", null, status);
            string error = status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                ? $"{source} 请求受限（HTTP {(int)status}）。" : $"{source} 返回 HTTP {(int)status}。";
            throw new HttpRequestException(error, null, status);
        }
        throw new HttpRequestException($"{source} 发布文件跳转次数过多。");
    }

    async Task<HttpResponseMessage> Headers(Uri uri, string accept, bool head, long offset, CancellationToken ct)
    {
        // The asset transfer has its own retry budget.
        int retries = head || accept != "application/octet-stream" ? 2 : 0;
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(head ? HttpMethod.Head : HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("GTAVI-OneClick-Play/" + LauncherUpdate.Current.ToString(3));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
            if (uri.Host == LarpHost && accept == "text/html") request.Headers.AcceptLanguage.ParseAdd("en-US");
            if (offset > 0) request.Headers.Range = new RangeHeaderValue(offset, null);
            try
            {
                var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.RequestMessage ??= request;
                return response;
            }
            catch (HttpRequestException ex) when (attempt < retries && ex.StatusCode == null &&
                (ex.HttpRequestError is HttpRequestError.ConnectionError or HttpRequestError.ResponseEnded ||
                 ex.HttpRequestError == HttpRequestError.SecureConnectionError && ex.InnerException is IOException))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), ct).ConfigureAwait(false);
            }
        }
    }

    static async Task<string> Text(HttpResponseMessage response, CancellationToken ct, int limit = 12 * 1024 * 1024)
    {
        using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var output = new MemoryStream();
        byte[] buffer = new byte[32768];
        int n;
        while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (output.Length + n > limit) throw new InvalidDataException("发布清单过大。");
            output.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }

    internal static bool ValidHash(string? hash) => hash is { Length: 64 } && hash.All(char.IsAsciiHexDigit);
    static GitHubAsset? Newer(GitHubAsset? a, GitHubAsset? b)
    {
        if (a == null) return b;
        if (b == null) return a;
        int order = ReleaseInfo.CompareVersions(a.Tag, b.Tag);
        return order > 0 || order == 0 && a.Published >= b.Published ? a : b;
    }
    static string Field(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    static long Number(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? n : 0;

    // Stable releases can list different cache impacts for different source
    // versions. Only an explicit, exact source tagged NONE permits reuse.
    static string CacheImpact(string[] lines)
    {
        int start = Array.FindIndex(lines, line => line.Contains("shader cache impact", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return "";
        string header = lines[start].Trim();
        if (!header.TrimStart('#', ' ').Equals("Shader cache impact", StringComparison.OrdinalIgnoreCase)) return header;
        var reusable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines.Skip(start + 1))
        {
            if (line.TrimStart().StartsWith('#')) break;
            var rule = Regex.Match(line, @"^\s*-?\s*\**Coming from `?(v[\w.-]+)`?( \(any platform\))?:\s*(.*)$", RegexOptions.IgnoreCase);
            if (!rule.Success) continue;
            string tag = rule.Groups[1].Value;
            if (!ReleaseInfo.Supports(tag, GpuPlatform.Amd)) continue;
            var targets = rule.Groups[3].Value.Trim(' ', '\t', '\r', '.', '*').Equals("NONE", StringComparison.OrdinalIgnoreCase)
                ? reusable : blocked;
            targets.Add(tag);
            if (rule.Groups[2].Success) targets.Add(ReleaseInfo.PlatformTag(tag, GpuPlatform.Amd));
        }
        reusable.ExceptWith(blocked);
        return reusable.Count == 0 ? header : "NONE from " + string.Join(" ", reusable);
    }

    internal static GitHubAsset? SelectApi(JsonElement root, bool preview, Func<string, string, bool> matches, bool hasManifest = false)
    {
        GitHubAsset? best = null;
        foreach (var row in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray() : [root])
        {
            if (row.ValueKind != JsonValueKind.Object ||
                !row.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !row.TryGetProperty("prerelease", out var pre) || pre.ValueKind != (preview ? JsonValueKind.True : JsonValueKind.False) ||
                !row.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;
            string tag = Field(row, "tag_name");
            if (hasManifest && !preview && IsTestTag(tag)) continue;
            if (!DateTimeOffset.TryParse(Field(row, "published_at"), out var published)) continue;
            string[] lines = Field(row, "body").Split('\n');
            foreach (var file in assets.EnumerateArray())
            {
                if (file.ValueKind != JsonValueKind.Object) continue;
                string name = Field(file, "name");
                if (!matches(tag, name) || file.TryGetProperty("state", out _) && Field(file, "state") != "uploaded") continue;
                long length = Number(file, "size"), id = Number(file, "id");
                if (id <= 0 || length is <= 0 or > MaxAsset) continue;
                string digest = Field(file, "digest");
                string hash = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : "";
                if (digest.Length == 0)
                {
                    string exact = @"(?<![\w.-])" + Regex.Escape(name) + @"(?![\w.-])";
                    var hashes = lines.Where(s => Regex.IsMatch(s, exact, RegexOptions.IgnoreCase))
                        .SelectMany(s => Regex.Matches(s, @"\b[0-9a-fA-F]{64}\b").Select(m => m.Value.ToLowerInvariant())).Distinct().ToArray();
                    if (hashes.Length == 1) hash = hashes[0];
                }
                // Both self-hosted APIs omit digests. Their per-tag manifests
                // are mandatory before a release is cached or offered.
                if (!ValidHash(hash) && (!hasManifest || digest.Length != 0)) continue;
                string note = CacheImpact(lines);
                best = Newer(best, new(tag, preview, published, name, id, length, hash.ToLowerInvariant(), note));
            }
        }
        return best;
    }

    async Task<GitHubAsset?> FromApi(string repo, bool preview, Func<string,string,bool> matches, CancellationToken ct)
    {
        bool larp = repo == Larp;
        string api = repo switch { Larp => LarpApi, Vodka => VodkaApi, _ => $"https://api.github.com/repos/{repo}/releases" };
        string accept = repo is Larp or Vodka ? "application/json" : "application/vnd.github+json";
        if (!preview)
        {
            try
            {
                using var latest = await Request(api + "/latest", accept, ct).ConfigureAwait(false);
                using var json = JsonDocument.Parse(await Text(latest, ct).ConfigureAwait(false));
                var result = SelectApi(json.RootElement, false, matches, repo is Larp or Vodka);
                if (result != null || repo != Larp) return result;
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound && repo == Larp) { }
        }
        GitHubAsset? best = null;
        for (int page = 1; ; page++)
        {
            if (page > 12) throw new InvalidDataException("发布清单分页过多。");
            string query = larp ? "limit=50" : "per_page=100";
            using var response = await Request($"{api}?{query}&page={page}", accept, ct).ConfigureAwait(false);
            using var json = JsonDocument.Parse(await Text(response, ct).ConfigureAwait(false));
            best = Newer(best, SelectApi(json.RootElement, preview, matches, larp));
            if (!response.Headers.TryGetValues("Link", out var links) || !links.Any(v => v.Contains("rel=\"next\"", StringComparison.Ordinal))) return best;
        }
    }

    async Task<GitHubAsset?> WebAsset(string repo, string tag, bool preview, DateTimeOffset published,
        Func<string,string,bool> matches, CancellationToken ct)
    {
        using var response = await Request($"https://github.com/{repo}/releases/expanded_assets/{Uri.EscapeDataString(tag)}", "text/html", ct).ConfigureAwait(false);
        string html = await Text(response, ct).ConfigureAwait(false);
        string prefix = $"/{repo}/releases/download/{tag}/";
        foreach (Match row in Regex.Matches(html, @"<li\b[^>]*>.*?</li>", RegexOptions.Singleline))
        {
            var link = Regex.Match(row.Value, "href=\"" + Regex.Escape(prefix) + "([^\"/]+)\"", RegexOptions.IgnoreCase);
            if (!link.Success) continue;
            string name = Uri.UnescapeDataString(link.Groups[1].Value);
            if (!matches(tag, name)) continue;
            var digest = Regex.Match(row.Value, @">sha256:([0-9a-fA-F]{64})<");
            if (!digest.Success) continue;
            using var file = await Request(DownloadUrl(repo, tag, name), "application/octet-stream", ct, head: true).ConfigureAwait(false);
            if (file.Content.Headers.ContentLength is not (> 0 and <= MaxAsset) || file.Content.Headers.ContentType?.MediaType == "text/html") continue;
            return new(tag, preview, published, name, 0, file.Content.Headers.ContentLength.Value, digest.Groups[1].Value.ToLowerInvariant(), "");
        }
        return null;
    }
    async Task<GitHubAsset?> FromWeb(string repo, bool preview, Func<string,bool> supportsTag, Func<string,string,bool> matches, CancellationToken ct)
    {
        if (repo == Larp) return await LarpFromWeb(preview, supportsTag, matches, ct).ConfigureAwait(false);
        if (preview) return null;
        if (repo == Vodka) return await VodkaFromDownloads(ct).ConfigureAwait(false);
        using var latest = await Request($"https://github.com/{repo}/releases/latest", "text/html", ct).ConfigureAwait(false);
        var final = latest.RequestMessage!.RequestUri!;
        string prefix = $"/{repo}/releases/tag/";
        if (final.Host != "github.com" || !final.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        string tag = Uri.UnescapeDataString(final.AbsolutePath[prefix.Length..]);
        return supportsTag(tag) ? await WebAsset(repo, tag, false, DateTimeOffset.MinValue, matches, ct).ConfigureAwait(false) : null;
    }

    internal async Task<GitHubAsset> Find(string repo, bool preview, Func<string,bool> supportsTag,
        Func<string,string,bool> matches, CancellationToken ct)
    {
        if (repo == Vodka && preview) throw new InvalidDataException("VODKA 仅支持正式版。");
        GitHubAsset? found = null;
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                found = await FromApi(repo, preview, matches, deadline.Token).ConfigureAwait(false);
                if (repo == Vodka && found != null)
                    return await VerifyManifest(Vodka, found, deadline.Token).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.UnavailableForLegalReasons) { throw; }
            catch (InvalidDataException) when (repo == Vodka && found != null) { throw; }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
            { /* Keep a resolved VODKA tag if only its manifest request failed. */ }
        }
        ct.ThrowIfCancellationRequested();
        using var web = CancellationTokenSource.CreateLinkedTokenSource(ct);
        web.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            if (repo == Vodka && found != null)
                return await VerifyManifest(Vodka, found with { Id = 0 }, web.Token).ConfigureAwait(false);
            found ??= await FromWeb(repo, preview, supportsTag, matches, web.Token).ConfigureAwait(false);
            if (repo is Larp or Reborn && found != null)
                found = await VerifyManifest(repo, found, web.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new IOException(repo switch { Larp => "连接 LarpCity 发布站超时，请稍后重试。",
            Vodka => "连接 VODKA 官方下载站超时，请稍后重试。", _ => "连接 GitHub 发布页超时，请稍后重试。" }); }
        return found ?? throw new InvalidDataException(repo switch {
            Launcher => "最新正式 Release 缺少可校验的 Windows x64 启动器。",
            Vodka => "VODKA 最新正式版缺少可校验的 vodka-win64.zip。",
            _ => "所选通道没有可校验的对应显卡 Windows 完整包。" });
    }

    internal async Task<string> Download(string repo, GitHubAsset asset, string destination,
        IProgress<WorkProgress> progress, CancellationToken ct)
    {
        LocalFiles.NoLinks(destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string part = destination + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            Exception? last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                string url = repo switch
                {
                    // Prefer the dedicated file host. Retry the exact same
                    // version on the release host before returning to it.
                    Vodka when attempt != 1 => VodkaDownloadUrl(asset.Tag),
                    Launcher when attempt == 1 && asset.Id > 0 =>
                        $"https://api.github.com/repos/{repo}/releases/assets/{asset.Id}?download={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                    _ => DownloadUrl(repo, asset.Tag, asset.Name)
                };
                try
                {
                    await Transfer(url, asset, part, progress, ct).ConfigureAwait(false);
                    using (var file = File.OpenRead(part))
                    {
                        var digest = await SHA256.HashDataAsync(file, ct).ConfigureAwait(false);
                        if (!Convert.ToHexString(digest).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("下载文件的 SHA-256 与发布清单不一致。");
                    }
                    ct.ThrowIfCancellationRequested();
                    File.Move(part, destination, true);
                    return destination;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.UnavailableForLegalReasons) { throw; }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
                {
                    last = ex;
                    if (ex is InvalidDataException or HttpRequestException { StatusCode: HttpStatusCode.RequestedRangeNotSatisfiable })
                        File.Delete(part);
                    if (attempt == 2) break;
                    progress.Report(new("下载中断，正在重试官方来源…"));
                    await Task.Delay(400 * (attempt + 1), ct).ConfigureAwait(false);
                }
            }
            throw new IOException("未取得通过校验的发布文件。" + last?.Message, last);
        }
        finally { if (File.Exists(part)) File.Delete(part); }
    }

    async Task Transfer(string url, GitHubAsset asset, string part, IProgress<WorkProgress> progress, CancellationToken ct)
    {
        var previous = new FileInfo(part);
        long offset = previous.Exists && previous.Length < asset.Bytes ? previous.Length : 0;
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeout = TimeSpan.FromSeconds(45);
        idle.CancelAfter(timeout);
        using var response = await Request(url, "application/octet-stream", idle.Token, offset: offset, hubId: asset.Id).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;
            if (range?.Unit != "bytes" || range.From != offset || range.To != asset.Bytes - 1 || range.Length != asset.Bytes)
                throw new InvalidDataException("续传响应的文件范围与发布清单不一致。");
        }
        else if (response.StatusCode == HttpStatusCode.OK) offset = 0;
        else throw new InvalidDataException("下载响应缺少发布文件。");
        if (response.Content.Headers.ContentLength is long size && size != asset.Bytes - offset)
            throw new InvalidDataException("下载响应大小与发布清单不一致。");
        using var input = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
        using var output = new FileStream(part, offset > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 131072, true);
        byte[] buffer = new byte[131072];
        long count = offset;
        int n, lastPercent = -1;
        while ((n = await input.ReadAsync(buffer, idle.Token).ConfigureAwait(false)) > 0)
        {
            idle.CancelAfter(timeout);
            count += n;
            if (count > asset.Bytes) throw new InvalidDataException("下载内容超过发布文件大小。");
            await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            int percent = (int)(count * 100 / asset.Bytes);
            if (percent != lastPercent)
            {
                progress.Report(new($"下载 {asset.Tag} · {count / 1048576:N0} / {asset.Bytes / 1048576:N0} MiB", percent));
                lastPercent = percent;
            }
        }
        if (count != asset.Bytes) throw new EndOfStreamException("下载连接在文件接收完整前已关闭。");
    }
}
