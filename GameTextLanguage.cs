using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LarpManager;

// The title stores its menu and subtitle language in the SettingsProfileSettings
// container. LARP reads the highest complete v<N> directory on the next boot.
public static class GameTextLanguage
{
    public static readonly (string Tag, string Label)[] Choices =
    [
        ("zh-hans", "简体中文"), ("zh-hant", "繁體中文"), ("en", "English（英语）")
    ];

    const string ContainerName = "SettingsProfileSettings";
    const string RelativeContainer = @"data\7952987A\saves\0009000000000001\00000000-0000-0000-0000-00007952987a\SettingsProfileSettings~0b4e25fca06268d0";
    const string DataBlob = "Save Game Data";
    const string HeaderBlob = "Save Game Header";
    const int HeaderSize = 0x170;
    const int DescriptorSize = 0x128;
    static readonly string[] LanguagePath = ["$0x8c1c3948", "$0x6b34fe60", "$0x4b62d3b2", "$data"];

    sealed record Revision(string Directory, ulong Highest, byte[] Manifest, int BlobCount, int DataIndex, int HeaderIndex);
    sealed record Profile(byte[] Data, byte[] Header, int ValueOffset, uint Language);

    static InvalidDataException Invalid() => new("游戏语言配置的格式或校验值异常，原配置已保留。");
    static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    static void Put(Span<byte> data, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data[offset..], value);

