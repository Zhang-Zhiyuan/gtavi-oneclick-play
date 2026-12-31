using System.Globalization;

namespace LarpManager;

internal sealed class PreparedSaves : IDisposable
{
    readonly string stage;
    internal List<SaveSlot> Slots { get; }
    internal PreparedSaves(string source, bool nativeFolder, CancellationToken ct)
    {
        stage = Directory.CreateTempSubdirectory("gtavi-save-").FullName;
        try
        {
            LocalFiles.NoLinks(stage);
            Slots = nativeFolder ? SavePackage.CopyNative(source, stage, ct) : SavePackage.Unpack(source, stage, ct);
        }
        catch { Dispose(); throw; }
    }
    public void Dispose() => SaveManager.RemoveTree(stage);
}

internal static class SaveManager
{
    internal static string BackupFolder(string root) => Path.Combine(LocalFiles.BasePath(root), "backups", "saves");
    static string Transaction(string root) => Path.Combine(root, LocalFiles.PrivateFolder, "save-import");
    static bool Under(string file, string directory) => file.StartsWith(
        Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static SaveInventory Read(string root)
    {
        string profile = NativeSaves.Profile(root);
        if (Directory.Exists(Transaction(root)))
        {
            using var guard = LocalFiles.Lock(root);
            return NativeSaves.Scan(profile);
        }
        return NativeSaves.Scan(profile);
    }
    internal static void RequireReady(string root)
    {
        if (!LocalFiles.HasInstallation(root) && !SharedSaves.HasStore(root)) throw new IOException("请先部署运行引擎或连接共享存档。");
        if (new Installer(root).NeedsRecovery) throw new IOException("请先恢复中断的 LARP 安装。");
        LocalFiles.RequireStopped(root);
    }
    internal static void RequireComplete(SaveInventory inventory)
    {
        if (inventory.Issues.Count > 0) throw new InvalidDataException("有存档无法完整读取：" + inventory.Issues[0]);
    }

    // Keep the ordinary in-game list lightweight. Only the overwrite preview
    // needs to detect same-length writes with preserved file timestamps.
    internal static SaveInventory Preview(string root, CancellationToken ct)
    {
        var current = Read(root);
        if (!current.CanRestore) RequireComplete(current);
        return current with { Content = SavePoints.Fingerprint(current.Slots, ct) };
    }

    static void VerifyRepairState(SaveInventory expected, SaveInventory current)
    {
        if (!current.CanRestore) RequireComplete(current);
        if (!expected.CanRestore || expected.Incomplete.Count != current.Incomplete.Count ||
            expected.Incomplete.Any(p => current.Incomplete.GetValueOrDefault(p.Key) != p.Value))
            throw new IOException("待修复的存档已变化，请刷新后重新核对。");
    }

    internal static void Export(string root, string? name, string dest, CancellationToken ct)
    {
        root = LocalFiles.BasePath(root);
        dest = Path.GetFullPath(dest);
        if (!string.Equals(Path.GetExtension(dest), ".zip", StringComparison.OrdinalIgnoreCase) ||
            Under(dest, Path.Combine(root, "data")) || Under(dest, Path.Combine(root, LocalFiles.PrivateFolder)))
            throw new IOException("请选择存档数据与管理器工作目录以外的 ZIP 文件。");
        using var guard = LocalFiles.Lock(root);
        RequireReady(root);
        if (SavePoints.IsRegisteredArchive(root, dest))
            throw new IOException("无法覆盖已登记的进度备份，请另选导出文件名。");
        var inventory = NativeSaves.Scan(NativeSaves.Profile(root));
        if (name == null) RequireComplete(inventory);
        var slots = name == null ? inventory.Slots : inventory.Slots.Where(s => s.Name == name).ToList();
        if (slots.Count == 0) throw new IOException("找不到要导出的存档，请刷新列表。");
        SavePackage.Write(dest, slots, ct);
    }

    // Caller holds the per-installation lock. The two directory renames publish all selected slots together.
    // 'before' exists only after the original profile was moved. 'ready' disappears at the commit point.
    internal static void RecoverLocked(string root)
    {
        string work = Transaction(root);
        LocalFiles.NoLinks(work);
        if (!Directory.Exists(work)) return;
        LocalFiles.RequireStopped(root);
        string profile = NativeSaves.Profile(root), before = Path.Combine(work, "before"), ready = Path.Combine(work, "ready");
        LocalFiles.NoLinks(profile);
        LocalFiles.NoLinks(before);
        if (Directory.Exists(before))
        {
            if (!Directory.Exists(profile))
            {
                Directory.Move(before, profile);
            }
            else if (Directory.Exists(ready))
                throw new IOException("存档恢复时发现另一个程序创建了游戏存档。两份进度均已保留，请检查 " + work);
        }
        RemoveTree(work);
    }

    internal static void RemoveTree(string path)
    {
        LocalFiles.NoLinks(path);
        if (!Directory.Exists(path)) return;
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            LocalFiles.NoLinks(entry.FullName);
            if (entry is DirectoryInfo) RemoveTree(entry.FullName);
            else
            {
                if ((entry.Attributes & FileAttributes.ReadOnly) != 0) entry.Attributes &= ~FileAttributes.ReadOnly;
                entry.Delete();
            }
        }
        Directory.Delete(path);
    }

