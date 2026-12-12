using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LarpManager;

internal static class Program
{
    static readonly CancellationToken Token = CancellationToken.None;
    static int passed;
    static void Check(bool test, string name)
    {
        if (!test) throw new Exception("Failed: " + name);
        Console.WriteLine("PASS " + name);
        passed++;
    }
    static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or OperationCanceledException)
        { Check(true, name); return; }
        throw new Exception("Unexpected success: " + name);
    }
    static string Install(string home, string dir)
    {
        string root = Path.Combine(home, dir);
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        File.WriteAllText(Path.Combine(root, "bin", "larp.exe"), "test marker");
        File.WriteAllText(Path.Combine(root, "BUILD.txt"), "LarpCity v1.2.4");
        return root;
    }
    static string Version(string root, string name, int n) =>
        Path.Combine(NativeSaves.Profile(root), NativeSaves.FolderName(name), "v" + n);
    static void Slot(string root, string name, int n, string data)
    {
        string dir = Version(root, name, n);
        Directory.CreateDirectory(dir);
        using var stream = File.Create(Path.Combine(dir, "manifest"));
        using var writer = new BinaryWriter(stream);
        foreach (var s in new[] { name, name + " display", "progress" })
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            writer.Write(bytes.Length); writer.Write(bytes);
        }
        File.WriteAllText(Path.Combine(dir, "0"), data);
    }
    static SaveSlot Get(string root, string name) => SaveManager.Read(root).Slots.Single(s => s.Name == name);
    static string Digest(SaveSlot slot) => Convert.ToHexString(SHA256.HashData(slot.Manifest)) +
        string.Join("", slot.Files.Select(LocalFiles.Hash));
    static string? Import(string root, PreparedSaves source, params string[] selected) =>
        SaveManager.Import(root, source, selected, SaveManager.Read(root), Token);
    static void EditZip(string src, string dst, Action<ZipArchive> edit)
    {
        File.Copy(src, dst);
        using var zip = ZipFile.Open(dst, ZipArchiveMode.Update);
        edit(zip);
    }

    static void Packages(string home, string source, string target)
    {
        Slot(source, "SideSlot", 1, "package progress");
        var incomplete = Version(source, "SideSlot", 4);
        Directory.CreateDirectory(incomplete);
        File.Copy(Path.Combine(Version(source, "SideSlot", 1), "manifest"), Path.Combine(incomplete, "manifest"));
        string legacy = Path.Combine(NativeSaves.Profile(source), "Older%2ESlot");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "pro%67ress"), "legacy progress");
        GameTextLanguage.Apply(source, "en");
        Check(Get(source, "SideSlot").Highest == 4 && Get(source, "SideSlot").Files[0].Contains(@"v1\0"), "latest complete version");
        var sourceSlots = SaveManager.Read(source);
        Check(sourceSlots.Slots.Count == 3 && sourceSlots.Issues.Count == 0, "legacy and current inventory");
        var full = Path.Combine(home, "full.zip");
        var single = Path.Combine(home, "single.zip");
        SaveManager.Export(source, null, full, Token);
        SaveManager.Export(source, "SideSlot", single, Token);
        using var package = new PreparedSaves(full, false, Token);
        using var story = new PreparedSaves(single, false, Token);
        Check(package.Slots.All(s => Digest(s) == Digest(Get(source, s.Name))) && story.Slots.Count == 1, "lossless single and full export");
        var expected = Get(source, "SideSlot").TimeText;
        Check(package.Slots.Single(s => s.Name == "SideSlot").TimeText == expected, "native save time retained");

        var targetSlot = Version(target, "SideSlot", 6);
        Slot(target, "SideSlot", 3, "previous progress");
        Directory.CreateDirectory(targetSlot);
        Slot(target, "Unaffected", 1, "keep this slot");
        GameTextLanguage.Apply(target, "zh-hans");
        var language = Get(target, "SettingsProfileSettings");
        var old = Digest(Get(target, "SideSlot"));
        var other = Digest(Get(target, "Unaffected"));
        string? backup = Import(target, package, "SideSlot");
        Check(backup != null && File.Exists(backup) && Get(target, "SideSlot").Highest == 7, "collision backup and next free generation");
        Check(Digest(Get(target, "SideSlot")) == Digest(Get(source, "SideSlot")) && Digest(Get(target, "Unaffected")) == other &&
            Digest(Get(target, language.Name)) == Digest(language) && GameTextLanguage.Read(target) == "zh-hans", "selective restore preserves unrelated saves and language");
        using var original = new PreparedSaves(backup!, false, Token);
        Import(target, original, "SideSlot");
        Check(Digest(Get(target, "SideSlot")) == old, "automatic backup restores original bytes");

        string fresh = Install(home, "fresh");
        Check(SaveManager.Read(fresh).Slots.Count == 0, "empty installation");
        Check(Import(fresh, package, package.Slots.Select(s => s.Name).ToArray()) == null &&
            package.Slots.All(s => Digest(Get(fresh, s.Name)) == Digest(s)) && GameTextLanguage.Read(fresh) == "en", "full restore into first-run profile");
        var preview = SaveManager.Read(fresh);
        Slot(fresh, "SideSlot", 8, "saved after preview");
        Reject(() => SaveManager.Import(fresh, story, ["SideSlot"], preview, Token), "stale overwrite preview rejected");
        string previousHash = LocalFiles.Hash(full);
        Reject(() => SaveManager.Export(source, null, full, new CancellationToken(true)), "cancelled export");
        Check(LocalFiles.Hash(full) == previousHash, "previous export retained");
        var before = Get(target, "SideSlot").Stamp;
        Reject(() => SaveManager.Import(target, package, ["SideSlot"], SaveManager.Read(target), new CancellationToken(true)), "cancelled import");
        Check(Get(target, "SideSlot").Stamp == before, "cancel leaves target intact");
        using (LocalFiles.Lock(source))
            Reject(() => SaveManager.Export(source, null, full, Token), "concurrent manager rejected");
        Reject(() => SaveManager.Export(source, null, Path.Combine(NativeSaves.Profile(source), "bad.zip"), Token), "live save directory excluded from export destinations");

        string extra = Path.Combine(home, "extra.zip"), bad = Path.Combine(home, "bad.zip"), foreign = Path.Combine(home, "foreign.zip");
        EditZip(single, extra, z => z.CreateEntry("unlisted.txt"));
        EditZip(single, bad, z =>
        {
            var e = z.GetEntry("slots/0/0")!;
            using var stream = e.Open(); stream.WriteByte(0);
        });
        EditZip(single, foreign, z =>
        {
            var e = z.GetEntry("gtavi-saves.json")!;
            string json;
            using (var reader = new StreamReader(e.Open())) json = reader.ReadToEnd();
            e.Delete();
            using var w = new StreamWriter(z.CreateEntry("gtavi-saves.json").Open());
            w.Write(json.Replace(NativeSaves.TitleId, "12345678", StringComparison.Ordinal));
        });
        foreach (var path in new[] { extra, bad, foreign })
            Reject(() => { using var ignored = new PreparedSaves(path, false, Token); }, "invalid archive " + Path.GetFileName(path));
        Check(Get(target, "SideSlot").Stamp == before, "invalid packages leave target intact");
        using var native = new PreparedSaves(Path.Combine(source, "data", NativeSaves.TitleId, "saves"), true, Token);
        Check(native.Slots.Count == 3, "native saves directory import with legacy layout");
        var version = Path.GetDirectoryName(language.Files[0])!;
        using var nativeVersion = new PreparedSaves(version, true, Token);
        Check(nativeVersion.Slots.Count == 1 && nativeVersion.Slots[0].Name == language.Name, "single native revision import");
        byte[] damaged = File.ReadAllBytes(Get(target, language.Name).Files[0]);
        damaged[^1] ^= 1;
        File.WriteAllBytes(Get(target, language.Name).Files[0], damaged);
        Reject(() => { using var ignored = new PreparedSaves(version, true, Token); }, "native game checksum checked");
        Check(Import(target, package, language.Name) != null && GameTextLanguage.Read(target) == "en", "healthy backup can replace damaged game data");
    }

    static void Recovery(string root)
    {
        string work = Path.Combine(root, LocalFiles.PrivateFolder, "save-import");
        string ready = Path.Combine(work, "ready"), before = Path.Combine(work, "before"), profile = NativeSaves.Profile(root);
        string digest = Digest(Get(root, "SideSlot"));
        Directory.CreateDirectory(ready);
        Directory.Move(profile, before);
        Check(Digest(Get(root, "SideSlot")) == digest && !Directory.Exists(work), "crash between renames restores original profile");
        Directory.CreateDirectory(ready);
        Directory.Move(profile, before);
        Directory.Move(ready, profile);
        Slot(root, "Committed", 1, "new profile");
        Check(SaveManager.Read(root).Slots.Single().Name == "Committed" && !Directory.Exists(work), "crash after commit retains imported profile");
        string engine = Path.Combine(root, "bin", "larp.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), engine, true);
        StartingProcess.BeforeUserCode(engine, () => Reject(() => LocalFiles.RequireStopped(root), "starting LARP protects saves before its module list is ready"));
        using var process = Process.Start(new ProcessStartInfo(engine, "-n 12 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        try { Reject(() => SaveManager.Export(root, null, Path.Combine(Path.GetDirectoryName(root)!, "busy.zip"), Token), "running game guard"); }
        finally { if (!process.HasExited) process.Kill(); process.WaitForExit(); }
    }

    static void NativeRoundTrip(string readOnlyRoot, string home)
    {
        var live = NativeSaves.Scan(NativeSaves.Profile(readOnlyRoot));
        Check(live is { Slots.Count: > 0, Issues.Count: 0 }, "installed profile readable");
        string copy = Install(home, "native-copy"), restored = Install(home, "native-restored");
        foreach (var s in live.Slots) SavePackage.CopyVersion(s, Version(copy, s.Name, 1), Token);
        string zip = Path.Combine(home, "native.zip");
        SaveManager.Export(copy, null, zip, Token);
        using var pack = new PreparedSaves(zip, false, Token);
        Import(restored, pack, pack.Slots.Select(s => s.Name).ToArray());
        Check(live.Slots.All(s => Digest(s) == Digest(Get(restored, s.Name)) && s.Label == Get(restored, s.Name).Label &&
            s.ModifiedUtc == Get(restored, s.Name).ModifiedUtc), "actual saves preserve native bytes, names and times");
        var story = live.Slots.FirstOrDefault(s => s.Kind == "剧情存档");
        if (story != null)
        {
            using var native = new PreparedSaves(Path.Combine(NativeSaves.Profile(copy), NativeSaves.FolderName(story.Name)), true, Token);
            Check(native.Slots.Count == 1 && Digest(native.Slots[0]) == Digest(story), "actual native story folder");
        }
    }
    static IEnumerable<CheckBox> CheckBoxes(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is CheckBox box) yield return box;
            else foreach (var nested in CheckBoxes(child)) yield return nested;
        }
    }
    static void RenderPending()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(() => frame.Continue = false, DispatcherPriority.Background);
        Dispatcher.PushFrame(frame);
    }
    static void Ui(string root, string home)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var win = new MainWindow(new Preferences { InstallRoot = root }, new Releases(), false, home) { ShowActivated = false, ShowInTaskbar = false };
        win.Show();
        ((TabControl)win.FindName("Tabs")).SelectedItem = win.FindName("SavesTab");
        var list = (DataGrid)win.FindName("SaveList");
        var frame = new DispatcherFrame();
        var elapsed = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => { if (list.Items.Count != 0 || elapsed.Elapsed.TotalSeconds >= 8) frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
        Check(list.Items.Count == 3 && ((Button)win.FindName("ExportSlotButton")).IsEnabled &&
            ((Button)win.FindName("ImportZipButton")).IsEnabled, "launcher save tab and actions");
        var inventory = SaveManager.Read(root);
        var preview = new SaveImportWindow(inventory.Slots, inventory) { Owner = win, ShowActivated = false, ShowInTaskbar = false };
        preview.Show(); preview.UpdateLayout();
        var choices = (ItemsControl)preview.FindName("Choices");
        var rows = choices.Items.Cast<ImportChoice>().ToArray();
        var boxes = CheckBoxes(choices).ToArray();
        var confirm = (Button)preview.FindName("Confirm");
        foreach (var box in boxes) box.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        RenderPending();
        Check(boxes.Length == rows.Length && preview.SelectedNames.Count == 0 && !confirm.IsEnabled, "preview prevents empty import");
        boxes[0].SetCurrentValue(CheckBox.IsCheckedProperty, true);
        RenderPending();
        Check(preview.SelectedNames.SequenceEqual([rows[0].Name]) && confirm.IsEnabled &&
            rows.All(r => r.Details.Contains("将替换")), "import preview checkboxes and conflict labels");
        preview.Close(); win.Close(); app.Shutdown();
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--wait-for-eof"]) { Console.ReadLine(); return; }
        if (args is ["--run-game", ..])
        {
            Environment.ExitCode = Game.RunWorker(args);
            return;
        }
        if (args is ["--cache-preview", var installRoot])
        {
            var result = new Installer(installRoot).ScanArchivedCache(Token);
            Console.WriteLine($"Read-only preview: {result.Count} files, {result.Bytes} bytes ({result.Size})");
            return;
        }
        string home = Directory.CreateTempSubdirectory("gtavi-save-checks-").FullName;
        try
        {
            if(args is ["--updates"]){UpdateChecks.Run(home);return;}
            if(args is ["--vodka"]){VodkaChecks.Run(home);return;}
            if(args is ["--shared-saves"]){SharedSaveChecks.Run(home);return;}
            if(args is ["--updates-live"]){UpdateChecks.Live(home).GetAwaiter().GetResult();return;}
            if(args is ["--runtimes"]){RuntimeChecks.Run(home);return;}
            if(args is ["--trainer-settings"]){RuntimeChecks.TrainerSettingsChecks(home);return;}
            if(args is ["--trainer-spawns"]){TrainerSpawnChecks.Run(home);return;}
            if(args is ["--settings"]){LauncherSettingsChecks.Run(home);return;}
            if(args is ["--startup"]){StartupChecks.Run(home);return;}
            if(args is ["--cache"]){CacheChecks.Run(home);return;}
            string source = Install(home, "source"), target = Install(home, "target");
            Packages(home, source, target);
            Recovery(target);
            if (args is ["--native", var root]) NativeRoundTrip(root, home);
            Ui(source, home);
            Console.WriteLine($"{passed} checks passed");
        }
        finally { SaveManager.RemoveTree(home); }
    }
}
