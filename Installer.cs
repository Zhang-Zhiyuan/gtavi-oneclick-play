using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LarpManager;

public sealed record ChangeFile(string Name,string? Before,string? After);
public sealed class Snapshot
{
    public string Id {get;set;}="";
    public string? BeforeVersion {get;set;}
    public string AfterVersion {get;set;}="";
    public string? PriorSnapshot {get;set;}
    // Older snapshots only recorded the parsed entries, even for a manual installation.
    public bool? HadOwnedFile {get;set;}
    public bool SaveCache {get;set;}
    public bool RestoreEmptyCache {get;set;}
    public string? RetiredCacheId {get;set;}
    public List<ChangeFile> Files {get;set;}=[];
    public Dictionary<string,string> BeforeOwned {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,string> AfterOwned {get;set;}=new(StringComparer.OrdinalIgnoreCase);
}
public sealed partial class Installer
{
    sealed record InstallState(int Format,string? Version);
    public string Root {get;}
    string Home=>Path.Combine(Root,LocalFiles.PrivateFolder);
    string Pending=>Path.Combine(Home,"pending.txt");
    string Last=>Path.Combine(Home,"last.txt");
    string Owned=>Path.Combine(Home,"owned.json");
    string Marker=>Path.Combine(Home,"manager.json");
    public Installer(string root){Root=LocalFiles.BasePath(root);}
    string SnapshotDir(string id)
    {
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("还原点标识无效。");
        return Path.Combine(Home,"snapshots",id);
    }
    public bool NeedsRecovery=>File.Exists(Pending);
    Dictionary<string,string>? ReadOwned()
    {
        LocalFiles.NoLinks(Owned);
        if (!File.Exists(Owned)) return null;
        try { return new(LocalFiles.Read<Dictionary<string,string>>(Owned), StringComparer.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or ArgumentException) { return null; }
    }
    internal bool MissingRuntimeFiles()
    {
        if (!File.Exists(Owned)) return false;
        var files = ReadOwned();
        if (files == null || !files.ContainsKey("bin/larp.exe")) return true;
        foreach (string name in files.Keys)
        {
            if (!name.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(name).ToLowerInvariant() is not (".exe" or ".dll" or ".dxil")) continue;
            if (new FileInfo(LocalFiles.Inside(Root, name)) is not { Exists: true, Length: > 0 }) return true;
        }
        return false;
    }
    string? LastId()=>File.Exists(Last)?File.ReadAllText(Last).Trim():null;
    Snapshot Load(string id)
    {
        var path=Path.Combine(SnapshotDir(id),"snapshot.json");
        LocalFiles.NoLinks(path);
        var info=LocalFiles.Read<Snapshot>(path);
        if(info.Id!=id)throw new InvalidDataException("还原点内容与目录不一致。");
        return info;
    }
    Snapshot? PreviousRelease()
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(string? id=LastId();id!=null;)
        {
            if(!seen.Add(id))throw new InvalidDataException("还原点记录含有循环。");
            var snapshot=Load(id);
            if(snapshot.BeforeVersion!=null && !string.Equals(snapshot.BeforeVersion,snapshot.AfterVersion,StringComparison.OrdinalIgnoreCase))return snapshot;
            id=snapshot.PriorSnapshot;
        }
        return null;
    }
    public string? RollbackVersion()=>PreviousRelease()?.BeforeVersion;
    public string? KnownVersion()
    {
        if(!LocalFiles.HasInstallation(Root))return null;
        if(LocalFiles.BuildVersion(Root) is string version)return version;
        if(File.Exists(Marker))
        {
            try { var recorded=LocalFiles.Read<InstallState>(Marker); if(recorded.Format==1 && recorded.Version!=null)return recorded.Version; }
            catch(JsonException) { }
        }
        return LastId() is string id?Load(id).AfterVersion:null;
    }
    void RecordVersion(string? version)=>LocalFiles.Save(Marker,new InstallState(1,version));
    public void Recover()
    {
        if(!NeedsRecovery)return;
        using var guard=LocalFiles.Lock(Root);LocalFiles.RequireStopped(Root);RecoverLocked();
    }
    void RecoverLocked(){if(NeedsRecovery)Restore(Load(File.ReadAllText(Pending).Trim()));}

