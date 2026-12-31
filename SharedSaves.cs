using System.Diagnostics;

namespace LarpManager;

internal static class SharedSaves
{
    const string StoreId = "GTAVI-OneClick-Play/shared-saves/1";
    static string StoreFile(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "shared-saves.txt");
    internal static bool HasStore(string root)
    {
        if (!Path.IsPathFullyQualified(root) || !File.Exists(StoreFile(root))) return false;
        try { LocalFiles.NoLinks(StoreFile(root)); return File.ReadAllText(StoreFile(root)) == StoreId; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
    sealed record Change(string Root, string Id, string? PreviousRoot);
    static string Active(string vodka) => Path.Combine(vodka, ".oneclick-save-root.txt");
    static string Pending(string vodka) => Path.Combine(vodka, ".oneclick-save-change.json");
    static string Stage(string vodka, Change change) => Path.Combine(vodka, ".oneclick-save-" + change.Id);
    static string Original(string vodka, Change change) => change.PreviousRoot != null
        ? Stage(vodka, change) + ".old"
        : Path.Combine(vodka, "backups", "shared-saves", change.Id, Path.GetFileName(NativeSaves.Profile(vodka)));
    static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    static string? Target(string path) => new DirectoryInfo(path).LinkTarget;
    static bool Exists(string path) => Directory.Exists(path) || File.Exists(path) || Target(path) != null;
    static bool Registered(string vodka, string root) =>
        File.Exists(Active(vodka)) && Same(File.ReadAllText(Active(vodka)), root);

    // The link points to the profile name, so atomic imports that replace the directory
    // immediately become visible in both engines. Rendering settings and caches stay local.
    internal static void Connect(string larp, VodkaRuntime vodka, string game, CancellationToken ct)
    {
        if (!vodka.Managed) return;
        vodka.ValidateLocation(larp, game);
        larp = LocalFiles.BasePath(larp);
        string link = NativeSaves.Profile(vodka.Root), target = NativeSaves.Profile(larp);
        LocalFiles.NoLinks(Path.GetDirectoryName(link)!);
        LocalFiles.NoLinks(Active(vodka.Root));
        LocalFiles.NoLinks(Pending(vodka.Root));
        if (!File.Exists(Pending(vodka.Root)) && Same(Target(link), target) && Directory.Exists(target) &&
            HasStore(larp) && Registered(vodka.Root, larp))
        {
            CheckTarget(larp);
            return;
        }
        using var storeLock = LocalFiles.Lock(larp);
        using var engineLock = vodka.Lock();
        ConnectLocked(larp, vodka, ct);
    }

    static void CheckTarget(string root)
    {
        var profile = NativeSaves.Profile(root);
        LocalFiles.NoLinks(profile);
        if (!Directory.Exists(profile)) throw new IOException("原共享存档目录暂时不可用，请接回原磁盘或恢复存档目录。");
    }

    internal static void ConnectLocked(string root, VodkaRuntime vodka, CancellationToken ct)
    {
        string target = NativeSaves.Profile(root), link = NativeSaves.Profile(vodka.Root);
        LocalFiles.NoLinks(target);
        LocalFiles.NoLinks(StoreFile(root));
        LocalFiles.NoLinks(Path.GetDirectoryName(link)!);
        LocalFiles.NoLinks(Active(vodka.Root));
        LocalFiles.NoLinks(Pending(vodka.Root));
        if (File.Exists(Pending(vodka.Root))) { vodka.RequireStopped(); Recover(vodka.Root); }
        string? current = Target(link);
        if (Same(current, target))
        {
            CheckTarget(root);
            if (HasStore(root) && Registered(vodka.Root, root)) return;
        }
        LocalFiles.RequireStopped(root);
        vodka.RequireStopped();
        ct.ThrowIfCancellationRequested();
        if (Same(current, target))
        {
            LocalFiles.Text(StoreFile(root), StoreId);
            LocalFiles.Text(Active(vodka.Root), root);
            return;
        }
        if (current == null) LocalFiles.NoLinks(link);
        if (File.Exists(link)) throw new IOException("存档路径被普通文件占用，请检查 " + link);
        // A sync or a drive transfer can omit the junction or replace it with a
        // plain directory. The last registered profile is still a source of saves.
        string registration = Active(vodka.Root);
        string? previous = File.Exists(registration) ? LocalFiles.BasePath(File.ReadAllText(registration)) : null;
        if (current != null && (previous == null || !Same(current, NativeSaves.Profile(previous))))
            throw new IOException("VODKA 存档已有指向其他位置的连接，请先核对原存档位置。");
        if (Same(previous, root))
        {
            CheckTarget(root);
            previous = null;
        }
        if (previous != null && !HasStore(previous))
            throw new IOException("无法确认原共享存档位置，请接回原磁盘或恢复原目录。" + previous);
        bool independent = current == null && Directory.Exists(link);
        using var previousLock = previous == null ? null : LocalFiles.Lock(previous);
        if (previous != null)
        {
            // Lock recovers a profile moved aside by an interrupted import.
            CheckTarget(previous);
            LocalFiles.RequireStopped(previous);
        }
        if (!HasStore(root)) LocalFiles.Text(StoreFile(root), StoreId);
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var change = new Change(root, Guid.NewGuid().ToString("N"), current == null ? null : previous);
        var stage = Stage(vodka.Root, change);
        if (Exists(stage)) throw new IOException("暂存路径已被占用。");
        LocalFiles.Save(Pending(vodka.Root), change);
        try
        {
            DirectoryJunction.Create(stage, target);
            if (!Same(Target(stage), target)) throw new IOException("共享存档连接校验失败。");
            if (previous != null) Merge(root, NativeSaves.Profile(previous), ct);
            if (independent) Merge(root, link, ct);
            ct.ThrowIfCancellationRequested();
            LocalFiles.RequireStopped(root);
            vodka.RequireStopped();
            if (!string.Equals(Target(link), current, StringComparison.OrdinalIgnoreCase) ||
                (current == null && independent != Directory.Exists(link)))
                throw new IOException("连接期间 VODKA 存档路径发生变化，请刷新后重新核对。");
            if (Directory.Exists(link))
            {
                string backup = Original(vodka.Root, change);
                LocalFiles.NoLinks(Path.GetDirectoryName(backup)!);
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                Directory.Move(link, backup);
            }
            Directory.Move(stage, link);
        }
        finally { Recover(vodka.Root); }
    }

    static void Recover(string vodka)
    {
        string journal = Pending(vodka), link = NativeSaves.Profile(vodka);
        var change = LocalFiles.Read<Change>(journal);
        if (!Guid.TryParseExact(change.Id, "N", out _)) throw new InvalidDataException("共享存档迁移记录无效。");
        string target = NativeSaves.Profile(change.Root), backup = Original(vodka, change), stage = Stage(vodka, change);
        LocalFiles.NoLinks(Path.GetDirectoryName(backup)!);
        if (Same(Target(link), target))
        {
            LocalFiles.Text(Active(vodka), change.Root);
            if (change.PreviousRoot != null) RemoveLink(backup, NativeSaves.Profile(change.PreviousRoot));
        }
        else if (Exists(backup))
        {
            if (Exists(link)) throw new IOException("迁移期间存档目录发生了变化，已保留原目录和备份。请检查 " + backup);
            if (change.PreviousRoot == null) LocalFiles.NoLinks(backup);
            else if (!Same(Target(backup), NativeSaves.Profile(change.PreviousRoot)))
                throw new IOException("原存档连接已改变，请检查 " + backup);
            Directory.Move(backup, link);
        }
        if (Directory.Exists(stage) && (File.GetAttributes(stage) & FileAttributes.ReparsePoint) == 0 &&
            !Directory.EnumerateFileSystemEntries(stage).Any())
            Directory.Delete(stage, false);
        else RemoveLink(stage, target);
        File.Delete(journal);
    }
    static void RemoveLink(string path, string target)
    {
        if (!Exists(path)) return;
        if (!Same(Target(path), target)) throw new IOException("暂存连接已被更改，请检查 " + path);
        Directory.Delete(path, false);
    }

    static void Merge(string root, string source, CancellationToken ct)
    {
        var incoming = NativeSaves.Scan(source);
        var local = NativeSaves.Scan(NativeSaves.Profile(root));
        var issue = incoming.Issues.Concat(local.Issues).FirstOrDefault();
        if (issue != null) throw new InvalidDataException("存档需要先修复，两个目录均已保留。" + issue);
        if (incoming.Slots.Count == 0 && Directory.EnumerateFileSystemEntries(source).Any())
            throw new InvalidDataException("旧目录有文件，但没有可识别的完整存档，已保留原目录。");
        var byName = local.Slots.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var take = new List<string>();
        var keepBackup = new List<SaveSlot>();
        foreach (var slot in incoming.Slots)
        {
            ct.ThrowIfCancellationRequested();
            NativeSaves.CheckGameData(slot, false, ct);
            if (!byName.TryGetValue(slot.Name, out var other)) { take.Add(slot.Name); continue; }
            if (slot.Manifest.AsSpan().SequenceEqual(other.Manifest) &&
                slot.Files.Select(LocalFiles.Hash).SequenceEqual(other.Files.Select(LocalFiles.Hash))) continue;
            if (slot.ModifiedUtc > other.ModifiedUtc) { take.Add(slot.Name); continue; }
            // Only let a healthy local revision win by date. ImportLocked retains
            // the damaged revision and backs it up before adding the intact copy.
            try { NativeSaves.CheckGameData(other, false, ct); }
            catch (InvalidDataException) { take.Add(slot.Name); continue; }
            keepBackup.Add(slot);
        }
        if (keepBackup.Count != 0)
        {
            var zip = Path.Combine(SaveManager.BackupFolder(root), $"共享前-VODKA-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
            SavePackage.Write(zip, keepBackup, ct);
        }
        if (take.Count != 0) SaveManager.ImportLocked(root, incoming.Slots, take, local, ct, "共享前-LarpCity");
    }

    internal static void RequireVodkaStopped(string root)
    {
        foreach (string engine in new[] { "vodka", "vodka-continued", "vodka-native", "vodka-reborn", "clancy", "larp", "tequila", "emu-xbox" })
        foreach (var process in Process.GetProcessesByName(engine))
        using (process)
        {
            try
            {
                if (LocalFiles.ProcessImagePath(process) is not {} file || Directory.GetParent(file) is not {} bin) continue;
                var build = engine switch
                {
                    "larp" when Same(bin.Parent?.Name ?? "", "builds") => bin,
                    "larp" or "clancy" or "vodka-native" => bin.Parent,
                    "tequila" or "emu-xbox" => bin.Parent?.Parent, _ => bin
                };
                DirectoryInfo? install = null;
                if (build?.Parent is {} builds && Same(builds.Name, "builds") && Guid.TryParseExact(build.Name, "N", out _))
                    install = builds.Parent;
                else if (engine == "larp" && bin.Parent is { Parent: {} cache } native &&
                    Same(native.Name, "native") && Guid.TryParseExact(bin.Name, "N", out _))
                {
                    if (Same(cache.Name, "cache")) install = cache.Parent;
                    else if (Guid.TryParseExact(cache.Name, "N", out _) && Same(cache.Parent?.Name, "version-cache"))
                        install = cache.Parent?.Parent;
                }
                if (install == null) continue;
                if (Same(Target(NativeSaves.Profile(install.FullName)), NativeSaves.Profile(root)))
                    throw new IOException("另一个引擎正在使用这份共享存档，请先正常退出游戏。");
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) when (process.HasExited) { }
        }
    }
}
