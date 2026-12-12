using System.Text.Json;

namespace LarpManager;

public sealed partial class Installer
{
    string KeepCacheFlag => Path.Combine(Home, "keep-old-cache");
    internal bool AutoCleanCache
    {
        get
        {
            // An unexpected entry at the opt-out path also means keep everything.
            try { LocalFiles.NoLinks(Home); File.GetAttributes(KeepCacheFlag); return false; }
            catch (FileNotFoundException) { return true; }
            catch (DirectoryNotFoundException) { return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
    internal string? CleanupMessage { get; private set; }

    internal void SetAutoCleanCache(bool enabled)
    {
        using var guard = LocalFiles.Lock(Root, recoverSaves: false);
        LocalFiles.NoLinks(KeepCacheFlag);
        if (enabled)
        {
            if (File.Exists(KeepCacheFlag) && File.ReadAllText(KeepCacheFlag) == "keep\n") File.Delete(KeepCacheFlag);
            if (!AutoCleanCache) throw new IOException("保留缓存标记无法识别。");
        }
        else if (AutoCleanCache) LocalFiles.Text(KeepCacheFlag, "keep\n");
    }

    internal CacheReport ScanArchivedCache(CancellationToken token)
    {
        if (!File.Exists(Marker)) return new CacheReport(collect: true);
        using var guard = LocalFiles.Lock(Root, recoverSaves: false);
        return VisitArchives(false, null, token);
    }

    internal CacheReport CleanScannedCache(CacheReport preview, CancellationToken token)
    {
        if (preview.Selection == null || preview.Interrupted) throw new IOException("请重新扫描旧缓存。");
        using var guard = LocalFiles.Lock(Root, recoverSaves: false);
        return VisitArchives(true, preview, token);
    }

    void CleanAfterUpdate(IProgress<WorkProgress>? progress, CancellationToken token)
    {
        CleanupMessage = null;
        try
        {
            if (!AutoCleanCache || token.IsCancellationRequested) return;
            progress?.Report(new("正在检查旧版还原点中的缓存…"));
            var result = VisitArchives(true, null, token);
            if (result.Count > 0 || result.Interrupted) CleanupMessage = result.CleanedText;
        }
        // The installation has already committed. Maintenance can retry on the next update.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            CleanupMessage = "已跳过旧缓存清理。" + e.Message;
        }
    }

    CacheReport VisitArchives(bool deleting, CacheReport? preview, CancellationToken token)
    {
        LocalFiles.RequireStopped(Root);
        LocalFiles.NoLinks(Pending);
        LocalFiles.NoLinks(Marker);
        LocalFiles.NoLinks(Last);
        if (Path.Exists(Pending)) throw new IOException("请先恢复上次中断的安装。");
        var result = new CacheReport(collect: !deleting);
        if (!File.Exists(Marker)) return result;
        var recorded = LocalFiles.Read<InstallState>(Marker);
        var current = LocalFiles.VersionAt(Root);
        if (recorded.Format != 1 || current == null || recorded.Version != current)
            throw new IOException("安装记录与当前版本不一致。");
        var directory = Path.Combine(Home, "snapshots");
        LocalFiles.NoLinks(directory);
        if (!Directory.Exists(directory)) return result;
        using var root = ArchivedCache.PinDirectory(Root);
        using var home = ArchivedCache.PinDirectory(Home);
        using var snapshots = ArchivedCache.PinDirectory(directory);
        if (root == null || home == null || snapshots == null) throw new IOException("无法确认还原点目录。");

        // Validate the entire active rollback chain before deleting the first byte.
        var chain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var archives = new List<(string Snapshot, string Folder)>();
        string? keptRollbackCache = null;
        string? expected = current;
        for (string? id = LastId(); id != null;)
        {
            if (!chain.Add(id)) throw new InvalidDataException("还原点记录含有循环。");
            var snapshot = Load(id);
            if (snapshot.AfterVersion != expected || string.IsNullOrEmpty(snapshot.BeforeVersion))
                throw new InvalidDataException("还原点版本记录不连续。");
            if (snapshot.SaveCache)
            {
                if (keptRollbackCache != null) archives.Add((SnapshotDir(id), "previous-cache"));
                else
                {
                    string previous = Path.Combine(SnapshotDir(id), "previous-cache");
                    LocalFiles.NoLinks(previous);
                    try
                    {
                        if (!File.GetAttributes(previous).HasFlag(FileAttributes.Directory))
                            throw new IOException("回退缓存目录无法识别。");
                        keptRollbackCache = previous;
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                }
            }
            expected = snapshot.BeforeVersion;
            id = snapshot.PriorSnapshot;
        }
        // A completed rollback detaches its snapshot. Only its explicitly journalled
        // later-cache directory belongs to this mechanism. Never infer ownership by age.
        foreach (string dir in Directory.EnumerateDirectories(directory))
        {
            string id = Path.GetFileName(dir);
            if (!Guid.TryParseExact(id, "N", out _) || chain.Contains(id)) continue;
            try
            {
                using var pinned = ArchivedCache.PinDirectory(dir);
                if (pinned == null) continue;
                var s = Load(id);
                if ((s.SaveCache || s.RestoreEmptyCache) && s.BeforeVersion != null && Guid.TryParseExact(s.RetiredCacheId, "N", out _))
                    archives.Add((dir, "later-cache-" + s.RetiredCacheId));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { /* Detached or incomplete snapshots without a valid receipt are left alone. */ }
        }
        if (archives.Count == 0) return result;
        var sweep = new ArchivedCache(Root, result, deleting, preview, token);
        try
        {
            var live = Path.Combine(Root, "cache");
            var settings = Path.Combine(Root, LocalFiles.Picture);
            LocalFiles.NoLinks(settings);
            // A rollback can change whether an inline '#' or ';' is part of a
            // quoted path. Protect both interpretations when considering deletion.
            var custom = new[] { IniFile.ReadGameSettings(settings, false).GetValueOrDefault("pipeline_cache_dir"),
                IniFile.ReadGameSettings(settings, true).GetValueOrDefault("pipeline_cache_dir"),
                Environment.GetEnvironmentVariable("LARP_PIPELINE_CACHE_DIR"), Environment.GetEnvironmentVariable("LARP_CACHE_DIR") };
            var overrides = new List<string>();
            foreach (var raw in custom)
            {
                // Match LARP's path parsing, including quoted values inherited from cmd.
                var value = raw?.Trim().Trim('"').Trim();
                if (string.IsNullOrWhiteSpace(value) || value.Equals("default", StringComparison.OrdinalIgnoreCase)) continue;
                string path;
                try { path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value, Root)); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException)
                { throw new IOException("无法确认自定义缓存位置。", e); }
                LocalFiles.NoLinks(path);
                overrides.Add(path);
            }
            RequireOrdinaryTree(live, token);
            if (keptRollbackCache != null) RequireOrdinaryTree(keptRollbackCache, token);
            LocalFiles.RequireStopped(Root);
            foreach (var (dir, name) in archives)
            {
                token.ThrowIfCancellationRequested();
                var archive = Path.Combine(dir, name);
                if (overrides.Any(p => Within(p, archive) || Within(archive, p))) continue;
                using var snapshot = ArchivedCache.PinDirectory(dir);
                if (snapshot != null) sweep.Visit(archive);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || result.Interrupted) { result.Interrupted = true; }
        return result;
    }

    static bool Within(string path, string parent) => path.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    // A link in a retained cache could refer back into an older archive.
    static void RequireOrdinaryTree(string path, CancellationToken token)
    {
        LocalFiles.NoLinks(path);
        if (!Directory.Exists(path)) return;
        var todo = new Stack<DirectoryInfo>();
        todo.Push(new(path));
        while (todo.TryPop(out var dir))
        {
            token.ThrowIfCancellationRequested();
            using var pin = ArchivedCache.PinDirectory(dir.FullName);
            if (pin == null) throw new IOException("无法确认当前或回退缓存的位置：" + dir.FullName);
            foreach (var child in dir.EnumerateFileSystemInfos())
            {
                if (child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("当前或回退缓存含有链接，已保留旧缓存。");
                if (child is DirectoryInfo sub) todo.Push(sub);
            }
        }
    }
}
