using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace LarpManager;

// The title keeps language and gameplay controls together in SettingsProfileSettings.
// Publish one complete revision for both engines so neither edit can clobber the other.
public static class GameTextLanguage
{
    public static readonly (string Tag, string Label)[] Choices =
    [
        ("zh-hans", "简体中文"), ("zh-hant", "繁體中文"), ("en", "English（英语）")
    ];

    const string ContainerName = "SettingsProfileSettings";
    const string RelativeContainer = NativeSaves.RelativeProfile + @"\SettingsProfileSettings~0b4e25fca06268d0";
    const string DataBlob = "Save Game Data";
    const string HeaderBlob = "Save Game Header";
    const int HeaderSize = 0x170;
    const int DescriptorSize = 0x128;
    sealed record Revision(string Directory, ulong Highest, byte[] Manifest, string[] Files, int DataIndex, int HeaderIndex);
    sealed record Profile(byte[] Data, byte[] Header, GameProfileJson Json, uint? Language);

    static InvalidDataException Invalid() => new("游戏偏好配置的格式或校验值异常，原配置已保留。");
    static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    static void Put(Span<byte> data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data[offset..], value);

    // The game's ASAV format hashes signed bytes with Jenkins one-at-a-time.
    static uint Accumulate(ReadOnlySpan<byte> data, uint h)
    {
        unchecked
        {
            foreach (byte b in data)
            {
                h += (uint)(sbyte)b;
                h += h << 10;
                h ^= h >> 6;
            }
            return h;
        }
    }
    static uint Finish(uint h)
    {
        unchecked { h += h << 3; h ^= h >> 11; return h + (h << 15); }
    }
    static uint Hash(ReadOnlySpan<byte> data, uint seed = 0) => Finish(Accumulate(data, seed));
    internal static uint DataChecksum(Stream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[81920];
        uint h = 0;
        int count;
        while ((count = stream.Read(buffer)) != 0)
        {
            ct.ThrowIfCancellationRequested();
            h = Accumulate(buffer.AsSpan(0, count), h);
        }
        return Finish(h);
    }
    static uint TagHash(string tag) => Hash(Encoding.ASCII.GetBytes(tag));
    static uint EnvelopeHash(byte[] data)
    {
        Span<byte> head = stackalloc byte[HeaderSize];
        data.AsSpan(0, HeaderSize).CopyTo(head);
        head.Slice(0x160, 4).Clear();
        return Hash(head, 0x4bf672ed);
    }
    internal static uint DescriptorHash(byte[] header)
    {
        uint h = Hash(header.AsSpan(0x10, 8));
        h = Hash(header.AsSpan(0x24, 0x100), h);
        h = Hash(header.AsSpan(0x18, 4), h);
        h = Hash(header.AsSpan(0x1c, 4), h);
        h = Hash(header.AsSpan(0x20, 4), h);
        return Hash(header.AsSpan(8, 4), h);
    }

    static byte[] ReadLimited(string path, int limit)
    {
        LocalFiles.NoLinks(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > limit) throw Invalid();
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }
    static string BlobPath(string directory, int i) => Path.Combine(directory, i.ToString(CultureInfo.InvariantCulture));
    static Revision? Legacy(string container)
    {
        string folder = Path.Combine(Path.GetDirectoryName(container)!, ContainerName);
        LocalFiles.NoLinks(folder);
        if (!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any()) return null;
        var slot = NativeSaves.ReadLegacy(folder) ?? throw Invalid();
        var names = NativeSaves.ManifestNames(slot.Manifest) ?? throw Invalid();
        int data = names.IndexOf(DataBlob, 2) - 2, header = names.IndexOf(HeaderBlob, 2) - 2;
        if (data < 0 || header < 0) throw Invalid();
        return new(folder, 0, slot.Manifest, slot.Files, data, header);
    }