    // The game's ASAV format hashes signed bytes with Jenkins one-at-a-time.
    static uint Hash(ReadOnlySpan<byte> data, uint seed = 0)
    {
        unchecked
        {
            uint h = seed;
            foreach (byte b in data)
            {
                h += (uint)(sbyte)b;
                h += h << 10;
                h ^= h >> 6;
            }
            h += h << 3;
            h ^= h >> 11;
            return h + (h << 15);
        }
    }
    static uint TagHash(string tag) => Hash(Encoding.ASCII.GetBytes(tag));
    static uint EnvelopeHash(byte[] data)
    {
        Span<byte> head = stackalloc byte[HeaderSize];
        data.AsSpan(0, HeaderSize).CopyTo(head);
        head.Slice(0x160, 4).Clear();
        return Hash(head, 0x4bf672ed);
    }
    static uint DescriptorHash(byte[] header)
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
    static List<string>? ManifestNames(byte[] bytes)
    {
        var names = new List<string>();
        for (int i = 0; i < bytes.Length;)
        {
            if (bytes.Length - i < 4) return null;
            uint length = U32(bytes, i);
            i += 4;
            if (length > bytes.Length-i || names.Count >= 256) return null;
            names.Add(Encoding.UTF8.GetString(bytes, i, (int)length));
            i += (int)length;
        }
        return names;
    }
    static string BlobPath(string directory, int i) => Path.Combine(directory, i.ToString(CultureInfo.InvariantCulture));
    static Revision? Latest(string container)
    {
        LocalFiles.NoLinks(container);
        if (!Directory.Exists(container)) return null;
        var versions = new SortedDictionary<ulong, string>();
        foreach (string path in Directory.EnumerateDirectories(container, "v*"))
        {
            var name = Path.GetFileName(path);
            if (name.Length>1 && name[0]=='v' && name[1]!='0' &&
                ulong.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out ulong n))
                versions.Add(n, path);
        }
        if (versions.Count == 0)
        {
            if (Directory.EnumerateFileSystemEntries(container).Select(Path.GetFileName)
                .Any(n => n != null && !n.StartsWith(".language-", StringComparison.Ordinal) &&
                    !(n.StartsWith('v') && n.EndsWith(".new", StringComparison.Ordinal)))) throw Invalid();
            return null;
        }
        ulong highest = versions.Keys.Last();
        foreach (var path in versions.Values.Reverse())
        {
            var file = Path.Combine(path, "manifest");
            if (!File.Exists(file)) continue;
            var manifest = ReadLimited(file, 65536);
            var names = ManifestNames(manifest);
            if (names == null || names.Count<2 || names[0]!=ContainerName) continue;
            var blobs = names.Skip(2).ToList();
            if (!Enumerable.Range(0, blobs.Count).All(i => File.Exists(BlobPath(path, i)))) continue;
            int data = blobs.IndexOf(DataBlob), header = blobs.IndexOf(HeaderBlob);
            if (data<0 || header<0 || blobs.Distinct(StringComparer.Ordinal).Count()!=blobs.Count) throw Invalid();
            return new(path, highest, manifest, blobs.Count, data, header);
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
        var json = new Utf8JsonReader(data.AsSpan(HeaderSize));
        try
        {
            if (!json.Read()) throw Invalid();
            foreach (string key in LanguagePath)
            {
                if (json.TokenType!=JsonTokenType.StartObject) throw Invalid();
                bool found=false;
                while (json.Read() && json.TokenType==JsonTokenType.PropertyName)
                {
                    bool match=json.ValueTextEquals(key);
                    if (!json.Read()) throw Invalid();
                    if (match) { found=true; break; }
                    json.Skip();
                }
                if (!found) throw Invalid();
            }
            if (json.TokenType!=JsonTokenType.String || json.ValueIsEscaped || json.ValueSpan.Length!=10 ||
                !json.ValueSpan.StartsWith("0x"u8) || !uint.TryParse(Encoding.ASCII.GetString(json.ValueSpan[2..]),
                NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint code)) throw Invalid();
            // TokenStartIndex points at the opening quote. Keep all other bytes intact.
            return new(data, header, HeaderSize+checked((int)json.TokenStartIndex)+3, code);
        }
        catch (JsonException) { throw Invalid(); }
    }
    static Profile ReadProfile(Revision r) => Decode(ReadLimited(BlobPath(r.Directory,r.DataIndex), 16<<20),
        ReadLimited(BlobPath(r.Directory,r.HeaderIndex), DescriptorSize));
    public static string? Read(string root)
    {
        var revision = Latest(Path.Combine(root, RelativeContainer));
        if (revision == null) return null;
        uint value = ReadProfile(revision).Language;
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
    static Profile CreateInitial(uint language)
    {
        // Only the text preference is specified. Absent properties use the title's defaults.
        string code = language.ToString("x8",CultureInfo.InvariantCulture);
        string json = "{\"$0x8c1c3948\":{\"$0x1141d443\":6,\"$0x112b5803\":0,\"$0x6b34fe60\":{\"$0x1141d443\":6,\"$0x112b5803\":0,\"$0x4b62d3b2\":{\"$data\":\"0x"+code+"\"}}}}";
        var body = Encoding.UTF8.GetBytes(json);
        var data = new byte[HeaderSize+body.Length];
        var meta = new byte[DescriptorSize];
        uint size=(uint)data.Length, time=checked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        "ASAV"u8.CopyTo(data);
        Put(data,4,2); Put(data,8,2); Put(data,12,1); Put(data,0x14,HeaderSize);
        Put(data,0x1c,size); Put(data,0x20,time); Put(data,0x168,size);
        Encoding.Unicode.GetBytes("Profile Settings").CopyTo(data,0x28);
        Encoding.ASCII.GetBytes(ContainerName).CopyTo(data,0x128);
        body.CopyTo(data,HeaderSize);
        Put(data,0x160,EnvelopeHash(data));
        Put(meta,0,6); Put(meta,4,size); Put(meta,8,Hash(data)); Put(meta,0x10,time); Put(meta,0x20,size);
        data.AsSpan(0x28,0x100).CopyTo(meta.AsSpan(0x24));
        Put(meta,12,DescriptorHash(meta));
        return Decode(data,meta);
    }

    static void CopyRevision(Revision r,string destination)
    {
        for (int i = 0; i < r.BlobCount; i++)
        {
            string source = BlobPath(r.Directory, i);
            LocalFiles.NoLinks(source);
            LocalFiles.CopyAtomic(source, BlobPath(destination, i));
        }
        LocalFiles.AtomicWrite(Path.Combine(destination,"manifest"),s=>s.Write(r.Manifest));
    }

    // Caller holds the same per-installation lock used by Game.RunWorker.
    public static void Apply(string root, string tag)
    {
        if(!Choices.Any(v=>v.Tag==tag)) throw new InvalidDataException("请选择支持的游戏文本语言。");
        LocalFiles.RequireStopped(root);
        string container=Path.Combine(root,RelativeContainer);
        var current=Latest(container);
        uint language=TagHash(tag);
        var original=current==null?null:ReadProfile(current);
        if(original?.Language==language)return;
        Profile profile;
        if (original == null)
        {
            profile = CreateInitial(language);
        }
        else
        {
            profile = original with { Data = (byte[])original.Data.Clone(), Header = (byte[])original.Header.Clone() };
            Encoding.ASCII.GetBytes(language.ToString("x8",CultureInfo.InvariantCulture)).CopyTo(profile.Data,profile.ValueOffset);
            Put(profile.Header, 8, Hash(profile.Data));
            Put(profile.Header, 12, DescriptorHash(profile.Header));
        }
        string id=Guid.NewGuid().ToString("N");
        string stage=Path.Combine(container,".language-"+id);
        string next=Path.Combine(container,"v"+checked((current?.Highest??0)+1).ToString(CultureInfo.InvariantCulture));
        LocalFiles.NoLinks(stage);Directory.CreateDirectory(stage);
        try
        {
            if(current!=null)
            {
                string backup=Path.Combine(root,"backups","game-language-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+id[..8],Path.GetFileName(current.Directory));
                CopyRevision(current,backup);
                CopyRevision(current,stage);
            }
            else LocalFiles.AtomicWrite(Path.Combine(stage,"manifest"),f=>f.Write(InitialManifest()));
            var dataFile=BlobPath(stage,current?.DataIndex??0);
            var headerFile=BlobPath(stage,current?.HeaderIndex??1);
            LocalFiles.AtomicWrite(dataFile,f=>f.Write(profile.Data));
            LocalFiles.AtomicWrite(headerFile,f=>f.Write(profile.Header));
            if(Decode(ReadLimited(dataFile,16<<20),ReadLimited(headerFile,DescriptorSize)).Language!=language)throw Invalid();
            LocalFiles.RequireStopped(root);
            var latest=Latest(container);
            if(latest?.Highest!=current?.Highest || latest?.Directory!=current?.Directory)
                throw new IOException("游戏在操作期间保存了新设置，请重新打开画面与启动页后重试。");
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
