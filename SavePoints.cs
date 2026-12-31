using System.Security.Cryptography;
using System.Text.Json;

namespace LarpManager;

internal sealed record SavePoint(Guid Id, DateTime Utc, int Count, long Size, string Content, string Sha256)
{
    internal static string FormatSize(long bytes) => bytes >= 1 << 20
        ? $"{bytes / 1048576d:0.#} MB" : $"{Math.Max(1, (bytes + 1023) / 1024):N0} KB";
    public override string ToString() =>
        $"{Utc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ·  {Count} 项  ·  {FormatSize(Size)}";
}

// The index only owns the ZIPs created here. Imports, migration backups and
// exports never participate in rotation, even if placed in the same folder.
internal static class SavePoints
{
    internal const int Limit = 5;
    static string Index(string root) => Path.Combine(LocalFiles.BasePath(root), LocalFiles.PrivateFolder, "save-points.json");
    static string Folder(string root) => Path.Combine(SaveManager.BackupFolder(root), "play");
    internal static string Archive(string root, SavePoint point) => Path.Combine(Folder(root),
        FormattableString.Invariant($"GTAVI-{point.Utc:yyyyMMdd-HHmmss}-{point.Id:N}.zip"));

    internal static bool IsRegisteredArchive(string root, string path) =>
        string.Equals(Path.GetDirectoryName(path), Folder(root), StringComparison.OrdinalIgnoreCase) &&
        Registered(root).Any(point => string.Equals(Archive(root, point), path, StringComparison.OrdinalIgnoreCase));

    static List<SavePoint> Registered(string root)
    {
        var index = Index(root);
        LocalFiles.NoLinks(index);
        if (!File.Exists(index)) return [];
        List<SavePoint>? points;
        try { points = JsonSerializer.Deserialize<List<SavePoint>>(NativeSaves.ReadSmall(index, 32768), LocalFiles.Json); }
        catch (JsonException) { points = null; }
        if (points == null || points.Count > Limit || points.Any(p => p == null || p.Id == Guid.Empty ||
            p.Utc.Kind != DateTimeKind.Utc || p.Count is < 1 or > 1024 || p.Size <= 0 || p.Size > NativeSaves.Quota + (48L << 20) ||
            !GitHubReleases.ValidHash(p.Content) || !GitHubReleases.ValidHash(p.Sha256)) ||
            points.Select(p => p.Id).Distinct().Count() != points.Count)
            throw new InvalidDataException("启动备份索引损坏。可在「打开自动备份」的 play 文件夹中手动导入原 ZIP。");
        return points;
    }

    internal static List<SavePoint> Read(string root) =>
        Registered(root).Where(p =>
        {
            var path = Archive(root, p);
            LocalFiles.NoLinks(path);
            return File.Exists(path);
        }).Select(p => p with { Content = p.Content.ToUpperInvariant(), Sha256 = p.Sha256.ToUpperInvariant() }).ToList();

    static string Digest(Stream input, CancellationToken ct) =>
        SavePackage.Transfer(input, Stream.Null, input.Length, ct);

