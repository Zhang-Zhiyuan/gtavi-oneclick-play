using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace LarpManager;

// ZIP paths are generated from indices. Names supplied by the package are never extracted as paths.
internal static class SavePackage
{
    const string Id = "gtavi-oneclick-saves";
    const string IndexFile = "gtavi-saves.json";
    const int IndexLimit = 4 << 20;
    const int MaxSlots = 1024, MaxFiles = 16384;
    sealed record Part(long Size, string Sha256);
    sealed record Entry(string Name, DateTime SavedUtc, List<Part> Files);
    sealed record Catalog(string Format, int Version, string TitleId, List<Entry> Slots);
    static InvalidDataException Invalid() => new("存档包格式或校验值有误。请选择「GTAVI 一键玩」导出的完整 ZIP。");
    static string Member(int slot, int file) =>
        "slots/" + NativeSaves.Index(slot) + "/" + (file == 0 ? "manifest" : NativeSaves.Index(file - 1));

    internal static string Transfer(Stream source, Stream dest, long expected, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        long copied = 0;
        int n;
        while ((n = source.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            copied += n;
            if (copied > expected) throw Invalid();
            dest.Write(buffer, 0, n);
            hash.AppendData(buffer, 0, n);
        }
        if (copied != expected) throw Invalid();
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static void Write(string dest, IReadOnlyList<SaveSlot> slots, CancellationToken ct, bool checkGameData = true)
    {
        if (slots.Count is 0 or > MaxSlots || slots.Sum(s => s.Size) > NativeSaves.Quota ||
            slots.Sum(s => (long)s.Manifest.Length) > 16L << 20 ||
            slots.Sum(s => s.Files.Length + 1) > MaxFiles) throw new InvalidDataException("没有可导出的存档，或存档超过容量限制。");
        LocalFiles.AtomicWrite(dest, output =>
        {
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, true);
            var entries = new List<Entry>();
            for (int s = 0; s < slots.Count; s++)
            {
                var slot = slots[s];
                if (checkGameData) NativeSaves.CheckGameData(slot, false, ct);
                var parts = new List<Part>();
                for (int f = 0; f <= slot.Files.Length; f++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (f != 0) LocalFiles.NoLinks(slot.Files[f - 1]);
                    using Stream source = f == 0 ? new MemoryStream(slot.Manifest, false) : File.OpenRead(slot.Files[f - 1]);
                    using var target = zip.CreateEntry(Member(s, f), CompressionLevel.Fastest).Open();
                    parts.Add(new(source.Length, Transfer(source, target, source.Length, ct)));
                }
                entries.Add(new(slot.Name, slot.ModifiedUtc, parts));
            }
            byte[] index = JsonSerializer.SerializeToUtf8Bytes(new Catalog(Id, 1, NativeSaves.TitleId, entries));
            if (index.Length > IndexLimit) throw Invalid();
            using var info = zip.CreateEntry(IndexFile).Open();
            info.Write(index);
            ct.ThrowIfCancellationRequested();
        });
    }

    internal static List<SaveSlot> Unpack(string path, string stage, CancellationToken ct)
    {
        LocalFiles.NoLinks(path);
        using var input = File.OpenRead(path);
        if (input.Length > NativeSaves.Quota + (48L << 20)) throw Invalid();
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        if (zip.Entries.Count is < 2 or > MaxFiles + 1) throw Invalid();
        var members = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
            if (!members.TryAdd(entry.FullName, entry)) throw Invalid();
        if (!members.Remove(IndexFile, out var index) || index.Length is < 1 or > IndexLimit) throw Invalid();
        using var indexBytes = new MemoryStream();
        using (var source = index.Open()) Transfer(source, indexBytes, index.Length, ct);
        Catalog? catalog;
        try { catalog = JsonSerializer.Deserialize<Catalog>(indexBytes.ToArray()); }
        catch (JsonException) { throw Invalid(); }
        if (catalog is not { Format: Id, Version: 1, TitleId: NativeSaves.TitleId, Slots.Count: > 0 and <= MaxSlots })
            throw Invalid();
        var result = new List<SaveSlot>();
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long payloadSize = 0, manifestSize = 0;
        for (int s = 0; s < catalog.Slots.Count; s++)
        {
            ct.ThrowIfCancellationRequested();
            var slot = catalog.Slots[s];
            if (slot is null || !NativeSaves.ValidName(slot.Name) || slot.SavedUtc.Kind != DateTimeKind.Utc || slot.SavedUtc.Year < 1601 ||
                slot.Files is not { Count: > 0 and <= NativeSaves.MaxBlobs + 1 })
                throw Invalid();
            string folder = Path.Combine(stage, NativeSaves.FolderName(slot.Name));
            if (!folders.Add(folder)) throw Invalid();
            string version = Path.Combine(folder, "v1");
            Directory.CreateDirectory(version);
            for (int f = 0; f < slot.Files.Count; f++)
            {
                var part = slot.Files[f];
                if (part is null || part.Size is < 0 or > NativeSaves.Quota || part.Sha256 is not { Length: 64 } ||
                    !members.Remove(Member(s, f), out var member) || member.Length != part.Size) throw Invalid();
                if (f == 0)
                {
                    manifestSize += part.Size;
                    if (part.Size > NativeSaves.ManifestLimit || manifestSize > 16L << 20) throw Invalid();
                }
                else if ((payloadSize += part.Size) > NativeSaves.Quota) throw Invalid();
                using var source = member.Open();
                using var dest = new FileStream(Path.Combine(version, f == 0 ? "manifest" : NativeSaves.Index(f - 1)),
                    FileMode.CreateNew, FileAccess.Write, FileShare.None);
                if (!string.Equals(Transfer(source, dest, part.Size, ct), part.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw Invalid();
            }
            File.SetLastWriteTimeUtc(Path.Combine(version, "manifest"), slot.SavedUtc);
            var native = NativeSaves.ReadContainer(folder);
            if (native == null || native.Name != slot.Name || native.Files.Length + 1 != slot.Files.Count) throw Invalid();
            NativeSaves.CheckGameData(native, false, ct);
            result.Add(native);
        }
        if (members.Count != 0) throw Invalid();
        return result;
    }

    internal static List<SaveSlot> CopyNative(string source, string stage, CancellationToken ct)
    {
        var slots = NativeSaves.FromNativeFolder(source, out bool standalone);
        if (slots.Count > MaxSlots || slots.Sum(s => s.Size) > NativeSaves.Quota) throw Invalid();
        var result = new List<SaveSlot>();
        foreach (var slot in slots)
        {
            ct.ThrowIfCancellationRequested();
            var folder = Path.Combine(stage, NativeSaves.FolderName(slot.Name));
            CopyVersion(slot, Path.Combine(folder, "v1"), ct);
            var copy = NativeSaves.ReadContainer(folder) ?? throw Invalid();
            NativeSaves.CheckGameData(copy, standalone, ct);
            result.Add(copy);
        }
        return result;
    }

    internal static void CopyVersion(SaveSlot slot, string version, CancellationToken ct)
    {
        LocalFiles.NoLinks(version);
        if (Directory.Exists(version) || File.Exists(version)) throw new IOException("目标槽位已被更新，请重新读取存档。");
        Directory.CreateDirectory(version);
        for (int i = 0; i < slot.Files.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            string from = slot.Files[i], to = Path.Combine(version, NativeSaves.Index(i));
            LocalFiles.NoLinks(from);
            using var input = File.OpenRead(from);
            using (var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                Transfer(input, output, input.Length, ct);
                output.Flush(true);
            }
            File.SetLastWriteTimeUtc(to, File.GetLastWriteTimeUtc(from));
        }
        string manifest = Path.Combine(version, "manifest");
        LocalFiles.AtomicWrite(manifest, output => output.Write(slot.Manifest));
        File.SetLastWriteTimeUtc(manifest, slot.ModifiedUtc);
    }
}
