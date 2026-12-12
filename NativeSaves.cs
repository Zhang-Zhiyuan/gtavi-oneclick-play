using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LarpManager;

internal sealed record SaveSlot(string Name, string Label, string Kind, DateTime ModifiedUtc, long Size,
    ulong Highest, byte[] Manifest, string[] Files, string Stamp)
{
    public string TimeText => ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string SizeText => Size >= 1 << 20 ? $"{Size / 1048576d:0.#} MB" : Size >= 1024 ? $"{(Size + 1023) / 1024} KB" : $"{Size} B";
    public override string ToString() => $"{Label} · {Name}";
}

internal sealed record SaveInventory(List<SaveSlot> Slots, List<string> Issues, string? Content = null)
{
    // Only a recognized container with no complete revision is repairable.
    // Access errors, redirects and unreadable legacy folders still block imports.
    internal Dictionary<string, ulong> Incomplete { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    internal bool CanRestore => Issues.Count == Incomplete.Count;
}

internal static class NativeSaves
{
    internal const string TitleId = "7952987A";
    internal const string RelativeProfile = @"data\7952987A\saves\0009000000000001\00000000-0000-0000-0000-00007952987a";
    internal const long Quota = 256L << 20;
    internal const int ManifestLimit = 256 << 10;
    internal const int MaxBlobs = 4096;
    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly StringComparer ByPath = StringComparer.OrdinalIgnoreCase;

    internal static string Profile(string root) => Path.Combine(LocalFiles.BasePath(root), RelativeProfile);
    internal static string Index(int n) => n.ToString(CultureInfo.InvariantCulture);
    internal static bool VersionNumber(string name, out ulong number)
    {
        number = 0;
        return name.Length > 1 && name[0] == 'v' && name[1] != '0' &&
            ulong.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    internal static List<string>? ManifestNames(byte[] bytes, int maxNames = MaxBlobs + 2)
    {
        var names = new List<string>();
        try
        {
            for (int i = 0; i < bytes.Length;)
            {
                if (bytes.Length - i < 4 || names.Count == maxNames) return null;
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i));
                i += 4;
                if (length > bytes.Length - i) return null;
                names.Add(Utf8.GetString(bytes, i, (int)length));
                i += (int)length;
            }
        }
        catch (DecoderFallbackException) { return null; }
        return names;
    }