    static Revision? Latest(string container)
    {
        LocalFiles.NoLinks(container);
        if (!Directory.Exists(container)) return Legacy(container);
        var versions = new SortedDictionary<ulong, string>();
        foreach (string path in Directory.EnumerateDirectories(container, "v*"))
        {
            var name = Path.GetFileName(path);
            if (NativeSaves.VersionNumber(name, out ulong n))
                versions.Add(n, path);
        }
        if (versions.Count == 0)
        {
            if (Directory.EnumerateFileSystemEntries(container).Select(Path.GetFileName)
                .Any(n => n != null && !n.StartsWith(".language-", StringComparison.Ordinal) &&
                    !(n.StartsWith('v') && n.EndsWith(".new", StringComparison.Ordinal)))) throw Invalid();
            return Legacy(container);
        }
        ulong highest = versions.Keys.Last();
        foreach (var path in versions.Values.Reverse())
        {
            var file = Path.Combine(path, "manifest");
            if (!File.Exists(file)) continue;
            var manifest = ReadLimited(file, NativeSaves.ManifestLimit);
            var names = NativeSaves.ManifestNames(manifest);
            if (names == null || names.Count<2 || names[0]!=ContainerName) continue;
            var blobs = names.Skip(2).ToList();
            var files = Enumerable.Range(0, blobs.Count).Select(i => BlobPath(path, i)).ToArray();
            if (!files.All(File.Exists)) continue;
            int data = blobs.IndexOf(DataBlob), header = blobs.IndexOf(HeaderBlob);
            if (data<0 || header<0 || blobs.Distinct(StringComparer.Ordinal).Count()!=blobs.Count) throw Invalid();
            return new(path, highest, manifest, files, data, header);
        }
        throw Invalid();
    }

    static Profile Decode(byte[] data, byte[] header)
    {
        if (data.Length <= HeaderSize || header.Length != DescriptorSize || !data.AsSpan(0,4).SequenceEqual("ASAV"u8)
            || U32(data,4)!=2 || U32(data,0x14)!=HeaderSize || U32(data,0x1c)!=data.Length || U32(data,0x168)!=data.Length
            || !data.AsSpan(0x128,ContainerName.Length).SequenceEqual("SettingsProfileSettings"u8)
            || U32(data,0x160)!=EnvelopeHash(data) || U32(header,0)!=6 || U32(header,4)!=data.Length
            || U32(header,8)!=Hash(data) || U32(header,12)!=DescriptorHash(header)) throw Invalid();
        var json = new GameProfileJson(data.AsMemory(HeaderSize));
        return new(data, header, json, json.ReadLanguage());
    }
    static Profile ReadProfile(Revision r) => Decode(ReadLimited(r.Files[r.DataIndex], 16<<20),
        ReadLimited(r.Files[r.HeaderIndex], DescriptorSize));
    public static string? Read(string root)
    {
        var revision = Latest(Path.Combine(root, RelativeContainer));
        if (revision == null) return null;
        if (ReadProfile(revision).Language is not uint value) return null;
        foreach (var option in Choices) if (TagHash(option.Tag)==value) return option.Tag;
        return "0x"+value.ToString("x8", CultureInfo.InvariantCulture);
    }