    static void CopyTree(string from, string to, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        LocalFiles.NoLinks(from);
        Directory.CreateDirectory(to);
        if (!Directory.Exists(from)) return;
        foreach (var entry in new DirectoryInfo(from).EnumerateFileSystemInfos())
        {
            ct.ThrowIfCancellationRequested();
            LocalFiles.NoLinks(entry.FullName);
            string dest = Path.Combine(to, entry.Name);
            if (entry is DirectoryInfo) CopyTree(entry.FullName, dest, ct);
            else File.Copy(entry.FullName, dest);
        }
    }

    static Dictionary<string, SaveSlot> ByName(SaveInventory inventory) =>
        inventory.Slots.ToDictionary(s => s.Name, StringComparer.Ordinal);

    const string DamagedPrefix = "校验失败的原件-";
    static string DamagedArchive(string path) => Path.Combine(Path.GetDirectoryName(path)!, DamagedPrefix + Path.GetFileName(path));

    internal static string BackupMessage(string path)
    {
        if (Path.GetFileName(path).StartsWith(DamagedPrefix, StringComparison.Ordinal))
            return "原存档校验失败，已保留原始文件至 " + path;
        return "旧进度已备份至 " + path + (File.Exists(DamagedArchive(path)) ? "。校验失败的原件另存于同一目录。" : "");
    }

    static string BackupReplaced(string root, string label, List<SaveSlot> replaced, CancellationToken ct)
    {
        string id = Guid.NewGuid().ToString("N")[..8];
        string archive = Path.Combine(BackupFolder(root), $"{label}-{DateTime.Now:yyyyMMdd-HHmmss}-{id}.zip");
        // Import validates an entire archive before showing its slot picker.
        // Keep bad originals outside the ZIP that players can restore.
        var healthy = new List<SaveSlot>();
        var damaged = new List<SaveSlot>();
        foreach (var slot in replaced)
        {
            ct.ThrowIfCancellationRequested();
            try { NativeSaves.CheckGameData(slot, false, ct); }
            catch (InvalidDataException) { damaged.Add(slot); continue; }
            healthy.Add(slot);
        }
        if (damaged.Count > 0)
            SavePackage.Write(DamagedArchive(archive), damaged, ct, checkGameData: false);
        if (healthy.Count == 0) return DamagedArchive(archive);
        SavePackage.Write(archive, healthy, ct, checkGameData: false);
        return archive;
    }

    internal static string? Import(string root, PreparedSaves package, IReadOnlyCollection<string> selection,
        SaveInventory preview, CancellationToken ct)
    {
        root = LocalFiles.BasePath(root);
        using var guard = LocalFiles.Lock(root);
        RequireReady(root);
        return ImportLocked(root, package.Slots, selection, preview, ct);
    }

