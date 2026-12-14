using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using LarpManager;

internal static class SharedSaveChecks
{
    static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        Console.WriteLine("PASS "+message);
    }
    static void Reject(Action action, string message)
    {
        try { action(); } catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException)
        { Check(true,message); return; }
        throw new Exception("Unexpected success: "+message);
    }
    static void Slot(string profile, string name, string content, int version, DateTime time)
    {
        var folder=Path.Combine(profile,NativeSaves.FolderName(name),"v"+version);
        Directory.CreateDirectory(folder);
        using(var writer=new BinaryWriter(File.Create(Path.Combine(folder,"manifest"))))
            foreach (string field in new[]{name,name,"data"}) { var bytes=Encoding.UTF8.GetBytes(field); writer.Write(bytes.Length);writer.Write(bytes); }
        File.WriteAllText(Path.Combine(folder,"0"),content);
        File.SetLastWriteTimeUtc(Path.Combine(folder,"manifest"),time);
    }
    static string Read(string canonical, string name) =>
        File.ReadAllText(SaveManager.Read(canonical).Slots.Single(s=>s.Name==name).Files[0]);
    static void LegacyLanguage(string home, SaveSlot original)
    {
        string root = Path.Combine(home, "legacy language");
        string folder = Directory.CreateDirectory(Path.Combine(NativeSaves.Profile(root), original.Name)).FullName;
        string data = Path.Combine(folder, "Save%20Game%20Data");
        File.Copy(original.Files[0], data);
        File.WriteAllText(Path.Combine(folder, "Other%20Settings"), "preserve");
        Reject(() => GameTextLanguage.Apply(root, "zh-hans"), "incomplete legacy language settings cannot be silently replaced");
        File.Copy(original.Files[1], Path.Combine(folder, "Save%20Game%20Header"));
        Check(GameTextLanguage.Read(root) == "en", "language picker reads the existing legacy game preference");
        GameTextLanguage.Apply(root, "zh-hant");
        var updated = SaveManager.Read(root).Slots.Single();
        Check(GameTextLanguage.Read(root) == "zh-hant" && updated.Files.Length == 3 &&
            File.ReadAllText(updated.Files[0]) == "preserve" && LocalFiles.Hash(data) == LocalFiles.Hash(original.Files[0]),
            "changing a legacy language preserves sibling settings and the original files");
        string backup = Directory.EnumerateDirectories(Path.Combine(root,"backups"),"game-language-*").Single();
        using var package = new PreparedSaves(Path.Combine(backup,"v1"), true, default);
        Check(LocalFiles.Hash(package.Slots.Single().Files[1]) == LocalFiles.Hash(data),
            "legacy language backup is importable through the native revision picker");
    }
    internal static void Run(string home)
    {
        string root=Path.Combine(home,"Larp 中文 & [test]"), v=Path.Combine(home,"VODKA (1)"), game=Path.Combine(home,"game");
        var runtime=new VodkaRuntime(v,new Releases(home).Feed);
        string canonical=NativeSaves.Profile(root), link=NativeSaves.Profile(v);
        void Connect(string? dest=null) => SharedSaves.Connect(dest??root,runtime,game,default);
        Connect();
        Check(!Directory.Exists(root) && !Directory.Exists(v),"uninstalled optional engine leaves normal LARP and empty paths alone");
        LocalFiles.Text(Path.Combine(v,".oneclick-vodka"),"GTAVI-OneClick-Play/VODKA/1");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var time=new DateTime(2026,1,2,4,0,0,DateTimeKind.Utc);
        // No LARP binary installed: VODKA can be used first, then the LARP package can be installed over this root.
        Connect();
        try
        {
            Check(new DirectoryInfo(link).LinkTarget==canonical && SharedSaves.HasStore(root),"VODKA-only installation creates a real junction without elevation");
            LocalFiles.ValidateInstallRoot(root);
            Slot(link,"FromVodka","v",1,time);
            Slot(canonical,"FromLarp","l",1,time);
            Check(Read(root,"FromVodka")=="v" && File.Exists(Path.Combine(link,NativeSaves.FolderName("FromLarp"),"v1","0")),"writes from each engine are immediately visible at the other native path");
            var point = SavePoints.Create(root, default).Point!;
            using (var both = SavePoints.Open(root, point, default))
            {
                Check(both.Slots.Count == 2 && !SavePoints.Create(root, default).Created,
                    "VODKA-only installation backs up both sides through the shared profile once");
                File.Delete(Path.Combine(link, NativeSaves.FolderName("FromLarp"), "v1", "0"));
                Connect();
                SaveManager.Import(root, both, ["FromLarp"], SaveManager.Preview(root, default), default);
                Check(new DirectoryInfo(link).LinkTarget == canonical && Read(root, "FromLarp") == "l" &&
                    File.ReadAllText(Path.Combine(link, NativeSaves.FolderName("FromLarp"), "v2", "0")) == "l" &&
                    !SavePoints.Create(root, default).Created,
                    "repair from a shared backup immediately reaches both engines without recreating the junction");
            }
            string settings=Path.Combine(v,LocalFiles.Picture), binding=Path.Combine(runtime.Data,"bindings.ini"), cache=Path.Combine(runtime.Cache,"keep");
            foreach(string separate in new[]{settings,binding,cache})LocalFiles.Text(separate,"private");
            string zip=Path.Combine(home,"original.zip");SaveManager.Export(root,"FromVodka",zip,default);
            using(var source=new PreparedSaves(zip,false,default))
            {
                Slot(link,"FromVodka","updated",2,time.AddHours(2));
                SaveManager.Import(root,source,["FromVodka"],SaveManager.Read(root),default);
                Check(File.ReadAllText(Path.Combine(link,NativeSaves.FolderName("FromVodka"),"v3","0"))=="v",
                    "a transactional import through the manager remains visible through the same junction");
            }
            Directory.Delete(link,false);
            GameTextLanguage.Apply(root,"en");
            var settingsSlot = SaveManager.Read(root).Slots.Single(s => s.Name == "SettingsProfileSettings");
            LegacyLanguage(home, settingsSlot);
            foreach (string folderName in new[] { "v2", "备份~上周" })
            {
                string backupRoot = Path.Combine(home, folderName);
                SavePackage.CopyVersion(settingsSlot, Path.Combine(NativeSaves.Profile(backupRoot),
                    NativeSaves.FolderName(settingsSlot.Name), "v1"), default);
                using var backup = new PreparedSaves(backupRoot, true, default);
                Check(backup.Slots.Single().Name == settingsSlot.Name,
                    $"native backup structure takes priority over ambiguous folder name {folderName}");
            }
            SavePackage.CopyVersion(settingsSlot, Path.Combine(link,NativeSaves.FolderName(settingsSlot.Name),"v1"),default);
            var broken = File.ReadAllBytes(settingsSlot.Files[0]);
            broken[^1] ^= 1;
            File.WriteAllBytes(settingsSlot.Files[0],broken);
            Slot(link,"FromVodka","new VODKA",1,time.AddDays(1));
            Slot(link,"FromLarp","older VODKA",1,time.AddDays(-1));
            Slot(link,"NewSlot","both",1,time);
            Slot(canonical,"Tie","larp",1,time);Slot(link,"Tie","vodka",1,time);
            Slot(canonical,"Same","identical",2,time);Slot(link,"Same","identical",9,time.AddDays(3));
            LocalFiles.Text(Path.Combine(link,"extra.personal"),"custom");
            Reject(()=>SharedSaves.Connect(root,runtime,game,new CancellationToken(true)),"cancelling before migration preserves independent progress");
            Check(new DirectoryInfo(link).LinkTarget==null && Read(root,"Tie")=="larp" && Read(v,"Tie")=="vodka","both original slots survive cancellation");
            Connect();
            Check(GameTextLanguage.Read(root) == "en" && File.ReadAllBytes(settingsSlot.Files[0]).SequenceEqual(broken),
                "an intact save wins a timestamp tie with a damaged local copy while retaining the original revision");
            Check(Read(root,"NewSlot")=="both" && Read(root,"FromVodka")=="new VODKA" && Read(root,"FromLarp")=="l" && Read(root,"Tie")=="larp",
                "first migration merges independent slots, checks game time and consistently resolves ties");
            Check(SaveManager.Read(root).Slots.Single(s=>s.Name=="Same").Highest==2,"identical content across different save revisions is reused");
            string backups=SaveManager.BackupFolder(root);
            string previous = Directory.GetFiles(backups,"共享前-LarpCity-*.zip").Single();
            using (var restorable = new PreparedSaves(previous, false, default))
                Check(restorable.Slots.Single().Name == "FromVodka" && File.ReadAllText(restorable.Slots[0].Files[0]) == "v",
                    "a damaged slot cannot prevent restoring healthy slots backed up in the same migration");
            string damaged = Directory.GetFiles(backups,"校验失败的原件-*.zip").Single();
            using (var archive = ZipFile.OpenRead(damaged))
            using (var input = archive.GetEntry("slots/0/0")!.Open())
            using (var original = new MemoryStream())
            {
                input.CopyTo(original);
                Check(original.ToArray().SequenceEqual(broken) && SaveManager.BackupMessage(previous).Contains("另存"),
                    "the separate damaged archive preserves the original bytes and the import message reports it");
            }
            var archived=Directory.GetFiles(Path.Combine(v,"backups","shared-saves"),"extra.personal",SearchOption.AllDirectories).Single();
            Check(File.ReadAllText(archived)=="custom" && Directory.GetFiles(backups,"*.zip").Length>=3,"old native folders and both directions of conflicting saves remain recoverable");
            int count=Directory.GetFiles(backups,"*.zip").Length;
            Connect();
            Check(Directory.GetFiles(backups,"*.zip").Length==count && new[]{settings,binding,cache}.All(p=>File.ReadAllText(p)=="private"),
                "repeated connection does not duplicate progress, backups, picture settings, keys or shaders");
            string transaction=Path.Combine(root,LocalFiles.PrivateFolder,"save-import");
            Directory.CreateDirectory(Path.Combine(transaction,"ready"));
            Directory.Move(canonical,Path.Combine(transaction,"before"));
            Connect();
            Check(!Directory.Exists(transaction) && Read(root,"NewSlot")=="both" && Directory.Exists(link),"a shared profile recovers an interrupted native import before reconnecting");
            string renamed=Path.Combine(home,"new LARP");
            Directory.CreateDirectory(Path.Combine(transaction,"ready"));
            Directory.Move(canonical,Path.Combine(transaction,"before"));
            Connect(renamed);
            Check(!Directory.Exists(transaction) && Directory.Exists(canonical),
                "moving shared progress recovers the interrupted import at the previous LARP location");
            Check(Read(renamed,"FromVodka")=="new VODKA" && Read(root,"FromVodka")=="new VODKA" && new DirectoryInfo(link).LinkTarget==NativeSaves.Profile(renamed),
                "changing the selected LARP folder carries shared progress and retains the old physical profile");
            Slot(link,"Latest","last synced save",1,time);
            Directory.Delete(link,false);
            Connect();
            Check(Read(root,"Latest")=="last synced save" && new DirectoryInfo(link).LinkTarget==canonical,
                "a lost junction cannot strand progress in the previous LARP location");
            Directory.Delete(link,false);
            string offline = Path.Combine(home, "offline profile");
            Directory.Move(canonical,offline);
            Reject(() => Connect(), "missing junction and offline original cannot silently become a fresh profile");
            Check(!Directory.Exists(canonical) && !Directory.Exists(link), "unavailable profile is not recreated");
            Directory.Move(offline,canonical);
            Slot(canonical,"OnlyLarp","older path",1,time);
            Slot(link,"OnlyVodka","standalone",1,time);
            Connect(renamed);
            Check(Read(renamed,"OnlyLarp")=="older path" && Read(renamed,"OnlyVodka")=="standalone",
                "a restored physical VODKA directory and the prior shared location both contribute their saves");
            Connect();
            var id=Guid.NewGuid().ToString("N");
            // Simulate loss of power after moving the original folder but before publishing the staged junction.
            Directory.Delete(link,false);
            Slot(link,"Interrupted","saved",1,time);
            var moved=Path.Combine(v,"backups","shared-saves",id,Path.GetFileName(link));
            Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            LocalFiles.Save(Path.Combine(v,".oneclick-save-change.json"),new {Root=root,Id=id,PreviousRoot=(string?)null});
            DirectoryJunction.Create(Path.Combine(v,".oneclick-save-"+id),canonical);
            Directory.Move(link,moved);
            Connect();
            Check(Read(root,"Interrupted")=="saved" && !File.Exists(Path.Combine(v,".oneclick-save-change.json")),"an interrupted junction swap restores the original and completes on retry");
            string exe=Path.Combine(v,"builds",Guid.NewGuid().ToString("N"),"vodka.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);File.Copy(Path.Combine(Environment.SystemDirectory,"cmd.exe"),exe);
            StartingProcess.BeforeUserCode(exe, () =>
            {
                Reject(() => runtime.RequireStopped(), "starting VODKA protects its build before its module list is ready");
                Reject(() => LocalFiles.RequireStopped(root), "starting VODKA already owns the shared save profile");
            });
            using(var process=Process.Start(new ProcessStartInfo(exe,"/D /Q"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true})!)
            {
                try
                {
                    Reject(()=>LocalFiles.RequireStopped(root),"a live VODKA excludes another engine using the same profile");
                    Reject(()=>SaveManager.Export(root,null,Path.Combine(home,"busy.zip"),default),"shared export and import guard includes VODKA after launcher exit");
                    Connect();Check(SaveManager.Read(root).Slots.Count>0,"reading connected slots is allowed while the engine runs");
                }
                finally {process.StandardInput.Close();if(!process.WaitForExit(3000))process.Kill();}
            }
            Directory.Delete(link,false);
            var foreign=Directory.CreateDirectory(Path.Combine(home,"foreign")).FullName;
            LocalFiles.Text(Path.Combine(foreign,"untouched"),"user");DirectoryJunction.Create(link,foreign);
            Reject(()=>Connect(),"unregistered redirected profile is rejected");
            Check(File.ReadAllText(Path.Combine(foreign,"untouched"))=="user" && new DirectoryInfo(link).LinkTarget==foreign,"unrelated target preserved");
            Directory.Delete(link,false);
            Slot(link,"BadSlot","x",1,time);
            File.Delete(Path.Combine(link,NativeSaves.FolderName("BadSlot"),"v1","0"));
            Reject(()=>Connect(),"incomplete old slot aborts migration");
            Check(new DirectoryInfo(link).LinkTarget==null && Read(root,"FromVodka")=="new VODKA","failed migration leaves both original locations available");
        }
        finally { if (new DirectoryInfo(link).LinkTarget!=null) Directory.Delete(link,false); }
    }
}