    static byte[] InitialManifest()
    {
        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result,Encoding.UTF8,true);
        foreach(var name in new[]{ContainerName,ContainerName,DataBlob,HeaderBlob})
        {
            var bytes=Encoding.UTF8.GetBytes(name);
            writer.Write(bytes.Length); writer.Write(bytes);
        }
        return result.ToArray();
    }
    static Profile Encode(Profile? original, GameProfileJson json)
    {
        int size = checked(HeaderSize + json.Body.Length);
        if (size > 16 << 20) throw Invalid();
        byte[] data = new byte[size];
        byte[] meta = original == null ? new byte[DescriptorSize] : (byte[])original.Header.Clone();
        if (original == null)
        {
            uint time = checked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            "ASAV"u8.CopyTo(data);
            Put(data,4,2); Put(data,8,2); Put(data,12,1); Put(data,0x14,HeaderSize);
            Put(data,0x20,time);
            Encoding.Unicode.GetBytes("Profile Settings").CopyTo(data,0x28);
            Encoding.ASCII.GetBytes(ContainerName).CopyTo(data,0x128);
            Put(meta,0,6); Put(meta,0x10,time);
            data.AsSpan(0x28,0x100).CopyTo(meta.AsSpan(0x24));
        }
        else original.Data.AsSpan(0,HeaderSize).CopyTo(data);
        json.Body.Span.CopyTo(data.AsSpan(HeaderSize));
        Put(data,0x1c,(uint)size); Put(data,0x168,(uint)size);
        Put(data,0x160,EnvelopeHash(data));
        Put(meta,4,(uint)size); Put(meta,0x20,(uint)size);
        Put(meta,8,Hash(data)); Put(meta,12,DescriptorHash(meta));
        return Decode(data,meta);
    }

    static void CopyRevision(Revision r,string destination)
    {
        for (int i = 0; i < r.Files.Length; i++)
        {
            string source = r.Files[i];
            LocalFiles.NoLinks(source);
            LocalFiles.CopyAtomic(source, BlobPath(destination, i));
        }
        LocalFiles.AtomicWrite(Path.Combine(destination,"manifest"),s=>s.Write(r.Manifest));
    }

    // Caller holds the same per-installation lock used by Game.RunWorker.
    public static void Apply(string root, string tag) => Apply(root, tag, null);

    internal static void Apply(string root, string? tag, GameplayOptions? gameplay)
    {
        if (tag != null && !Choices.Any(v=>v.Tag==tag)) throw new InvalidDataException("请选择支持的游戏文本语言。");
        if (tag == null && (gameplay == null || !gameplay.Managed)) return;
        LocalFiles.RequireStopped(root);
        string container=Path.Combine(root,RelativeContainer);
        var current=Latest(container);
        var original=current==null?null:ReadProfile(current);
        var json = original?.Json ?? GameProfileJson.Empty();
        if (tag != null) json.SetLanguage(TagHash(tag));
        gameplay?.Write(json);
        if (!json.Changed) return;
        var profile = Encode(original, json);
        string id=Guid.NewGuid().ToString("N");
        string stage=Path.Combine(container,".language-"+id);
        string next=Path.Combine(container,"v"+checked((current?.Highest??0)+1).ToString(CultureInfo.InvariantCulture));
        LocalFiles.NoLinks(stage);Directory.CreateDirectory(stage);
        try
        {
            if(current!=null)
            {
                if (original!.Language != profile.Language)
                {
                    string revision = current.Highest == 0 ? "v1" : Path.GetFileName(current.Directory);
                    string backup=Path.Combine(root,"backups","game-language-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+id[..8],revision);
                    CopyRevision(current,backup);
                }
                CopyRevision(current,stage);
            }
            else LocalFiles.AtomicWrite(Path.Combine(stage,"manifest"),f=>f.Write(InitialManifest()));
            var dataFile=BlobPath(stage,current?.DataIndex??0);
            var headerFile=BlobPath(stage,current?.HeaderIndex??1);
            LocalFiles.AtomicWrite(dataFile,f=>f.Write(profile.Data));
            LocalFiles.AtomicWrite(headerFile,f=>f.Write(profile.Header));
            var verified = Decode(ReadLimited(dataFile,16<<20),ReadLimited(headerFile,DescriptorSize));
            if (!verified.Data.AsSpan().SequenceEqual(profile.Data) || !verified.Header.AsSpan().SequenceEqual(profile.Header)) throw Invalid();
            LocalFiles.RequireStopped(root);
            var latest=Latest(container);
            if(latest?.Highest!=current?.Highest || latest?.Directory!=current?.Directory)
                throw new IOException("游戏在操作期间保存了新设置，请重新打开启动与监控页后重试。");
            if(latest!=null && original!=null)
            {
                var disk=ReadProfile(latest);
                if(!disk.Data.AsSpan().SequenceEqual(original.Data) || !disk.Header.AsSpan().SequenceEqual(original.Header)
                    || !latest.Manifest.AsSpan().SequenceEqual(current!.Manifest))
                    throw new IOException("游戏设置已被其他程序更新，请重新读取后再试。");
            }
            Directory.Move(stage,next);
        }
        finally
        {
            if(Directory.Exists(stage))
            {
                LocalFiles.NoLinks(stage);
                foreach(string file in Directory.EnumerateFiles(stage)) File.Delete(file);
                Directory.Delete(stage);
            }
        }
    }
}
