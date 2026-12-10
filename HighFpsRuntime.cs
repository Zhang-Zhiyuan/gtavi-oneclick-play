using System.Reflection;

namespace LarpManager;

// Keep the executable name used by NVIDIA driver profiles and the same parent
// installation directory for controls, mods and runtime-relative asset lookups.
internal static class HighFpsRuntime
{
    const string OfficialEngineHash = "486050ec3b81a4688138f298db549116249ffe67e558eeb55b51638903c4115c";
    const string Folder = ".larp-manager-high-fps";
    const string Manifest = "manager-files.json";
    static string Engine(string root) => Path.Combine(root, Folder, "larp.exe");
    internal static bool IsEngine(string root, string? path) =>
        string.Equals(Engine(root), path, StringComparison.OrdinalIgnoreCase);

    internal static string EnginePath(string root, string original, string fps)
    {
        if (!FrameRates.IsHigh(fps) || LocalFiles.BuildVersion(root) != "v1.3.0" ||
            GraphicsAdapters.Installed(root) != GpuPlatform.Nvidia) return original;
        // Leave separately built runtimes in charge of their own frame clock.
        return LocalFiles.Hash(original) == OfficialEngineHash ? Engine(root) : original;
    }

    // Called under the installation lock with both engine processes stopped.
    internal static void Prepare(string root)
    {
        var source = Path.Combine(root, "bin");
        var target = Path.Combine(root, Folder);
        var manifest = Path.Combine(target, Manifest);
        LocalFiles.NoLinks(source);
        LocalFiles.NoLinks(manifest);
        if (!File.Exists(manifest) && Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
            throw new IOException($"高帧率组件目录已被占用：{target}");

        var assembly = Assembly.GetExecutingAssembly();
        using var binary = assembly.GetManifestResourceStream("LarpManager.high-fps.exe")
            ?? throw new IOException("此启动器缺少 NVIDIA 高帧率组件，请使用完整的 Windows 发布版。");
        using var checksum = new StreamReader(assembly.GetManifestResourceStream("LarpManager.high-fps.sha256")!);
        var expected = checksum.ReadToEnd().Trim();

        var comparer = StringComparer.OrdinalIgnoreCase;
        var entries = new EnumerationOptions { RecurseSubdirectories=true, AttributesToSkip=FileAttributes.ReparsePoint, IgnoreInaccessible=false };
        var current = Directory.EnumerateFiles(source, "*", entries).Select(p => Path.GetRelativePath(source, p))
            .Where(name => !comparer.Equals(name,"larp.exe") && !comparer.Equals(name,Manifest) &&
                !name.StartsWith(@"logs\",StringComparison.OrdinalIgnoreCase)).ToHashSet(comparer);
        var previous = File.Exists(manifest) ? LocalFiles.Read<string[]>(manifest).ToHashSet(comparer) : new HashSet<string>(comparer);
        bool changed = !File.Exists(manifest) || !previous.SetEquals(current);
        if (changed) LocalFiles.Save(manifest, previous.Union(current,comparer).ToArray());

        foreach (var relative in current)
        {
            var from = new FileInfo(Path.Combine(source,relative));
            var to = new FileInfo(LocalFiles.Inside(target,relative));
            LocalFiles.NoLinks(to.FullName);
            if (to.Exists && from.Length == to.Length && from.LastWriteTimeUtc == to.LastWriteTimeUtc &&
                LocalFiles.Hash(from.FullName) == LocalFiles.Hash(to.FullName)) continue;
            LocalFiles.CopyAtomic(from.FullName,to.FullName);
            File.SetLastWriteTimeUtc(to.FullName,from.LastWriteTimeUtc);
        }
        foreach (var stale in previous.Except(current,comparer))
        {
            var path = LocalFiles.Inside(target,stale);
            LocalFiles.NoLinks(path);
            File.Delete(path);
        }
        var engine = Engine(root);
        LocalFiles.NoLinks(engine);
        if (!File.Exists(engine) || LocalFiles.Hash(engine) != expected)
        {
            LocalFiles.AtomicWrite(engine, f => binary.CopyTo(f));
            if (LocalFiles.Hash(engine) != expected) throw new IOException("NVIDIA 高帧率组件校验失败。");
        }
        if (changed) LocalFiles.Save(manifest,current.ToArray());
    }
}
