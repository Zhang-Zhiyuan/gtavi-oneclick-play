using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;

namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    // Continued 1.1.4 / 1.1.5 use the same D3D12, DLSS, FSR and Streamline
    // pins as the embedded LarpCity / Streamline distributions. Do not run
    // the PowerShell installer from the downloaded release.
    static async Task InstallContinuedGraphics(string stage, CancellationToken ct)
    {
        await using var buffer = await OpenNvidiaBundle(stage, ct).ConfigureAwait(false);
        using var zip = new ZipArchive(buffer, ZipArchiveMode.Read, leaveOpen:true);
        foreach (string relative in new[]
        {
            "D3D12/D3D12Core.dll", "D3D12/LICENSE-Microsoft-Agility-SDK.txt",
            "dlss/nvngx_dlss.dll", "dlss/LICENSE-NVIDIA-RTX-SDKs.txt",
            "fsr/amd_fidelityfx_loader_dx12.dll", "fsr/amd_fidelityfx_upscaler_dx12.dll",
            "fsr/amd_fidelityfx_framegeneration_dx12.dll", "fsr/LICENSE-AMD-FSR-SDK.md",
            "fsr/THIRD-PARTY-NOTICE-AMD-FSR-SDK.md"
        })
        {
            ct.ThrowIfCancellationRequested();
            var entry = zip.GetEntry("Larp/bin/" + relative)
                ?? throw new InvalidDataException("内置图形运行库缺少 " + relative);
            string path = LocalFiles.Inside(stage, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path);
        }

        using var manifest = typeof(CommunityDlssg).Assembly.GetManifestResourceStream("LarpManager.community-dlssg.xml")!;
        foreach (var part in XDocument.Load(manifest).Descendants("CommunityPart"))
        {
            if ((string?)part.Attribute("Archive") != "streamline") continue;
            ct.ThrowIfCancellationRequested();
            string path = LocalFiles.Inside(stage, (string)part.Attribute("Include")!);
            string digest = (string)part.Attribute("Expected")!;
            using var payload = CommunityDlssgBundle.Payload.Open(digest)
                ?? throw new IOException("请使用内置 Streamline 运行库的完整启动器。");
            LocalFiles.AtomicWrite(path, output => payload.CopyTo(output));
            if (LocalFiles.Hash(path) != digest) throw new InvalidDataException("内置 Streamline 运行库校验失败。");
        }
    }

    readonly record struct ContinuedFile(string Member, string Relative, string Digest);

    // Limit reuse to the exact files from an existing, managed installation.
    // A stale sibling's metadata must never prevent a clean installation.
    IEnumerable<string> ContinuedSources(VodkaBuild? old, string larp)
    {
        if (old != null) yield return BuildPath(old);
        foreach (var home in new[] { Root, larp }.Where(Path.IsPathFullyQualified)
            .Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? source = null;
            try
            {
                var sibling = new VodkaRuntime(Path.Combine(home, "Vodka"), feed);
                if (sibling.Installed() is {} build) source = sibling.BuildPath(build);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException) { }
            if (source != null) yield return source;
        }
    }

    static bool ReuseContinued(string source, string stage, ContinuedFile[] files)
    {
        try
        {
            foreach (var file in files)
            {
                string from = LocalFiles.Inside(source, file.Relative);
                LocalFiles.NoLinks(from);
                if (!File.Exists(from) || LocalFiles.Hash(from) != file.Digest) return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        foreach (var file in files)
        {
            string to = LocalFiles.Inside(stage, file.Relative);
            LocalFiles.CopyAtomic(LocalFiles.Inside(source, file.Relative), to);
            if (LocalFiles.Hash(to) != file.Digest) throw new InvalidDataException("复制时运行库发生变化：" + file.Relative);
        }
        return true;
    }

    async Task InstallContinued(string stage, VodkaBuild? old, string larp, bool legacy,
        IProgress<WorkProgress> progress, CancellationToken ct)
    {
        const string verifier = "794e86a3c2e29d827867a651a95a2888e48fd1d89c19570dd4e62a2f517b7820";
        if (LocalFiles.Hash(Path.Combine(stage, "scripts", "get-runtimes.ps1")) != verifier)
            throw new InvalidDataException("Vodka Continued 的运行库清单已变化，请先更新启动器。");

        progress.Report(new("正在校验 Vodka Continued 的图形运行库…"));
        await InstallContinuedGraphics(stage, ct).ConfigureAwait(false);
        var sources = ContinuedSources(old, larp).ToArray();
        await InstallContinuedSdl(stage, sources, progress, ct).ConfigureAwait(false);
        if (legacy)
            await InstallContinuedFile(stage, sources, "dashdogy/MFG-Unlocker", new("v1.8.1", false, default, "MFGUnlocker-v1.8.1.zip", 0, 6731253,
                "76c935760981f9870f63d5d0295ae75d4eeb69c97ccc6bdfc32fcdfab414fd1a", ""), progress, ct,
                new ContinuedFile("MFGUnlocker.dll", LegacyLibrary, "9e2173a119684b0352f3390cd762905239ffcc23ad52b1011949700c5d1e8fa7")).ConfigureAwait(false);
    }

    Task InstallContinuedSdl(string stage, string[] sources, IProgress<WorkProgress> progress, CancellationToken ct) =>
        InstallContinuedFile(stage, sources, "libsdl-org/SDL", new("release-3.4.20", false, default, "SDL3-3.4.20-win32-x64.zip", 0, 1166032,
            "368bed8b24e44ad9ea372990814f2343fcfb9e468abb7f8f4a3bc146c7304752", ""),
            progress, ct,
            new("SDL3.dll", "SDL3.dll", "66844f10251cc1c10619ed5d8e4e3224f564900ee6d69ba87d63de782addae40"),
            new("LICENSE.txt", "sdl3-license.txt", "1c040b8271b37e5076359f8fd54240e371114112924d2df81ef87c7d6a1dfdfd"));

    async Task InstallContinuedFile(string stage, string[] sources, string repo, GitHubAsset asset,
        IProgress<WorkProgress> progress, CancellationToken ct, params ContinuedFile[] files)
    {
        ct.ThrowIfCancellationRequested();
        if (sources.Any(source => ReuseContinued(source, stage, files))) return;
        string local = Path.Combine(AppContext.BaseDirectory, "optional", asset.Name);
        string archive = Path.Combine(stage, Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            if (File.Exists(local))
            {
                LocalFiles.NoLinks(local);
                if (new FileInfo(local).Length != asset.Bytes) throw new InvalidDataException("运行库包大小不符：" + asset.Name);
                File.Copy(local, archive);
                if (LocalFiles.Hash(archive) != asset.Sha256) throw new InvalidDataException("运行库包校验失败：" + asset.Name);
            }
            else
                await feed.Download(repo, asset, archive, progress, ct).ConfigureAwait(false);
            using var zip = ZipFile.OpenRead(archive);
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                string path = LocalFiles.Inside(stage, file.Relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                (zip.GetEntry(file.Member) ?? throw new InvalidDataException("运行库缺少 " + file.Member)).ExtractToFile(path);
                if (LocalFiles.Hash(path) != file.Digest) throw new InvalidDataException("运行库校验失败：" + file.Member);
            }
        }
        finally { if (File.Exists(archive)) File.Delete(archive); }
    }

    void ConfigureContinued(ProcessStartInfo start, VodkaBuild build, string input, GraphicsCard card,
        bool nativeRenderer, string game, string console, string budget)
    {
        var env = start.Environment;
        foreach (var key in env.Keys.Where(key => key.StartsWith("VODKA_NATIVE_", StringComparison.OrdinalIgnoreCase) ||
            key.StartsWith("HUSTLER_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(key);
        foreach (var key in new[] { "VODKA_PLAY_ONLINE", "SIXM_LAUNCH_JOIN", "VODKA_PT_FULL", "VODKA_PT_OUT",
            "RTX_MFG_CONFIG_PATH", "RTX_MFG_ACTIVE_MULTIPLIER" })
            env.Remove(key);
        env["LARP_MODS_DIR_ONLY"] = "1";
        if (env.ContainsKey("LARP_MFG_UNLOCKER") &&
            (!build.LegacyFrames || !Hardware.SupportsCommunityDlssFg(card.Name)))
            throw new InvalidDataException("Vodka Continued 社区插帧只适用于 RTX 20 / 30 系列。");
        if (nativeRenderer) ConfigureContinuedNative(start, build, input, card, game, console, budget);
    }
}
