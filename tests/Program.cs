using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LarpManager;

internal static partial class Program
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
        var protectedPreview = SaveManager.Preview(fresh, Token);
        var sameSize = Get(fresh, "SideSlot").Files[0];
        var timestamp = File.GetLastWriteTimeUtc(sameSize);
        var contents = File.ReadAllBytes(sameSize);
        contents[^1] ^= 1;
        File.WriteAllBytes(sameSize, contents);
        File.SetLastWriteTimeUtc(sameSize, timestamp);
        Reject(() => SaveManager.Import(fresh, story, ["SideSlot"], protectedPreview, Token), "same-length content changed after preview with original timestamp");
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

    static void RepairIncomplete(string home)
    {
        string root = Install(home, "incomplete");
        Slot(root, "Lost", 5, "progress");
        Slot(root, "Other", 1, "unrelated");
        var point = SavePoints.Create(root, Token).Point!;
        using var backup = SavePoints.Open(root, point, Token);
        string damaged = Version(root, "Lost", 5);
        string manifest = Path.Combine(damaged, "manifest");
        string original = LocalFiles.Hash(manifest);
        File.Delete(Path.Combine(damaged, "0"));
        var incomplete = SaveManager.Read(root);
        Check(incomplete.Issues.Count == 1 && incomplete.Slots.Single().Name == "Other", "missing blob is reported as an incomplete slot");
        Reject(() => SavePoints.Create(root, Token), "incomplete profile cannot replace a healthy automatic backup");
        Reject(() => Import(root, backup, "Other"), "repair cannot replace an unrelated healthy slot");
        var preview = SaveManager.Preview(root, Token);
        Directory.CreateDirectory(Version(root, "Lost", 6));
        Reject(() => SaveManager.Import(root, backup, ["Lost"], preview, Token), "repair stops when a new revision appears after preview");
        Reject(() => Import(root, backup, "Lost", "Other"), "repair cannot silently overwrite a healthy slot in the same batch");
        using (File.Open(manifest, FileMode.Open, FileAccess.Read, FileShare.Read))
            SaveManager.Import(root, backup, ["Lost"], SaveManager.Preview(root, Token), Token);
        Check(Get(root, "Lost").Highest == 7 && File.ReadAllText(Get(root, "Lost").Files[0]) == "progress" &&
            LocalFiles.Hash(manifest) == original && !File.Exists(Path.Combine(damaged, "0")) &&
            Get(root, "Other").Highest == 1 && SaveManager.Read(root).Issues.Count == 0,
            "recovery adds a complete revision while retaining damaged originals and unrelated saves");
        File.WriteAllText(Path.Combine(Version(root, "Lost", 7), "manifest"), "bad");
        Import(root, backup, "Lost");
        Check(Get(root, "Lost").Highest == 8 && File.ReadAllText(Path.Combine(Version(root, "Lost", 7), "manifest")) == "bad" &&
            SavePoints.Create(root, Token) == (point, false), "a malformed manifest is retained and restored progress reuses the verified snapshot");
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
        try
        {
            Reject(() => SaveManager.Export(root, null, Path.Combine(Path.GetDirectoryName(root)!, "busy.zip"), Token), "running game guard");
            Reject(() => SavePoints.Create(root, Token), "running game blocks a new save point");
        }
        finally { if (!process.HasExited) process.Kill(); process.WaitForExit(); }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
    static extern bool CreateHardLinkW(string newName, string existingName, nint security);

    static void BackupChecks(string home)
    {
        var root = Install(home, "points");
        Check(SavePoints.Create(root, Token) == (null, false) && !Directory.Exists(SaveManager.BackupFolder(root)),
            "empty profile skips backup without creating a ZIP");
        Slot(root, "SideSlot", 1, "progress A");
        var first = SavePoints.Create(root, Token).Point!;
        var firstFile = SavePoints.Archive(root, first);
        var path = Get(root, "SideSlot").Files[0];
        var originalTime = File.GetLastWriteTimeUtc(path);
        File.SetLastWriteTimeUtc(path, originalTime.AddHours(1));
        Check(SavePoints.Create(root, Token) == (first, false), "timestamp-only changes do not create duplicates");
        File.WriteAllText(path, "progress B");
        File.SetLastWriteTimeUtc(path, originalTime);
        using (File.Open(firstFile, FileMode.Open, FileAccess.Read, FileShare.None))
            Reject(() => SavePoints.Create(root, Token), "locked backup suspends rotation");
        Check(SavePoints.Read(root).Single() == first, "locked history survives retry");
        var second = SavePoints.Create(root, Token);
        Check(second.Created && second.Point!.Content != first.Content, "same timestamp and size with changed bytes creates a backup");
        var secondFile = SavePoints.Archive(root, second.Point!);
        var changed = File.ReadAllBytes(secondFile);
        changed[^1] ^= 1;
        File.WriteAllBytes(secondFile, changed);
        Reject(() => SavePoints.Open(root, second.Point!, Token).Dispose(), "modified ZIP cannot be restored from the list");
        Check(SavePoints.Create(root, Token).Created && File.Exists(secondFile), "damaged latest ZIP is preserved and replaced by a new backup");
        string other = Path.Combine(Path.GetDirectoryName(firstFile)!, "我的备份.zip");
        File.Copy(firstFile, other);
        string separate = Path.Combine(SaveManager.BackupFolder(root), "导入前-sample.zip");
        File.Copy(firstFile, separate);
        var index = Path.Combine(root, LocalFiles.PrivateFolder, "save-points.json");
        var saved = File.ReadAllBytes(index);
        File.WriteAllText(index, "[null]");
        Reject(() => SavePoints.Create(root, Token), "malformed index fails closed");
        Check(File.Exists(firstFile) && File.ReadAllText(index) == "[null]", "index errors preserve the original packages and index");
        File.WriteAllBytes(index, saved);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Reject(() => SavePoints.Create(root, cts.Token), "cancelled backup keeps the chain unchanged");
        Check(saved.SequenceEqual(File.ReadAllBytes(index)), "cancellation leaves index byte-identical");
        var linked = SavePoints.Archive(root, SavePoints.Read(root).First());
        var alias = Path.Combine(home, "pinned-copy.zip");
        Check(CreateHardLinkW(alias, linked, 0), "create hard-linked backup fixture");
        for (int i = 0; i < SavePoints.Limit; i++)
        {
            File.WriteAllText(path, "game " + i);
            SavePoints.Create(root, Token);
        }
        var points = SavePoints.Read(root);
        Check(points.Count == SavePoints.Limit && !File.Exists(firstFile) && points.All(p => File.Exists(SavePoints.Archive(root, p))),
            "only the five latest indexed backups rotate");
        Check(LocalFiles.Hash(other) == LocalFiles.Hash(separate) && changed.SequenceEqual(File.ReadAllBytes(secondFile)),
            "personal ZIP, import backup and modified archive survive rotation");
        Check(File.Exists(linked) && LocalFiles.Hash(alias) == LocalFiles.Hash(linked), "hard-linked expired archive is left intact");
        using var copy = SavePoints.Open(root, points.Last(), Token);
        Check(File.ReadAllText(copy.Slots.Single().Files[0]) == "game 0", "oldest retained save point passes full validation");
        var backup = Import(root, copy, "SideSlot");
        Check(File.ReadAllText(Get(root, "SideSlot").Files[0]) == "game 0" && File.Exists(backup),
            "restoring a point preserves the overwritten local slot separately");
        string bad = Install(home, "bad-points");
        GameTextLanguage.Apply(bad, "en");
        var good = SavePoints.Create(bad, Token).Point!;
        var data = Get(bad, "SettingsProfileSettings").Files[0];
        File.WriteAllBytes(data, [0]);
        Reject(() => SavePoints.Create(bad, Token), "bad game checksum cannot replace healthy backups");
        Check(SavePoints.Read(bad).Single() == good && !Directory.EnumerateFiles(SaveManager.BackupFolder(bad), "*.pending",
            SearchOption.AllDirectories).Any(), "failed backup retains the last good archive without staging files");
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
            var point = SavePoints.Create(copy, Token).Point!;
            using var snapshot = SavePoints.Open(copy, point, Token);
            Check(snapshot.Slots.Count == live.Slots.Count && snapshot.Slots.All(s => Digest(s) == Digest(Get(copy, s.Name))),
                "real profile snapshot verifies all slot contents");
            string before = Digest(Get(copy, story.Name));
            string removedBlob = Get(copy, story.Name).Files[0];
            File.Delete(removedBlob);
            SaveManager.Import(copy, snapshot, [story.Name], SaveManager.Preview(copy, Token), Token);
            Check(!File.Exists(removedBlob) && Get(copy, story.Name).Highest == 2 &&
                live.Slots.All(s => Digest(s) == Digest(Get(copy, s.Name))),
                "actual story revision missing a blob can be restored without changing any other slot");
            File.WriteAllBytes(Get(copy, story.Name).Files[0], [0]);
            string? saved = Import(copy, snapshot, story.Name);
            Check(saved != null && File.Exists(saved) && Digest(Get(copy, story.Name)) == before &&
                live.Slots.All(s => Digest(s) == Digest(Get(copy, s.Name))), "actual damaged story data recovered without altering player or language");
            Check(SavePoints.Create(copy, Token) == (point, false), "restored identical progress does not force a duplicate ZIP");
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
        var backupToggle = (CheckBox)win.FindName("BackupBeforePlay");
        var backupButton = (Button)win.FindName("CreatePointButton");
        var restoreButton = (Button)win.FindName("RestorePointButton");
        var deleteButton = (Button)win.FindName("DeletePointsButton");
        var points = (ComboBox)win.FindName("PointsBox");
        Check(backupToggle.IsChecked == true && backupButton.IsEnabled && !restoreButton.IsEnabled && !deleteButton.IsEnabled,
            "automatic backups default on and empty history disables restore and delete");
        backupToggle.IsChecked = false;
        backupToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(!Preferences.Load(home).BackupBeforePlay, "opt out persists immediately");
        using (File.Open(Preferences.FilePath(home), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            backupToggle.IsChecked = true;
            backupToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(backupToggle.IsChecked == false && !Preferences.Load(home).BackupBeforePlay,
                "failed preference writes restore previous backup toggle");
        }
        backupButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        elapsed.Restart();
        while (!restoreButton.IsEnabled && elapsed.Elapsed.TotalSeconds < 12) { RenderPending(); Thread.Sleep(15); }
        Check(restoreButton.IsEnabled && deleteButton.IsEnabled && points.SelectedItem is SavePoint { Count: 3 } && points.Items.Count == 1,
            "manual UI backup works while automatic backups are disabled");
        string header = "unix time 1797044598, process 31932\nlarp: unhandled exception 0x80000003 at test.dll";
        LocalFiles.Text(EngineCrash.Log(root), header);
        ((Button)win.FindName("LarpCrashButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        bool found = ((TextBlock)win.FindName("LarpCrashNote")).Text.Contains("0x80000003");
        var engines = (ComboBox)win.FindName("EngineBox");
        engines.SelectedIndex = 1;
        ((Button)win.FindName("LarpCrashButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(found && !((TextBlock)win.FindName("LarpCrashNote")).Text.Contains("0x80000003"), "each engine reads its own crash history");
        engines.SelectedIndex = 0;
        var inventory = SaveManager.Read(root);
        var noStory = new SaveImportWindow(inventory.Slots, inventory, (SavePoint)points.SelectedItem);
        Check(noStory.SelectedNames.Count == 0 && !((Button)noStory.FindName("Confirm")).IsEnabled,
            "profile-only backup requires explicit choice before restoring");
        noStory.Close();
        var mixed = inventory.Slots.Select((s, i) => i == 0 ? s with { Kind = "剧情存档" } : s);
        var restore = new SaveImportWindow(mixed, inventory, (SavePoint)points.SelectedItem);
        Check(restore.SelectedNames.SequenceEqual([inventory.Slots[0].Name]),
            "backup preview defaults to story slots and leaves preferences unchecked");
        restore.Close();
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
        preview.Close();
        File.Delete(Get(root, "SideSlot").Files[0]);
        ((Button)win.FindName("RefreshSavesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        elapsed.Restart();
        while ((list.Items.Count != 2 || !restoreButton.IsEnabled) && elapsed.Elapsed.TotalSeconds < 8) { RenderPending(); Thread.Sleep(15); }
        Check(list.Items.Count == 2 && restoreButton.IsEnabled && ((Button)win.FindName("ImportZipButton")).IsEnabled &&
            ((Button)win.FindName("ImportFolderButton")).IsEnabled && !backupButton.IsEnabled &&
            !((Button)win.FindName("ExportAllButton")).IsEnabled,
            "incomplete profile keeps recovery available but disables incomplete backups");
        var damaged = SaveManager.Preview(root, Token);
        var repair = new SaveImportWindow(inventory.Slots, damaged, (SavePoint)points.SelectedItem);
        var choice = ((ItemsControl)repair.FindName("Choices")).Items.Cast<ImportChoice>().Single();
        Check(choice.Name == "SideSlot" && choice.Details.Contains("修复") && !((Button)repair.FindName("Confirm")).IsEnabled,
            "repair picker lists only matching incomplete slots and leaves non-story data unchecked");
        repair.Close();
        var unmatched = new SaveImportWindow(damaged.Slots, damaged);
        Check(!((Button)unmatched.FindName("Confirm")).IsEnabled && ((TextBlock)unmatched.FindName("Hint")).Text.Contains("其他备份"),
            "backup without the missing slot cannot repair a different slot");
        unmatched.Close();
        win.Close();
        BackupLaunch(home);
        app.Shutdown();
    }

    static void BackupLaunch(string home)
    {
        var root = Install(home, "play-points");
        var game = Path.Combine(home, "test-game");
        LocalFiles.Text(Path.Combine(game, LocalFiles.GameExe), "fixture");
        File.Copy(Path.Combine(Environment.SystemDirectory, "whoami.exe"), Path.Combine(root, "bin", "larp.exe"), true);
        Slot(root, "SideSlot", 1, "before game");
        string file = Get(root, "SideSlot").Files[0];
        var prefs = new Preferences { InstallRoot = root, GameDir = game, PerformanceHud = "off" };
        var window = new MainWindow(prefs, new Releases(home), false, home,
            [new GraphicsCard("NVIDIA GeForce RTX 2080 Ti", GpuPlatform.Nvidia, 11UL << 30)])
            { ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var play = (Button)window.FindName("PlayButton");
        void Launch()
        {
            if (!play.IsEnabled) throw new Exception("Play unavailable");
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var elapsed = Stopwatch.StartNew();
            while (!play.IsEnabled && elapsed.Elapsed.TotalSeconds < 20) { RenderPending(); Thread.Sleep(20); }
            string status = ((TextBlock)window.FindName("StatusText")).Text;
            if (!play.IsEnabled || !status.Contains("退出")) throw new Exception("Fixture did not exit: " + status);
            var latest = Directory.GetFiles(Path.Combine(root, "logs"), "manager-*.log").MaxBy(File.GetLastWriteTimeUtc)!;
            if (!SpinWait.SpinUntil(() => {
                try { return File.ReadAllText(latest).Contains("  exit "); }
                catch (IOException) { return false; }
            }, 5000)) throw new TimeoutException("Waiting for the test worker's log");
        }
        Launch();
        var first = SavePoints.Read(root).Single();
        using (var old = SavePoints.Open(root, first, Token))
            Check(File.ReadAllText(old.Slots.Single().Files[0]) == "before game", "Play button backs up before an early engine exit");
        var toggle = (CheckBox)window.FindName("BackupBeforePlay");
        toggle.IsChecked = false;
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        File.WriteAllText(file, "after game");
        Launch();
        Check(SavePoints.Read(root).Single() == first && !Preferences.Load(home).BackupBeforePlay,
            "Play respects opt-out across settings saves without deleting backups");
        ((TabControl)window.FindName("Tabs")).SelectedItem = window.FindName("SavesTab");
        DeletePointUi(window, root);
        window.Close();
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
            if(args is ["--fork-packages", var forks]){VodkaChecks.ForkPackages(home,forks);return;}
            if(args is ["--continued-native", var nativePackages]){ContinuedNativeChecks.Run(home,nativePackages);return;}
            if(args is ["--reborn", var rebornPackages]){RebornChecks.Run(home,rebornPackages);return;}
            if(args is ["--lmb-native", var lmbPackages]){LmbNativeChecks.Run(home,lmbPackages);return;}
            if(args is ["--fork-live"]){VodkaChecks.ForkLive(home).GetAwaiter().GetResult();return;}
            if(args is ["--packages", var packages]){VodkaChecks.Packages(home,packages);return;}
            if(args is ["--vodka"]){VodkaChecks.Run(home);return;}
            if(args is ["--shared-saves"]){SharedSaveChecks.Run(home);return;}
            if(args is ["--updates-live"]){UpdateChecks.Live(home).GetAwaiter().GetResult();return;}
            if(args is ["--runtimes"]){RuntimeChecks.Run(home);return;}
            if(args is ["--trainer-builds",var folder]){RuntimeChecks.TrainerBuilds(home,folder);return;}
            if(args is ["--trainer-settings"]){RuntimeChecks.TrainerSettingsChecks(home);return;}
            if(args is ["--trainer-spawns"]){TrainerSpawnChecks.Run(home);return;}
            if(args is ["--gyro-devices"]){GyroDeviceChecks.Run(home);return;}
            if(args is ["--gyro"]){GyroChecks.Run(home);return;}
            if(args is ["--settings"]){LauncherSettingsChecks.Run(home);return;}
            if(args is ["--gameplay"]){GameplayChecks(home);return;}
            if(args is ["--startup"]){StartupChecks.Run(home);return;}
            if(args is ["--cache"]){CacheChecks.Run(home);return;}
            if(args.Length != 0 && args is not ["--native", _])
            {
                Console.Error.WriteLine("Unknown test or invalid arguments. Run without arguments for save checks.");
                Environment.ExitCode = 2;
                return;
            }
            string source = Install(home, "source"), target = Install(home, "target");
            Packages(home, source, target);
            Recovery(target);
            BackupChecks(home);
            DeletePointChecks(home);
            if (args is ["--native", var root]) NativeRoundTrip(root, home);
            RepairIncomplete(home);
            Ui(source, home);
            Console.WriteLine($"{passed} checks passed");
        }
        finally { SaveManager.RemoveTree(home); }
    }
}