    static bool Protected(string name)
    {
        string top=name.Split('/')[0].ToLowerInvariant();
        return top is "data" or "cache" or "logs" or "backups" or "mods" or "plugins" or ".larp-manager";
    }
    static bool DefaultOnly(string name)
    {
        var ext=Path.GetExtension(name).ToLowerInvariant();
        return name.Equals("game-dir.txt",StringComparison.OrdinalIgnoreCase) || ext is ".ps1" or ".cmd" or ".bat" ||
            (ext==".ini" && !name.Equals("controls.example.ini",StringComparison.OrdinalIgnoreCase)) ||
            (!name.StartsWith("bin/",StringComparison.OrdinalIgnoreCase) && !name.Equals("BUILD.txt",StringComparison.OrdinalIgnoreCase) &&
             !name.Equals("README.txt",StringComparison.OrdinalIgnoreCase) && !name.Equals("controls.example.ini",StringComparison.OrdinalIgnoreCase));
    }
    // Official 1.3.1 FULL archives include these four overrides retired in 1.4.
    // A manual install has no ownership manifest. Match both the path and the
    // original bytes, and journal each removal just like a managed upgrade.
    static IEnumerable<KeyValuePair<string,string>> RetiredShaders(string? prior, ReleaseInfo target)
    {
        if (target.Tag != "v1.4.0" || prior is not ("v1.3.1" or "v1.3.1-amd")) yield break;
        bool amd = prior == "v1.3.1-amd";
        const string dir = "bin/shader-replace/";
        const string heap = dir + "heap-2097152/";
        yield return new(dir+"136986812880cead.compute.dxil", amd
            ? "8d79f5a4ec12b5cccd40c02b539598316d1d4774ee597c8559e3edfabf445f8a"
            : "c65809a18dc9f207d1a736ee97da43c02323ee42a5159625dcbf0954b3a33a8a");
        yield return new(heap+"136986812880cead.compute.dxil", amd
            ? "e934f89b158a0fb3a1e5aa9e52b17585fad0afbbf74a57cd5dba26704e3f4a8a"
            : "61f754185a2f23a755f070fb9e4b9765cb0c95888d1c88333e461d1b1e573c16");
        yield return new(dir+"7c1419b5888b6d38.compute.dxil","c0d5cf7eb3808ba6cda2b64f5481c95a707ed3c3fdfe6252c50737e9d066a7eb");
        yield return new(heap+"7c1419b5888b6d38.compute.dxil","c04a6b9d80c31ddaabb544a4ef3ba233b846ef7a01eec99229b3d3cbecc99541");
    }
    string Target(string name)
    {
        if(Protected(name.Replace('\\','/')))throw new InvalidDataException("安装包试图修改用户数据目录。");
        var path=LocalFiles.Inside(Root,name);LocalFiles.NoLinks(path);return path;
    }
    static void CleanStaging(string stage,string directory)
    {
        string expected=Path.GetFullPath(Path.Combine(directory,"stage"));
        if(!Path.GetFullPath(stage).Equals(expected,StringComparison.OrdinalIgnoreCase)||!Guid.TryParseExact(Path.GetFileName(directory),"N",out _))return;
        try{LocalFiles.NoLinks(stage);if(Directory.Exists(stage))Directory.Delete(stage,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static void Extract(string zip,ReleaseInfo rel,string stage,CancellationToken ct)
    {
        rel.Validate();
        using var file=new FileStream(zip,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length!=rel.Bytes || !Convert.ToHexString(SHA256.HashData(file)).Equals(rel.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("完整包校验失败，安装未开始。");
        file.Position=0;
        using var archive=new ZipArchive(file,ZipArchiveMode.Read);
        if(archive.Entries.Count>40000)throw new InvalidDataException("安装包条目数量异常。");
        long expanded=0;var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var e in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string raw=e.FullName.Replace('\\','/');
            if(raw.Equals("Larp/",StringComparison.OrdinalIgnoreCase))continue;
            // Official FULL archives can include a short top-level installation note.
            if(!raw.StartsWith("Larp/",StringComparison.OrdinalIgnoreCase))
            { if(!raw.Contains('/') && !raw.Contains('\\') && Path.GetExtension(raw).Equals(".txt",StringComparison.OrdinalIgnoreCase))continue;
              throw new InvalidDataException("ZIP 目录结构与官方完整包不符："+raw); }
            var relName=raw[5..].TrimEnd('/'); var to=LocalFiles.Inside(stage,relName);
            if(!names.Add(relName))throw new InvalidDataException("ZIP 存在重名文件："+relName);
            if(((e.ExternalAttributes>>16)&0xF000)==0xA000 || (e.ExternalAttributes & (int)FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("ZIP 内含文件链接。");
            if(Protected(relName))continue;
            if(raw.EndsWith('/'))continue;
            expanded=checked(expanded+e.Length);
            if(expanded>6L*1024*1024*1024)throw new InvalidDataException("ZIP 展开大小异常。");
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var src=e.Open();using var dst=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None);src.CopyTo(dst);
            if(dst.Length!=e.Length)throw new InvalidDataException("ZIP 文件不完整："+relName);
        }
        var edition=GraphicsAdapters.Installed(stage);
        bool runtime=rel.Platform==GpuPlatform.Amd
            ? File.Exists(Path.Combine(stage,"bin","fsr","amd_fidelityfx_loader_dx12.dll")) && File.Exists(Path.Combine(stage,"bin","fsr","amd_fidelityfx_framegeneration_dx12.dll"))
            : File.Exists(Path.Combine(stage,"bin","dlss","nvngx_dlss.dll"));
        if(!string.Equals(LocalFiles.VersionAt(stage),rel.BuildTag,StringComparison.OrdinalIgnoreCase) ||
           (edition!=null && edition!=rel.Platform) || !Directory.Exists(Path.Combine(stage,"bin","shader-replace")) || !runtime)
            throw new InvalidDataException("完整包的版本、显卡平台或运行文件不匹配。");
        var hash=Regex.Match(File.ReadAllText(Path.Combine(stage,"BUILD.txt")),@"(?im)larp\.exe\s+SHA-256\s*:\s*([0-9A-F]{64})");
        if(hash.Success&&!LocalFiles.Hash(Path.Combine(stage,"bin","larp.exe")).Equals(hash.Groups[1].Value,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("larp.exe 与发布包中的构建清单不一致。");
    }
    public Task Install(string zip,ReleaseInfo release,string? game,IProgress<WorkProgress> progress,CancellationToken ct,
        bool allowPinnedSwitch=false)
        =>Task.Run(()=>InstallCore(zip,release,game,progress,ct,allowPinnedSwitch),ct);
    void InstallCore(string zip,ReleaseInfo release,string? game,IProgress<WorkProgress> progress,CancellationToken ct,
        bool allowPinnedSwitch)
    {
        using var guard=LocalFiles.Lock(Root);LocalFiles.RequireStopped(Root);RecoverLocked();
        bool existing=LocalFiles.HasInstallation(Root);
        var completeVersion=LocalFiles.VersionAt(Root);
        var prior=completeVersion??KnownVersion();
        // Only a deliberate switch to a pinned local build can cross the downgrade guard.
        // Extract still verifies the entire archive before changing any runtime files.
        if(prior!=null && ReleaseInfo.CompareVersions(release.BuildTag,prior)<0 &&
            !(allowPinnedSwitch && Releases.CanReturnToStable(prior, release)))
            throw new IOException("所选版本低于本机版本。请在「安装与恢复」中使用还原点或可用的内置版本。");
        bool switchPlatform=GraphicsAdapters.Installed(Root) is {} installed && installed!=release.Platform;
        RecordVersion(prior);
        bool separateCache=switchPlatform || release.SeparateCache(prior) || (existing && prior==null);
        bool hadCache=separateCache && CacheDirectoryExists(Path.Combine(Root,"cache"));
        var snapshot=new Snapshot {Id=Guid.NewGuid().ToString("N"),BeforeVersion=prior,AfterVersion=release.BuildTag,PriorSnapshot=LastId(),
            SaveCache=separateCache && hadCache, RestoreEmptyCache=separateCache && !hadCache};
        snapshot.HadOwnedFile=File.Exists(Owned);
        if(ReadOwned() is {} ownedFiles)snapshot.BeforeOwned=ownedFiles;
        var dir=SnapshotDir(snapshot.Id);var stage=Path.Combine(dir,"stage");LocalFiles.NoLinks(dir);Directory.CreateDirectory(stage);
        try
        {
            progress.Report(new("正在验证完整包并展开到临时目录"));Extract(zip,release,stage,ct);
            if(game!=null && LocalFiles.GameExists(game) && !File.Exists(Path.Combine(stage,"game-dir.txt")))
                File.WriteAllText(Path.Combine(stage,"game-dir.txt"),game+Environment.NewLine);
            var defaults = new List<string>();
            if (Releases.IsBundled(release))
                defaults.Add(Path.Combine(stage, "controls.example.ini"));
            // A new top-level file would shadow a player's per-title or bin controls.
            var existingKeys = LarpControls.Find(Root);
            if (existingKeys == null && !File.Exists(Path.Combine(stage, "controls.ini")))
                defaults.Add(Path.Combine(stage, "controls.ini"));
            foreach (string path in defaults)
            {
                using var template=Assembly.GetExecutingAssembly().GetManifestResourceStream("LarpManager.keyboard.ini")!;
                using var outf=File.Create(path);template.CopyTo(outf);
            }
            var incoming=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var staged=Directory.GetFiles(stage,"*",SearchOption.AllDirectories);
            int idx=0;
            foreach(var src in staged)
            {
                ct.ThrowIfCancellationRequested();var name=Path.GetRelativePath(stage,src).Replace('\\','/');incoming.Add(name);
                if (existingKeys != null && name.Equals("controls.ini",StringComparison.OrdinalIgnoreCase)) continue;
                var dest=Target(name);bool exists=File.Exists(dest);
                var sha=LocalFiles.Hash(src);
                // Keep user scripts/settings. A previously managed, unmodified vendor script can advance.
                string? prev=null;
                if(exists){prev=LocalFiles.Hash(dest);}
                bool factory=DefaultOnly(name);
                bool script=Path.GetExtension(name).ToLowerInvariant() is ".ps1" or ".cmd" or ".bat";
                bool vendorLauncher = name.Equals("larpcity-launcher.exe", StringComparison.OrdinalIgnoreCase);
                bool knownVendor = vendorLauncher && prev == "8be6081427c0368c45509507238570e8d09d72a1e2f18dfd9dd398a461a7e609";
                bool managed = (script || vendorLauncher) && prev != null &&
                    snapshot.BeforeOwned.TryGetValue(name,out var owned) && owned.Equals(prev,StringComparison.OrdinalIgnoreCase);
                bool platformHelper=switchPlatform && name.ToLowerInvariant() is ("bin/launch.ps1" or "bin/configure.ps1");
                if(!factory || !exists || managed || knownVendor || platformHelper)
                {
                    if(!factory || script || vendorLauncher)snapshot.AfterOwned[name]=sha;
                    if(!string.Equals(prev,sha,StringComparison.OrdinalIgnoreCase))snapshot.Files.Add(new(name,prev,sha));
                }
                if(++idx%20==0)progress.Report(new("正在核对本机文件并准备还原点",idx*100/staged.Length));
            }
            var retired = RetiredShaders(prior,release).Where(pair => !snapshot.BeforeOwned.ContainsKey(pair.Key));
            foreach(var old in snapshot.BeforeOwned.Concat(retired))
            {
                if(incoming.Contains(old.Key)||DefaultOnly(old.Key)||Protected(old.Key))continue;
                var dest=Target(old.Key);
                if(File.Exists(dest)&&LocalFiles.Hash(dest).Equals(old.Value,StringComparison.OrdinalIgnoreCase))
                    snapshot.Files.Add(new(old.Key,old.Value,null));
            }
            foreach(var op in snapshot.Files.Where(c=>c.Before!=null))
            {
                ct.ThrowIfCancellationRequested();
                var backup=LocalFiles.Inside(Path.Combine(dir,"before"),op.Name);
                LocalFiles.CopyAtomic(Target(op.Name),backup);
                if(!LocalFiles.Hash(backup).Equals(op.Before,StringComparison.OrdinalIgnoreCase))throw new IOException("备份期间文件发生变化，请重试。");
            }
            if(snapshot.Files.Count==0 && prior==release.BuildTag)
            {
                LocalFiles.Save(Owned,snapshot.AfterOwned);RecordVersion(release.BuildTag);
                progress.Report(new("已核对完整包，运行文件一致",100));
                CleanAfterUpdate(progress,ct);
                return;
            }
            ct.ThrowIfCancellationRequested();LocalFiles.RequireStopped(Root);
            LocalFiles.Save(Path.Combine(dir,"snapshot.json"),snapshot);
            LocalFiles.Text(Pending,snapshot.Id);
            try
            {
                if(snapshot.SaveCache)
                {
                    var live=Path.Combine(Root,"cache");var keep=Path.Combine(dir,"previous-cache");
                    LocalFiles.NoLinks(live);LocalFiles.NoLinks(keep);Directory.Move(live,keep);
                }
                int done=0;
                foreach(var op in snapshot.Files)
                {
                    ct.ThrowIfCancellationRequested();
                    var dest=Target(op.Name);
                    if(op.After==null)File.Delete(dest);else LocalFiles.CopyAtomic(LocalFiles.Inside(stage,op.Name),dest);
                    done++;
                    if(done==1||done%8==0||done==snapshot.Files.Count)
                        progress.Report(new("正在安装已验证的运行文件",done*100/Math.Max(1,snapshot.Files.Count)));
                }
                ct.ThrowIfCancellationRequested();
                if(LocalFiles.VersionAt(Root)!=release.BuildTag)throw new InvalidDataException("安装后的版本检查失败。");
                LocalFiles.Save(Owned,snapshot.AfterOwned);
                RecordVersion(release.BuildTag);
                if(!string.Equals(prior,release.BuildTag,StringComparison.OrdinalIgnoreCase))
                {
                    if(completeVersion!=null)LocalFiles.Text(Last,snapshot.Id);
                    else if(File.Exists(Last))File.Delete(Last);
                }
                File.Delete(Pending);
            }
            catch { Restore(snapshot);throw; }
            CleanAfterUpdate(progress,ct);
            progress.Report(new("安装完成",100));
        }
        finally
        {
            CleanStaging(stage,dir);
            // Staging that never acquired a journal contains only our temporary files.
            if(!File.Exists(Path.Combine(dir,"snapshot.json")) && dir.Equals(SnapshotDir(snapshot.Id),StringComparison.OrdinalIgnoreCase))
            {
                try{LocalFiles.NoLinks(dir);Directory.Delete(dir,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
    public void Rollback()
    {
        using var guard=LocalFiles.Lock(Root);LocalFiles.RequireStopped(Root);RecoverLocked();
        var info=PreviousRelease()??throw new IOException("尚无可还原的上一版。");
        if(LocalFiles.VersionAt(Root)!=info.AfterVersion)throw new IOException("组件版本已被其他程序更改，请重新检查安装。");
        VerifyBackup(info);
        if(info.SaveCache || info.RestoreEmptyCache)
        {
            CacheDirectoryExists(Path.Combine(Root,"cache"));
            var dir=SnapshotDir(info.Id);
            if(info.SaveCache && !CacheDirectoryExists(Path.Combine(dir,"previous-cache")))
            {
                // A user may have moved the old cache after a successful upgrade.
                // Journal a cold rollback before touching binaries. During recovery a
                // missing archive alone can also mean the old cache was never moved.
                info.SaveCache=false;
                info.RestoreEmptyCache=true;
                LocalFiles.Save(Path.Combine(dir,"snapshot.json"),info);
            }
        }
        LocalFiles.Text(Pending,info.Id);Restore(info);
        CleanAfterUpdate(null,CancellationToken.None);
    }
    static bool CacheDirectoryExists(string path)
    {
        LocalFiles.NoLinks(path);
        try
        {
            if(!File.GetAttributes(path).HasFlag(FileAttributes.Directory))
                throw new IOException("缓存路径被同名文件占用："+path);
            return true;
        }
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    void VerifyBackup(Snapshot s)
    {
        var before=Path.Combine(SnapshotDir(s.Id),"before");
        foreach(var op in s.Files.Where(x=>x.Before!=null))
        {
            var f=LocalFiles.Inside(before,op.Name);LocalFiles.NoLinks(f);
            if(!File.Exists(f)||!LocalFiles.Hash(f).Equals(op.Before,StringComparison.OrdinalIgnoreCase))
                throw new IOException("还原点缺少完整文件："+op.Name);
        }
    }
    void Restore(Snapshot s)
    {
        VerifyBackup(s);
        var dir=SnapshotDir(s.Id);
        foreach(var op in s.Files.AsEnumerable().Reverse())
        {
            var dest=Target(op.Name);var now=File.Exists(dest)?LocalFiles.Hash(dest):null;
            if(now==op.Before)continue;
            if(now!=null && now!=op.After)
            {
                // Preserve edits made after installation before restoring runtime files.
                if(DefaultOnly(op.Name))continue;
                LocalFiles.CopyAtomic(dest,LocalFiles.Inside(Path.Combine(dir,"later-edits"),op.Name));
            }
            if(op.Before!=null)LocalFiles.CopyAtomic(LocalFiles.Inside(Path.Combine(dir,"before"),op.Name),dest);
            else if(File.Exists(dest))File.Delete(dest);
        }
        var previousCache=Path.Combine(dir,"previous-cache");
        // A release installed before its first launch can have no cache to back up.
        // Its successor's incompatible cache still needs to be retired on rollback.
        if(s.RestoreEmptyCache || (s.SaveCache && CacheDirectoryExists(previousCache)))
        {
            var live=Path.Combine(Root,"cache");
            if(CacheDirectoryExists(live))
            {
                s.RetiredCacheId=Guid.NewGuid().ToString("N");
                var newer=Path.Combine(dir,"later-cache-"+s.RetiredCacheId);
                LocalFiles.NoLinks(newer);
                LocalFiles.Save(Path.Combine(dir,"snapshot.json"),s);
                Directory.Move(live,newer);
            }
            if(!s.RestoreEmptyCache)Directory.Move(previousCache,live);
        }
        LocalFiles.NoLinks(Owned);
        if (s.HadOwnedFile ?? (s.BeforeOwned.Count != 0)) LocalFiles.Save(Owned,s.BeforeOwned);
        else File.Delete(Owned);
        RecordVersion(s.BeforeVersion);
        if(s.PriorSnapshot!=null){SnapshotDir(s.PriorSnapshot);LocalFiles.Text(Last,s.PriorSnapshot);}
        else if(File.Exists(Last))File.Delete(Last);
        File.Delete(Pending);
    }
}