    // Game versions and file timestamps can change without the contents changing.
    internal static string Fingerprint(IEnumerable<SaveSlot> slots, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var slot in slots.OrderBy(s => s.Name, StringComparer.Ordinal))
        {
            hash.AppendData(SHA256.HashData(slot.Manifest));
            foreach (var file in slot.Files)
            {
                ct.ThrowIfCancellationRequested();
                LocalFiles.NoLinks(file);
                using var stream = File.OpenRead(file);
                hash.AppendData(Convert.FromHexString(Digest(stream, ct)));
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static PreparedSaves Open(string root, SavePoint point, CancellationToken ct)
    {
        var path = Archive(root, point);
        LocalFiles.NoLinks(path);
        using var input = File.OpenRead(path);
        if (input.Length != point.Size || Digest(input, ct) != point.Sha256)
            throw new InvalidDataException("这份启动备份已被修改或损坏，请选择其他时间的备份。");
        return new PreparedSaves(path, false, ct);
    }

    static bool Original(string root, SavePoint point, CancellationToken ct)
    {
        var path = Archive(root, point);
        LocalFiles.NoLinks(path);
        // Access failures are temporary. Abort rotation rather than silently
        // dropping a locked backup from the history.
        using var input = File.OpenRead(path);
        return input.Length == point.Size && Digest(input, ct) == point.Sha256;
    }

    internal static void Delete(string root, IReadOnlyList<SavePoint> displayed,
        IReadOnlyList<SavePoint> selected, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        root = LocalFiles.BasePath(root);
        // This operation must never recover, import or otherwise touch live slots.
        using var guard = LocalFiles.Lock(root, recoverSaves: false);
        SaveManager.RequireReady(root);
        using var metadata = Pin(Path.Combine(root, LocalFiles.PrivateFolder));
        var current = Read(root);
        var remove = selected.ToHashSet();
        if (remove.Count == 0 || remove.Count != selected.Count || !remove.IsSubsetOf(current) ||
            !current.SequenceEqual(displayed))
            throw new IOException("备份列表已变化，请重新核对要删除的备份。");
        var keep = current.Where(p => !remove.Contains(p)).ToList();
        Retire(root, remove, ct, () => LocalFiles.Save(Index(root), keep));
    }

    static Microsoft.Win32.SafeHandles.SafeFileHandle Pin(string directory) =>
        PinnedFiles.PinDirectory(directory) ?? throw new IOException("无法锁定备份目录，请刷新后重试。");

    static void Retire(string root, IEnumerable<SavePoint> points, CancellationToken ct, Action? updateIndex = null)
    {
        using var install = Pin(root);
        using var backups = Pin(Path.Combine(root, "backups"));
        using var saves = Pin(SaveManager.BackupFolder(root));
        using var play = Pin(Path.Combine(SaveManager.BackupFolder(root), "play"));
        var files = new List<FileStream>();
        int marked = 0;
        try
        {
            // Keep all handles exclusive from inspection through the index commit.
            foreach (var point in points)
            {
                ct.ThrowIfCancellationRequested();
                var handle = PinnedFiles.Open(Archive(root, point), directory: false, delete: true, out var info)
                    ?? throw new IOException("备份正被占用、只读或无法访问，请关闭相关程序后再试。");
                var file = new FileStream(handle, FileAccess.Read);
                files.Add(file);
                if (info.Links != 1 || file.Length != point.Size || Digest(file, ct) != point.Sha256)
                    throw new IOException("备份内容已变化或包含硬链接，已停止删除。请打开自动备份文件夹核对。");
            }
            ct.ThrowIfCancellationRequested();
            foreach (var file in files)
            {
                if (!PinnedFiles.MarkForDeletion(file.SafeFileHandle))
                    throw new IOException("无法删除备份，请检查文件权限。");
                marked++;
            }
            try { updateIndex?.Invoke(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("无法更新备份清单，已取消删除。请检查文件占用和写入权限。", ex);
            }
        }
        catch
        {
            // A Windows delete disposition takes effect on close. Undo it if
            // another mark or the atomic index replacement failed.
            bool restored = true;
            for (int i = 0; i < marked; i++)
                restored &= PinnedFiles.SetDeletePending(files[i].SafeFileHandle, false);
            if (!restored) throw new IOException("部分备份未能保留，请刷新列表并核对自动备份文件夹。");
            throw;
        }
        finally { foreach (var file in files) file.Dispose(); }
    }

    internal static (SavePoint? Point, bool Created) Create(string root, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        root = LocalFiles.BasePath(root);
        using var guard = LocalFiles.Lock(root);
        SaveManager.RequireReady(root);
        var inventory = NativeSaves.Scan(NativeSaves.Profile(root));
        SaveManager.RequireComplete(inventory);
        if (inventory.Slots.Count == 0) return (null, false);
        if (inventory.Slots.Sum(s => s.Size) > NativeSaves.Quota)
            throw new InvalidDataException("本机存档超过容量限制。");
        var points = Read(root);
        string fingerprint = Fingerprint(inventory.Slots, ct);
        if (points.FirstOrDefault() is {} latest && latest.Content == fingerprint && Original(root, latest, ct))
            return (latest, false);

        var point = new SavePoint(Guid.NewGuid(), DateTime.UtcNow, inventory.Slots.Count, 0, fingerprint, "");
        var dest = Archive(root, point);
        var stage = dest + ".pending";
        SavePackage.Write(stage, inventory.Slots, ct);
        try
        {
            using (var input = File.OpenRead(stage))
            {
                point = point with { Size = input.Length, Sha256 = Digest(input, ct) };
                using var check = new PreparedSaves(stage, false, ct);
                if (Fingerprint(check.Slots, ct) != fingerprint)
                    throw new IOException("备份期间存档发生变化，请退出游戏后重试。");
            }

            // Publish the verified index before retiring anything. A crash can
            // leave an extra ZIP, never a missing previous recovery point.
            var keep = points.Where(p => Original(root, p, ct)).Prepend(point).ToList();
            ct.ThrowIfCancellationRequested();
            File.Move(stage, dest);
            LocalFiles.Save(Index(root), keep.Take(Limit).ToList());
            foreach (var expired in keep.Skip(Limit))
            {
                try { Retire(root, [expired], default); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return (point, true);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }
}
