using System.Security.Cryptography;
using System.Text.Json;

namespace LarpManager;

internal sealed record SavePoint(Guid Id, DateTime Utc, int Count, long Size, string Content, string Sha256)
{
    public override string ToString() =>
        $"{Utc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  ·  {Count} 项  ·  {Math.Max(1, (Size + 1023) / 1024):N0} KB";
}

// The index only owns the ZIPs created here. Imports, migration backups and
// exports never participate in rotation, even if placed in the same folder.
internal static class SavePoints
{
    internal const int Limit = 5;
    static string Index(string root) => Path.Combine(LocalFiles.BasePath(root), LocalFiles.PrivateFolder, "save-points.json");
    internal static string Archive(string root, SavePoint point) => Path.Combine(SaveManager.BackupFolder(root),
        "play", FormattableString.Invariant($"GTAVI-{point.Utc:yyyyMMdd-HHmmss}-{point.Id:N}.zip"));

    internal static List<SavePoint> Read(string root)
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
        return points.Where(p =>
        {
            var path = Archive(root, p);
            LocalFiles.NoLinks(path);
            return File.Exists(path);
        }).Select(p => p with { Content = p.Content.ToUpperInvariant(), Sha256 = p.Sha256.ToUpperInvariant() }).ToList();
    }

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

    static void Retire(string root, SavePoint point)
    {
        string path = Archive(root, point);
        using var install = PinnedFiles.PinDirectory(root);
        if (install == null) return;
        using var backups = PinnedFiles.PinDirectory(Path.Combine(root, "backups"));
        if (backups == null) return;
        using var saves = PinnedFiles.PinDirectory(SaveManager.BackupFolder(root));
        if (saves == null) return;
        using var play = PinnedFiles.PinDirectory(Path.GetDirectoryName(path)!);
        if (play == null) return;
        using var handle = PinnedFiles.Open(path, directory: false, delete: true, out var info);
        if (handle == null || info.Links != 1) return;
        using var file = new FileStream(handle, FileAccess.Read);
        if (file.Length == point.Size && Digest(file, default) == point.Sha256)
            PinnedFiles.MarkForDeletion(handle);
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
                try { Retire(root, expired); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return (point, true);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }
}
