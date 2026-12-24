namespace LarpManager;

internal sealed partial class VodkaRuntime
{
    // The old installation used cache/ unconditionally. Leave it in place for
    // the first rollback. A version switch is one atomic active.json write.
    string CacheHome => Path.Combine(Root, "version-cache");
    internal string CacheFor(VodkaBuild build)
    {
        if (build.CacheId == null) return Cache;
        if (!Guid.TryParseExact(build.CacheId, "N", out _)) throw new InvalidDataException($"{Name} 缓存目录记录无效。");
        return LocalFiles.Inside(CacheHome, build.CacheId);
    }
    static string Marker(string folder) => Path.Combine(folder, ".oneclick-cache");
    string CacheOwner(string folder) => Owner + "/cache/" + Path.GetFileName(folder);
    void MarkCache(VodkaBuild build)
    {
        string folder = CacheFor(build), marker = Marker(folder);
        LocalFiles.NoLinks(marker);
        if (File.Exists(marker))
        {
            if (File.ReadAllText(marker) != CacheOwner(folder)) throw new IOException("缓存标记冲突，已保留原目录。");
            return;
        }
        Directory.CreateDirectory(folder);
        LocalFiles.Text(marker, CacheOwner(folder));
    }

    internal VodkaBuild? Previous(VodkaBuild current)
    {
        if (current.Rollback is not {} previous || previous.Id == current.Id || previous.Rollback != null) return null;
        try
        {
            LocalFiles.NoLinks(CacheFor(previous));
            return Ready(previous) ? previous : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    internal void Restore(IProgress<WorkProgress> progress, CancellationToken ct, bool autoClean)
    {
        if (!Managed) throw new IOException($"请先部署 {Name}。");
        using var guard = Lock();
        RequireStopped();
        var current = Installed() ?? throw new IOException($"找不到当前 {Name} 安装记录。");
        var prior = Previous(current) ?? throw new IOException($"没有可还原的 {Name} 版本。");
        progress.Report(new($"正在核对 {Name} {prior.Tag} 运行文件…"));
        if (!VerifyInstalled(prior, ct)) throw new IOException("上一版运行文件已变化或不完整，已保留当前版本。");
        foreach (string setting in UserSettings)
        {
            var from = Path.Combine(BuildPath(current), setting);
            LocalFiles.NoLinks(from);
            if (File.Exists(from)) LocalFiles.CopyAtomic(from, Path.Combine(BuildPath(prior), setting));
        }
        ct.ThrowIfCancellationRequested();
        RequireStopped();
        LocalFiles.Save(ActivePath, prior with { Rollback = current with { Rollback = null } });
        if (autoClean) CleanAfterActivation(progress, ct);
    }

    internal CacheReport ReviewCaches(CancellationToken ct, CacheReport? approved = null)
    {
        if (!Managed) throw new IOException($"请先部署 {Name}。");
        using var guard = Lock();
        RequireStopped();
        return VisitCaches(ct, approved);
    }

    CacheReport VisitCaches(CancellationToken ct, CacheReport? approved)
    {
        var current = Installed() ?? throw new IOException($"找不到当前 {Name} 安装记录。");
        var report = new CacheReport(approved == null);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { CacheFor(current) };
        if (current.Rollback != null) keep.Add(CacheFor(current.Rollback));
        LocalFiles.NoLinks(CacheHome);
        IEnumerable<string> folders = Directory.Exists(CacheHome)
            ? Directory.EnumerateDirectories(CacheHome).Where(p => Guid.TryParseExact(Path.GetFileName(p), "N", out _))
            : [];
        var scan = new ArchivedCache(Root, report, approved != null, approved, ct, this);
        foreach (var folder in folders.Prepend(Cache))
        {
            ct.ThrowIfCancellationRequested();
            if (keep.Contains(folder)) continue;
            var marker = Marker(folder);
            try
            {
                LocalFiles.NoLinks(marker);
                if (new FileInfo(marker) is not { Exists:true, Length: < 128 } || File.ReadAllText(marker) != CacheOwner(folder)) continue;
                scan.Visit(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return report;
    }

    void CleanAfterActivation(IProgress<WorkProgress> progress, CancellationToken ct)
    {
        // Cleanup cannot turn a completed activation into an installation failure.
        try
        {
            var preview = VisitCaches(ct, null);
            if (preview.Count == 0) return;
            RequireStopped();
            var cleaned = VisitCaches(ct, preview);
            progress.Report(new(cleaned.CleanedText));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or InvalidDataException)
        { progress.Report(new($"已保留未清理的 {Name} 缓存。")); }
    }
}
