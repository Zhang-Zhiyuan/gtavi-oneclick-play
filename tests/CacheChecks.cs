using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using LarpManager;

internal static class CacheChecks
{
    static void Check(bool test, string message)
    {
        if (!test) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }
    static void Blocked(Action action, string message)
    {
        try { action(); }
        catch (Exception e) when (e is IOException or InvalidDataException) { Check(true, message); return; }
        throw new Exception(message);
    }
    static string Put(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }
    static string Shader(string dir, char key)
    {
        byte[] bytes = new byte[80];
        "VSH1"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 36);
        "DXBC"u8.CopyTo(bytes.AsSpan(12));
        return Put(Path.Combine(dir, "shaders", "ab", new string(key, 62)), bytes);
    }
    static void MakeCache(string dir)
    {
        Shader(dir, '1');
        string driver = "blobs-windows-v1-" + new string('a', 64) + "-" + new string('b', 16) + "-plain";
        var blob = new byte[47];
        "VICBLOB1"u8.CopyTo(blob);
        BinaryPrimitives.WriteUInt64LittleEndian(blob.AsSpan(8), 15);
        Put(Path.Combine(dir, "pipelines", driver, "eb", new string('c', 30)), blob);
        var manifest = new byte[40];
        "VICMAN01"u8.CopyTo(manifest);
        Put(Path.Combine(dir, "pipelines", driver, "warm-manifest-v1.bin"), manifest);
        Put(Path.Combine(dir, "pipelines", "created-pipelines.bin"), "VICPSOS1"u8.ToArray());
        Put(Path.Combine(dir, "pipelines", "created-shaders.bin"), "VICPSHD1"u8.ToArray());
        byte[] store = new byte[48];
        "larp dstorage\0\0\0"u8.CopyTo(store);
        store[23] = 0xda;
        Put(Path.Combine(dir, "dstorage", "index.bin"), store);
        Put(Path.Combine(dir, "dstorage", "data.bin"), [..store, 42]);
        Put(Path.Combine(dir, "shaders", "ab", new string('9', 62)), "personal"u8.ToArray());
        Put(Path.Combine(dir, "mods", "note.txt"), "keep"u8.ToArray());
        Put(Path.Combine(dir, "shaders", "ab", "notes.txt"), "user notes"u8.ToArray());
    }

    static void Deploy(Installer installer, string home, string version, string cacheNote = "FULL")
    {
        string asset="larp-"+version+"-windows-FULL.zip", path=Path.Combine(home,asset);
        if (!File.Exists(path))
        {
            using var zip=ZipFile.Open(path,ZipArchiveMode.Create);
            void FileIn(string name, string contents)
            {
                using var output=zip.CreateEntry("Larp/"+name).Open();
                output.Write(Encoding.UTF8.GetBytes(contents));
            }
            FileIn("BUILD.txt","LarpCity "+version+" Windows NVIDIA\n");
            FileIn("bin/larp.exe",version);
            if (version is "v1.4.0" or "v1.4.1") FileIn("larpcity-launcher.exe",version);
            FileIn("bin/dlss/nvngx_dlss.dll","fixture");
            FileIn("bin/shader-replace/example.dxil","fixture");
        }
        var info=new ReleaseInfo(version,false,DateTimeOffset.UtcNow,asset,1,new FileInfo(path).Length,
            LocalFiles.Hash(path),cacheNote,DateTimeOffset.UtcNow);
        installer.Install(path,info,null,new Progress<WorkProgress>(),default).GetAwaiter().GetResult();
    }
    static void Junction(string path, string target)
    {
        var start = new ProcessStartInfo("powershell.exe"){UseShellExecute=false, CreateNoWindow=true};
        start.Environment["TEST_CACHE_LINK"] = path;
        start.Environment["TEST_CACHE_TARGET"] = target;
        foreach (var arg in new[]{"-NoProfile","-NonInteractive","-Command",
            "$ErrorActionPreference='Stop'; New-Item -ItemType Junction -Path $env:TEST_CACHE_LINK -Target $env:TEST_CACHE_TARGET | Out-Null"})
            start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        if (process.ExitCode != 0) throw new Exception("Could not create cache junction fixture");
    }
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern bool CreateHardLinkW(string newName, string existingName, nint security);

    static void ManualUpgrade(string home, bool amd)
    {
        string root = Path.Combine(home, amd ? "manual-amd" : "manual-nvidia");
        var installer = new Installer(root);
        string old = amd ? "v1.3.1-amd" : "v1.3.1";
        LocalFiles.Text(Path.Combine(root,"BUILD.txt"), $"LarpCity {old} Windows {(amd ? "AMD" : "NVIDIA")}");
        LocalFiles.Text(Path.Combine(root,"bin","larp.exe"),old);
        string owned = Path.Combine(root,LocalFiles.PrivateFolder,"owned.json");
        string keys = Path.Combine(root,amd ? @"data\7952987A" : "bin","controls.ini");
        LocalFiles.Text(keys,"move_up = T");
        string folder = Path.Combine(root,"bin","shader-replace");
        string edited = Path.Combine(folder,"7c1419b5888b6d38.compute.dxil");
        LocalFiles.Text(edited,"user replacement");
        var stock = new Dictionary<string,string>();
        if (Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_LEGACY_BUNDLES") is string bundles)
        {
            using var archive = ZipFile.OpenRead(Path.Combine(bundles,amd
                ? "larp-v1.3.1-amd-windows-amd-FULL.zip" : "larp-v1.3.1-windows-FULL.zip"));
            foreach (string file in new[] { "136986812880cead.compute.dxil", "heap-2097152/136986812880cead.compute.dxil",
                "heap-2097152/7c1419b5888b6d38.compute.dxil" })
            {
                string target = Path.GetFullPath(Path.Combine(folder,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                archive.GetEntry("Larp/bin/shader-replace/"+file)!.ExtractToFile(target);
                stock[target]=LocalFiles.Hash(target);
            }
        }
        Deploy(installer,home,"v1.4.0");
        Check(LarpControls.Find(root)==keys && File.ReadAllText(keys)=="move_up = T",
            $"{old} manual upgrade keeps existing fallback controls active");
        Check(File.Exists(owned) && stock.Keys.All(p=>!File.Exists(p)) && File.ReadAllText(edited)=="user replacement",
            $"{old} retires only verified obsolete shaders ({stock.Count} originals)");
        installer.Rollback();
        Check(!File.Exists(owned) && !installer.MissingRuntimeFiles() && LocalFiles.VersionAt(root)==old &&
              LarpControls.Find(root)==keys && stock.All(p=>LocalFiles.Hash(p.Key)==p.Value),
            $"{old} manual rollback restores original files without fabricating a broken manifest");
        Deploy(installer,home,"v1.4.0");
        string vendor = Path.Combine(root,"larpcity-launcher.exe");
        if (amd) LocalFiles.Text(vendor,"user copy");
        Deploy(installer,home,"v1.4.1");
        Check(File.ReadAllText(vendor)==(amd ? "user copy" : "v1.4.1"),"only the unmodified vendor launcher advances");
    }

    internal static void Run(string home)
    {
        ManualUpgrade(home,false);
        ManualUpgrade(home,true);
        var cold = new Installer(Path.Combine(home, "cold#1;install"));
        string coldCache = Path.Combine(cold.Root, "cache");
        Deploy(cold, home, "v1.0.0");
        Deploy(cold, home, "v1.1.0");
        cold.SetAutoCleanCache(false);
        MakeCache(coldCache);
        cold.Rollback();
        Check(!Directory.Exists(coldCache) && cold.ScanArchivedCache(default).Count == 7,
            "rollback isolates a newer incompatible cache even if the prior release had never run");
        string retired = Directory.EnumerateDirectories(Path.Combine(cold.Root, LocalFiles.PrivateFolder, "snapshots"),
            "later-cache-*", SearchOption.AllDirectories).Single();
        string coldConfig = Path.Combine(cold.Root, LocalFiles.Picture);
        LocalFiles.Text(coldConfig, $"pipeline_cache_dir = \"{Path.Combine(retired, "pipelines")}\" ; current path");
        Check(cold.ScanArchivedCache(default).Count == 0,
            "a quoted cache path containing # and ; stays protected across parser version changes");
        File.Delete(coldConfig);
        Check(cold.CleanScannedCache(cold.ScanArchivedCache(default), default).Count == 7 &&
              File.ReadAllText(Path.Combine(retired, "mods", "note.txt")) == "keep",
            "a retired cold-install cache obeys opt-out and only recognized files are eligible for manual cleanup");
        Deploy(cold, home, "v1.1.0", "NONE from v1.0.0");
        string shared = Shader(coldCache, '2');
        cold.Rollback();
        Check(File.Exists(shared), "a cache declared compatible stays active across a cold-install rollback");

        var missing = new Installer(Path.Combine(home,"missing-cache"));
        string active = Path.Combine(missing.Root,"cache");
        string state = Path.Combine(missing.Root,LocalFiles.PrivateFolder);
        Deploy(missing,home,"v1.0.0");
        MakeCache(active);
        Deploy(missing,home,"v1.1.0");
        missing.SetAutoCleanCache(false);
        string step = Path.Combine(state,"snapshots",File.ReadAllText(Path.Combine(state,"last.txt")).Trim());
        string archived = Path.Combine(step,"previous-cache"), externalCache = Path.Combine(home,"user-moved-cache");
        Directory.Move(archived,externalCache);
        MakeCache(active);
        string current = Shader(active,'3');
        File.WriteAllText(archived,"user file");
        Blocked(missing.Rollback, "a file occupying the old cache path blocks rollback");
        Check(!missing.NeedsRecovery && LocalFiles.VersionAt(missing.Root)=="v1.1.0" &&
              File.ReadAllText(archived)=="user file" && File.Exists(current),
            "an invalid archive leaves the runtime, active cache and journal untouched");
        File.Delete(archived);
        Junction(archived,externalCache);
        try
        {
            Blocked(missing.Rollback, "a redirected rollback cache is rejected");
            Check(!missing.NeedsRecovery && LocalFiles.VersionAt(missing.Root)=="v1.1.0" && File.Exists(current),
                "a redirected archive is rejected before replacing runtime files");
        }
        finally { Directory.Delete(archived,false); }
        missing.Rollback();
        Check(!Directory.Exists(active) && LocalFiles.VersionAt(missing.Root)=="v1.0.0" && !missing.NeedsRecovery &&
              missing.ScanArchivedCache(default).Count==8 &&
              File.Exists(Path.Combine(externalCache,"mods","note.txt")),
            "rollback after a manually moved backup isolates incompatible shaders and leaves the moved folder alone");
        File.WriteAllText(active,"other file");
        Blocked(()=>Deploy(missing,home,"v1.1.0"),"an occupied active cache path blocks a cache-breaking upgrade");
        Check(!missing.NeedsRecovery && LocalFiles.VersionAt(missing.Root)=="v1.0.0" && File.ReadAllText(active)=="other file",
            "an occupied cache path is never overwritten or moved by an upgrade");

        var root=Path.Combine(home,"install");
        var installer=new Installer(root);
        var data=Path.Combine(root,LocalFiles.PrivateFolder);
        string Last() => File.ReadAllText(Path.Combine(data,"last.txt")).Trim();
        string Snapshot(string id) => Path.Combine(data,"snapshots",id);
        string Archive(string id) => Path.Combine(Snapshot(id),"previous-cache");
        string Item(string dir,char key='1') => Path.Combine(dir,"shaders","ab",new string(key,62));
        var live=Path.Combine(root,"cache");
        Check(installer.ScanArchivedCache(default).Count==0 && !Directory.Exists(root),"preview leaves an unmanaged directory alone");
        Deploy(installer,home,"v1.0.0");
        MakeCache(live);
        Deploy(installer,home,"v1.1.0");
        var oldestId=Last();
        var old=Archive(oldestId);
        Check(File.Exists(Item(old)) && installer.ScanArchivedCache(default).Count==0,"first rollback cache is protected");
        MakeCache(live);
        installer.SetAutoCleanCache(false);
        Deploy(installer,home,"v1.2.0");
        string prevId=Last(), prev=Archive(prevId);
        MakeCache(live);
        Check(!new Installer(root).AutoCleanCache && File.Exists(Item(old)),"opt-out persists across a real update");
        var user=Put(Path.Combine(root,"data","saves","player"),"user save"u8.ToArray());
        var note=Put(Path.Combine(Snapshot(oldestId),"later-edits","token"),"keep"u8.ToArray());
        var outside=Path.Combine(home,"outside");
        var external=Shader(outside,'a');
        var junction=Path.Combine(old,"shaders","de");
        Junction(junction,Path.GetDirectoryName(external)!);
        try
        {
            var alias=Path.Combine(old,"shaders","ab",new string('8',62));
            Check(CreateHardLinkW(alias,external,0),"create hard-linked cache fixture");
            var locked=Shader(old,'2');
            using var held=new FileStream(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            var readOnly=Shader(old,'3');
            File.SetAttributes(readOnly,FileAttributes.ReadOnly);
            var plan=installer.ScanArchivedCache(default);
            Check(plan.Count==7 && plan.Bytes==280 && File.Exists(Item(old)),"read-only preview counts exact recognized files and bytes");
            var cancelled=installer.CleanScannedCache(plan,new CancellationToken(true));
            Check(cancelled.Interrupted && cancelled.Count==0 && File.Exists(Item(old)),"cancelled cleanup makes no changes");
            string indexPath=Path.Combine(old,"dstorage","index.bin");
            byte[] originalIndex=File.ReadAllBytes(indexPath), otherIndex=(byte[])originalIndex.Clone();
            otherIndex[36]^=1;
            File.WriteAllBytes(indexPath,otherIndex);
            Check(installer.ScanArchivedCache(default).Count==5,"a mismatched DirectStorage pair is kept together");
            File.WriteAllBytes(indexPath,originalIndex);
            plan=installer.ScanArchivedCache(default);
            var liveLink=Path.Combine(live,"shaders","ef");
            Junction(liveLink,Path.GetDirectoryName(external)!);
            try { Blocked(()=>installer.CleanScannedCache(plan,default),"a redirected active cache blocks cleanup"); }
            finally { Directory.Delete(liveLink,false); }
            var config=Path.Combine(root,LocalFiles.Picture);
            LocalFiles.Text(config,"[layer]\npipeline_cache_dir = "+Path.Combine(old,"pipelines"));
            Check(installer.ScanArchivedCache(default).Count==0,"a configured active pipeline location is protected");
            string relative=Path.GetRelativePath(root,Path.Combine(old,"pipelines"));
            LocalFiles.Text(config,$"[layer]\npipeline_cache_dir = default\n[picture]\npipeline_cache_dir = \" {relative} \" ; active\nPIPELINE_CACHE_DIR = default");
            Check(installer.ScanArchivedCache(default).Count==0 && installer.CleanScannedCache(plan,default).Count==0,
                "a quoted active path in another section overrides an earlier default even after a manual preview");
            File.Delete(config);
            string? previousOverride=Environment.GetEnvironmentVariable("LARP_PIPELINE_CACHE_DIR");
            try
            {
                Environment.SetEnvironmentVariable("LARP_PIPELINE_CACHE_DIR",$"\"{relative}\"");
                Check(installer.ScanArchivedCache(default).Count==0,"a quoted pipeline environment override protects a live archive");
            }
            finally { Environment.SetEnvironmentVariable("LARP_PIPELINE_CACHE_DIR",previousOverride); }
            var pending=Path.Combine(data,"pending.txt");
            LocalFiles.Text(pending,prevId);
            try { Blocked(()=>installer.CleanScannedCache(plan,default),"pending transaction prevents cleanup"); }
            finally { File.Delete(pending); }
            LocalFiles.Text(Path.Combine(data,"last.txt"),oldestId);
            try { Blocked(()=>installer.CleanScannedCache(plan,default),"an inconsistent version chain fails before removal"); }
            finally { LocalFiles.Text(Path.Combine(data,"last.txt"),prevId); }
            using (LocalFiles.Lock(root))
                Blocked(()=>installer.CleanScannedCache(plan,default),"the install lock excludes simultaneous cleanup");
            var shadow=Directory.CreateDirectory(Path.Combine(root,".larp-manager-high-fps")).FullName;
            var dummy=Path.Combine(shadow,"larp.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory,"ping.exe"),dummy);
            using (var game=Process.Start(new ProcessStartInfo(dummy,"-n 60 127.0.0.1"){UseShellExecute=false,CreateNoWindow=true})!)
            {
                try { Blocked(()=>installer.CleanScannedCache(plan,default),"a running companion engine prevents deletion"); }
                finally { if(!game.HasExited) game.Kill(); game.WaitForExit(); }
            }
            var changed=Item(old);
            File.SetLastWriteTimeUtc(changed,DateTime.UtcNow.AddMinutes(-4));
            var added=Shader(old,'4');
            var cleaned=installer.CleanScannedCache(plan,default);
            Check(cleaned.Count==6 && File.Exists(changed) && File.Exists(added),"manual cleanup skips files changed or added since preview");
            Check(File.Exists(alias) && File.Exists(external) && File.Exists(locked) && File.Exists(readOnly) &&
                  File.Exists(Item(old,'9')) && File.Exists(Path.Combine(old,"mods","note.txt")) &&
                  File.Exists(user) && File.Exists(note) && File.Exists(Item(prev)) && File.Exists(Item(live)),
                  "links, locked and unknown files, saves, current and fallback caches survive");
            held.Dispose();
            installer.SetAutoCleanCache(true);
            var blobs = Directory.GetDirectories(Path.Combine(old,"pipelines"),"blobs-windows-*").Single();
            var v2 = Put(Path.Combine(blobs,"warm-manifest-v2.bin"), [.."VICMAN02"u8, ..new byte[40]]);
            var wrong = Put(Path.Combine(blobs,"warm-manifest-v1.bin"),File.ReadAllBytes(v2));
            Check(installer.ScanArchivedCache(default).Selection is {} planV2 && planV2.ContainsKey(v2) && !planV2.ContainsKey(wrong),
                "1.4 warm manifest requires the matching filename, header and archived driver directory");
            string bad=Put(Path.Combine(home,"incomplete.zip"),"bad package"u8.ToArray());
            var rejected=new ReleaseInfo("v1.3.0",false,DateTimeOffset.UtcNow,"larp-v1.3.0-windows-FULL.zip",
                1,11,new string('0',64),"FULL",DateTimeOffset.UtcNow);
            Blocked(()=>installer.Install(bad,rejected,null,new Progress<WorkProgress>(),default).GetAwaiter().GetResult(),
                "an invalid update is rejected");
            Check(File.Exists(added) && LocalFiles.VersionAt(root)=="v1.2.0","failed update never runs maintenance");
            Deploy(installer,home,"v1.2.0");
            Check(!File.Exists(v2) && File.Exists(wrong),"only matching 1.4 warm manifests are removed");
            Check(installer.CleanupMessage?.Contains("已清理")==true && !File.Exists(added) && !File.Exists(locked) &&
                  File.Exists(readOnly) && File.Exists(Item(prev)) && File.Exists(Item(live)),
                  "a successful repair retries deferred files and leaves both retained generations");
            Deploy(installer,home,"v1.3.0");
            Check(!File.Exists(Item(prev)) && File.Exists(Item(Archive(Last()))),"a committed update rotates the single protected fallback");
            MakeCache(live);
            var rollback=Last();
            string protectedAgain=Shader(prev,'f');
            var stale=installer.ScanArchivedCache(default);
            installer.Rollback();
            installer.CleanScannedCache(stale,default);
            Check(File.Exists(protectedAgain),"a rollback cache promoted after preview is protected at deletion time");
            string parked=Directory.EnumerateDirectories(Snapshot(rollback),"later-cache-*").Single();
            Check(File.Exists(Item(live)) && !File.Exists(Item(parked)) && File.Exists(Path.Combine(parked,"mods","note.txt")) &&
                  LocalFiles.VersionAt(root)=="v1.2.0","rollback restores the warm cache and cleans only the registered retired cache");
            // Simulate interruption after moving previous-cache back, before removing pending.txt.
            LocalFiles.Text(pending,rollback);
            installer.Recover();
            Check(!installer.NeedsRecovery && File.Exists(Item(live)) && Last()==prevId &&
                  Directory.EnumerateDirectories(Snapshot(rollback),"later-cache-*").Single()==parked,
                "recovery leaves an already-restored warm cache in place without retiring it twice");
            var fake=Path.Combine(Snapshot(rollback),"later-cache-"+Guid.NewGuid().ToString("N"));
            var hidden=Shader(fake,'7');
            Deploy(installer,home,"v1.2.0");
            Check(File.Exists(hidden),"an unregistered look-alike parked cache is untouched");
            installer.Rollback();
            Check(LocalFiles.VersionAt(root)=="v1.1.0" && File.Exists(Path.Combine(live,"mods","note.txt")) && File.Exists(user),
                "a deeper rollback still restores runtime and custom files after cache eviction");
        }
        finally { Directory.Delete(junction,false); }
    }
}