    internal static bool ValidName(string? name) => name is { Length: > 0 and <= 256 } &&
        !name.EndsWith('.') && !name.Contains("..", StringComparison.Ordinal) &&
        Regex.IsMatch(name, @"\A(?:[A-Za-z0-9_/]*/)?[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant);

    internal static string FolderName(string name)
    {
        if (!ValidName(name)) throw new InvalidDataException("存档内部名称无效。");
        ulong hash = 0xcbf29ce484222325;
        var prefix = new StringBuilder();
        foreach (byte b in Encoding.UTF8.GetBytes(name))
        {
            hash = unchecked((hash ^ b) * 0x100000001b3UL);
            if (prefix.Length < 100)
                prefix.Append(char.IsAsciiLetterOrDigit((char)b) || b is (byte)'_' or (byte)'-' ? ((char)b).ToString() : $"%{b:X2}");
        }
        return prefix.ToString(0, Math.Min(100, prefix.Length)) + $"~{hash:x16}";
    }

    internal static byte[] ReadSmall(string path, int limit)
    {
        LocalFiles.NoLinks(path);
        using var file = File.OpenRead(path);
        if (file.Length > limit) throw new InvalidDataException("存档清单或描述文件超过大小限制。");
        var bytes = new byte[(int)file.Length];
        file.ReadExactly(bytes);
        return bytes;
    }

    static SaveSlot Describe(byte[] manifest, List<string> names, string[] files, ulong highest, DateTime fallback)
    {
        if (!ValidName(names[0]) || names.Skip(2).Any(string.IsNullOrEmpty) ||
            names.Skip(2).Distinct(StringComparer.Ordinal).Count() != files.Length)
            throw new InvalidDataException("存档清单包含无效或重复的名称。");
        long size = 0;
        var stamp = new StringBuilder(Convert.ToHexString(SHA256.HashData(manifest))).Append(':').Append(highest);
        foreach (string path in files)
        {
            LocalFiles.NoLinks(path);
            var info = new FileInfo(path);
            size = checked(size + info.Length);
            stamp.Append(':').Append(info.Directory?.Name).Append('/').Append(info.Length).Append('/').Append(info.LastWriteTimeUtc.Ticks);
        }
        string name = names[0], label = names[1];
        string kind = name switch
        {
            "Player" => "玩家资料", "SettingsProfileSettings" => "游戏设置",
            _ when name.StartsWith("SARC", StringComparison.OrdinalIgnoreCase) => "剧情存档",
            _ => "其他存档"
        };
        int header = names.IndexOf("Save Game Header", 2) - 2;
        if (header >= 0 && new FileInfo(files[header]).Length == 0x128)
        {
            byte[] bytes = ReadSmall(files[header], 0x128);
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes) == 6)
            {
                string title = Encoding.Unicode.GetString(bytes, 0x24, 0x100).Split('\0')[0].Trim();
                if (!string.IsNullOrEmpty(title)) label = title;
                uint seconds = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x10));
                if (seconds != 0) fallback = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            }
        }
        if (name == "Player") label = "玩家资料";
        if (name == "SettingsProfileSettings") label = "游戏语言与偏好";
        label = new string(label.Where(c => !char.IsControl(c)).Take(160).ToArray()).Trim();
        return new(name, label.Length == 0 ? name : label, kind, fallback, size, highest, manifest, files, stamp.ToString());
    }

    static SaveSlot? ReadVersion(string version, string? expectedFolder, ulong highest)
    {
        string file = Path.Combine(version, "manifest");
        LocalFiles.NoLinks(file);
        if (!File.Exists(file) || new FileInfo(file).Length > ManifestLimit) return null;
        byte[] bytes = ReadSmall(file, ManifestLimit);
        var names = ManifestNames(bytes);
        if (names is not { Count: >= 2 } || !ValidName(names[0]) ||
            (expectedFolder != null && !ByPath.Equals(FolderName(names[0]), expectedFolder)) ||
            names.Skip(2).Any(string.IsNullOrEmpty) || names.Skip(2).Distinct(StringComparer.Ordinal).Count() != names.Count - 2)
            return null;
        string[] files = Enumerable.Range(0, names.Count - 2).Select(i => Path.Combine(version, Index(i))).ToArray();
        return files.All(File.Exists) ? Describe(bytes, names, files, highest, File.GetLastWriteTimeUtc(file)) : null;
    }

    const string NoRevision = "找不到完整的已保存版本。";
    internal static SaveSlot? ReadContainer(string container)
    {
        var slot = ReadContainer(container, out var highest);
        if (slot == null && highest > 0) throw new InvalidDataException(NoRevision);
        return slot;
    }

    static SaveSlot? ReadContainer(string container, out ulong highest)
    {
        LocalFiles.NoLinks(container);
        string folder = Path.GetFileName(container);
        var versions = new SortedDictionary<ulong, string>();
        highest = 0;
        foreach (string entry in Directory.EnumerateFileSystemEntries(container, "v*"))
        {
            if (!VersionNumber(Path.GetFileName(entry), out ulong n)) continue;
            LocalFiles.NoLinks(entry);
            highest = Math.Max(highest, n);
            if (Directory.Exists(entry)) versions.Add(n, entry);
        }
        foreach (string version in versions.Values.Reverse())
        {
            if (ReadVersion(version, folder, highest) is { } slot) return slot;
        }
        return null;
    }

    // Older LARP releases used percent-encoded blob filenames and an optional .display file.
    static string? DecodeLegacy(string file)
    {
        if (file.Contains('.') || Regex.IsMatch(file, "%(?![0-9a-fA-F]{2})")) return null;
        return Uri.UnescapeDataString(file);
    }
    internal static SaveSlot? ReadLegacy(string folder)
    {
        LocalFiles.NoLinks(folder);
        string? name = DecodeLegacy(Path.GetFileName(folder));
        if (!ValidName(name)) return null;
        var blobs = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in Directory.EnumerateFiles(folder))
        {
            string? blob = DecodeLegacy(Path.GetFileName(path));
            if (blob != null && !blobs.TryAdd(blob, path)) throw new InvalidDataException("旧存档的文件名重复。");
        }
        if (blobs.Count == 0) return null;
        if (blobs.Count > MaxBlobs) throw new InvalidDataException("旧存档的文件数超过限制。");
        var display = Path.Combine(folder, ".display");
        string label = File.Exists(display) ? Utf8.GetString(ReadSmall(display, ManifestLimit)) : "";
        var names = new List<string> { name!, label };
        names.AddRange(blobs.Keys);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Utf8, true);
        foreach (string part in names)
        {
            byte[] value = Utf8.GetBytes(part);
            writer.Write(value.Length);
            writer.Write(value);
        }
        if (stream.Length > ManifestLimit) throw new InvalidDataException("旧存档清单过大。");
        return Describe(stream.ToArray(), names, blobs.Values.ToArray(), 0, blobs.Values.Max(File.GetLastWriteTimeUtc));
    }

    internal static SaveInventory Scan(string profile)
    {
        LocalFiles.NoLinks(profile);
        var slots = new Dictionary<string, SaveSlot>(StringComparer.Ordinal);
        var issues = new List<string>();
        var incomplete = new Dictionary<string, ulong>(ByPath);
        if (Directory.Exists(profile))
        {
            foreach (string folder in Directory.EnumerateDirectories(profile))
            {
                var name = Path.GetFileName(folder);
                if (name.Contains('.') || name.Length == 0) continue;
                try
                {
                    ulong highest = 0;
                    var slot = name.Contains('~') ? ReadContainer(folder, out highest) : ReadLegacy(folder);
                    if (slot == null && highest > 0)
                    {
                        if (highest < ulong.MaxValue && Regex.IsMatch(name, @"\A[A-Za-z0-9_%\-]{1,100}~[a-fA-F0-9]{16}\z"))
                            incomplete.Add(name, highest);
                        issues.Add(name + "（" + NoRevision + "）");
                    }
                    if (slot != null && (!slots.ContainsKey(slot.Name) || slot.Highest != 0)) slots[slot.Name] = slot;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException)
                { issues.Add(name + "（" + ex.Message + "）"); }
            }
        }
        return new(slots.Values.OrderBy(s => s.Kind == "剧情存档" ? 0 : 1).ThenByDescending(s => s.ModifiedUtc)
            .ThenBy(s => s.Name, StringComparer.Ordinal).ToList(), issues) { Incomplete = incomplete };
    }

    internal static List<SaveSlot> FromNativeFolder(string source, out bool standalone)
    {
        string path = LocalFiles.BasePath(source);
        LocalFiles.NoLinks(path);
        // A backup folder can itself be named v2 or contain a tilde. Its native
        // profile layout is stronger evidence than the name of the outer folder.
        string[] parts = RelativeProfile.Split(Path.DirectorySeparatorChar);
        string? profile = ByPath.Equals(Path.GetFileName(path), parts[^1]) ? path :
            Enumerable.Range(0, parts.Length).Select(i => Path.Combine(path, Path.Combine(parts[i..]))).FirstOrDefault(Directory.Exists);
        if (profile != null)
        {
            standalone = false;
            var inventory = Scan(profile);
            if (inventory.Issues.Count != 0) throw new InvalidDataException("有存档无法读取：" + inventory.Issues[0]);
            if (inventory.Slots.Count == 0) throw new InvalidDataException("所选文件夹内没有可导入的存档。");
            return inventory.Slots;
        }
        standalone = true;
        if (VersionNumber(Path.GetFileName(path), out ulong version))
            return [ReadVersion(path, null, version) ?? throw new InvalidDataException("此版本的存档不完整。")];
        if (Path.GetFileName(path).Contains('~'))
            return [ReadContainer(path) ?? throw new InvalidDataException("此槽位没有完整存档。")];
        if (File.Exists(Path.Combine(path, "Save%20Game%20Data")))
        {
            var old = ReadLegacy(path);
            if (old != null && ManifestNames(old.Manifest)!.Skip(2).Contains("Save Game Data")) return [old];
        }
        throw new InvalidDataException("请选择含本游戏存档的 saves 文件夹、游戏存档配置文件夹或单个槽位。");
    }

    internal static void CheckGameData(SaveSlot slot, bool requireGameHeader, CancellationToken ct)
    {
        var names = ManifestNames(slot.Manifest)!;
        int data = names.IndexOf("Save Game Data", 2) - 2, header = names.IndexOf("Save Game Header", 2) - 2;
        if (data < 0 || header < 0)
        {
            if (requireGameHeader || slot.Kind != "其他存档")
                throw new InvalidDataException(slot.Name + " 缺少游戏数据或描述文件。");
            return;
        }
        using var stream = File.OpenRead(slot.Files[data]);
        byte[] descriptor = ReadSmall(slot.Files[header], 0x128);
        byte[] prefix = new byte[0x170];
        if (descriptor.Length != 0x128 || BinaryPrimitives.ReadUInt32LittleEndian(descriptor) != 6 ||
            stream.Length < prefix.Length) throw new InvalidDataException(slot.Name + " 的游戏存档格式无法识别。");
        stream.ReadExactly(prefix);
        string innerName = Encoding.ASCII.GetString(prefix, 0x128, 0x38).Split('\0')[0];
        stream.Position = 0;
        if (!prefix.AsSpan(0, 4).SequenceEqual("ASAV"u8) || innerName != slot.Name ||
            BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(4)) != stream.Length ||
            BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(12)) != GameTextLanguage.DescriptorHash(descriptor) ||
            BinaryPrimitives.ReadUInt32LittleEndian(descriptor.AsSpan(8)) != GameTextLanguage.DataChecksum(stream, ct))
            throw new InvalidDataException(slot.Name + " 的游戏存档校验失败。");
    }
}