    internal static string? ImportLocked(string root, IReadOnlyList<SaveSlot> slots, IReadOnlyCollection<string> selection,
        SaveInventory preview, CancellationToken ct, string backupLabel = "导入前")
    {
        string profile = NativeSaves.Profile(root);
        var current = NativeSaves.Scan(profile);
        VerifyRepairState(preview, current);
        var content = SavePoints.Fingerprint(current.Slots, ct);
        if (preview.Content != null && preview.Content != content)
            throw new IOException("预览后本机存档内容发生变化，请重新核对。");
        var local = ByName(current);
        var shown = ByName(preview);
        var chosen = slots.Where(s => selection.Contains(s.Name)).ToList();
        if (chosen.Count == 0 || chosen.Count != selection.Count) throw new IOException("请选择要导入的存档。");
        bool repair = current.Incomplete.Count > 0;
        if (repair && (chosen.Count != 1 || !current.Incomplete.ContainsKey(NativeSaves.FolderName(chosen[0].Name))))
            throw new IOException("请先从备份中选择一个与损坏槽位同名的存档进行修复。");
        foreach (var slot in chosen)
            if (local.GetValueOrDefault(slot.Name)?.Stamp != shown.GetValueOrDefault(slot.Name)?.Stamp)
                throw new IOException("本机存档在预览后已更新，请重新导入并核对。");
        var replaced = chosen.Where(s => local.ContainsKey(s.Name)).Select(s => local[s.Name]).ToList();
        if (current.Slots.Sum(s => s.Size) - replaced.Sum(s => s.Size) + chosen.Sum(s => s.Size) > NativeSaves.Quota)
            throw new IOException("导入后将超过本游戏 256 MB 的存档容量。");
        string work = Transaction(root), ready = Path.Combine(work, "ready"), before = Path.Combine(work, "before");
        string? backup = null;
        string? repairVersion = null;
        bool committed = false;
        try
        {
            if (!repair) CopyTree(profile, ready, ct);
            foreach (var slot in chosen)
            {
                string name = NativeSaves.FolderName(slot.Name);
                string folder = Path.Combine(ready, name);
                ulong highest = repair ? current.Incomplete[name] : local.GetValueOrDefault(slot.Name)?.Highest ?? 0;
                string version = "v" + checked(highest + 1).ToString(CultureInfo.InvariantCulture);
                if (repair) repairVersion = Path.Combine(name, version);
                SavePackage.CopyVersion(slot, Path.Combine(folder, version), ct);
                var staged = NativeSaves.ReadContainer(folder);
                if (staged?.Name != slot.Name) throw new InvalidDataException("无法校验暂存的槽位。");
                NativeSaves.CheckGameData(staged, false, ct);
            }
            if (replaced.Count > 0) backup = BackupReplaced(root, backupLabel, replaced, ct);
            var latest = NativeSaves.Scan(profile);
            VerifyRepairState(current, latest);
            if (latest.Slots.Count != local.Count || latest.Slots.Any(s => local.GetValueOrDefault(s.Name)?.Stamp != s.Stamp) ||
                SavePoints.Fingerprint(latest.Slots, ct) != content)
                throw new IOException("导入期间游戏更新了存档，请重新读取后再试。");
            ct.ThrowIfCancellationRequested();
            LocalFiles.RequireStopped(root);
            if (repairVersion != null)
            {
                // Append one validated revision atomically. Never move or remove
                // unreadable originals, even if another slot is also damaged.
                string destination = Path.Combine(profile, repairVersion);
                LocalFiles.NoLinks(destination);
                Directory.Move(Path.Combine(ready, repairVersion), destination);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(profile)!);
                if (Directory.Exists(profile)) Directory.Move(profile, before);
                Directory.Move(ready, profile);
            }
            committed = true;
            return backup;
        }
        finally
        {
            if (!committed) RecoverLocked(root);
            else
            {
                // A successful swap stays committed if cleanup must be retried at the next lock.
                try { RemoveTree(work); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
