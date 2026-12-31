using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LarpManager;

internal static partial class Program
{
    static void DeletePointChecks(string home)
    {
        var root = Install(home, "delete-points");
        Slot(root, "SideSlot", 1, "old");
        var first = SavePoints.Create(root, Token).Point!;
        var live = Get(root, "SideSlot").Files[0];
        var firstPath = SavePoints.Archive(root, first);
        var personal = Path.Combine(Path.GetDirectoryName(firstPath)!, "personal.zip");
        var imported = Path.Combine(SaveManager.BackupFolder(root), "导入前-sample.zip");
        File.Copy(firstPath, personal);
        File.Copy(firstPath, imported);
        File.WriteAllText(live, "middle");
        var middle = SavePoints.Create(root, Token).Point!;
        string midPath = SavePoints.Archive(root, middle);
        var prior = SavePoints.Read(root);
        File.WriteAllText(live, "latest");
        var last = SavePoints.Create(root, Token).Point!;
        var latestPath = SavePoints.Archive(root, last);
        var shown = SavePoints.Read(root);
        var index = Path.Combine(root, LocalFiles.PrivateFolder, "save-points.json");
        var initial = File.ReadAllBytes(index);
        bool Intact() => initial.SequenceEqual(File.ReadAllBytes(index)) &&
            shown.All(p => LocalFiles.Hash(SavePoints.Archive(root, p)).Equals(p.Sha256, StringComparison.OrdinalIgnoreCase));
        void Delete(params SavePoint[] selected) => SavePoints.Delete(root, shown, selected, Token);

        Reject(() => SaveManager.Export(root, null, firstPath, Token), "manual export cannot overwrite a registered backup");
        File.Move(firstPath, firstPath + ".missing");
        try { Reject(() => SaveManager.Export(root, null, firstPath, Token), "a missing indexed backup cannot become a manual export"); }
        finally { File.Move(firstPath + ".missing", firstPath); }
        var manual = Path.Combine(Path.GetDirectoryName(firstPath)!, "manual.zip");
        SaveManager.Export(root, null, manual, Token);
        Check(File.Exists(manual) && Intact(), "manual exports beside managed backups preserve registered history");
        Reject(() => Delete(), "an empty deletion is rejected");
        Reject(() => Delete(first, first), "duplicate selections are rejected");
        Reject(() => Delete(first with { Id = Guid.NewGuid() }), "unregistered archive is rejected");
        Reject(() => Delete(first with { Sha256 = middle.Sha256 }), "edited archive metadata is rejected");
        Reject(() => SavePoints.Delete(root, prior, [first], Token), "the list must still match the confirmation");
        Reject(() => SavePoints.Delete(root, shown, [first], new CancellationToken(true)), "cancellation leaves the selection intact");
        using (LocalFiles.Lock(root)) Reject(() => Delete(first), "the installation lock protects deletion");
        using (File.Open(midPath, FileMode.Open, FileAccess.Read, FileShare.None))
            Reject(() => Delete(first, middle), "a busy ZIP cancels the full batch");
        Check(Intact(), "invalid, cancelled and blocked choices preserve all backups and the index");
        using (File.Open(index, FileMode.Open, FileAccess.Read, FileShare.Read))
            Reject(() => Delete(first, middle), "a locked index stops deletion");
        Check(Intact(), "a failed index replacement rolls back every delete disposition");
        File.SetAttributes(midPath, FileAttributes.ReadOnly);
        try { Reject(() => Delete(first, middle), "read-only files are not forced writable"); }
        finally { File.SetAttributes(midPath, FileAttributes.Normal); }
        var alias = Path.Combine(home, "linked-point.zip");
        Check(CreateHardLinkW(alias, midPath, 0), "hard-linked fixture for manual deletion");
        try { Reject(() => Delete(first, middle), "a hard-linked backup aborts the full batch"); }
        finally { File.Delete(alias); }
        var content = File.ReadAllBytes(midPath);
        var changed = content.ToArray();
        changed[^1] ^= 1;
        File.WriteAllBytes(midPath, changed);
        Reject(() => Delete(first, middle), "same-size replacement is detected before any deletion");
        Check(changed.SequenceEqual(File.ReadAllBytes(midPath)) && File.Exists(firstPath), "modified and unmodified archives are retained");
        File.WriteAllBytes(midPath, content);
        File.WriteAllText(index, "[null]");
        Reject(() => Delete(first), "malformed index blocks deletion");
        File.WriteAllBytes(index, initial);
        var play = Path.GetDirectoryName(midPath)!;
        var displaced = Path.Combine(home, "redirected-points");
        Directory.Move(play, displaced);
        DirectoryJunction.Create(play, displaced);
        try { Reject(() => Delete(middle), "a junction to valid ZIPs cannot authorize a deletion"); }
        finally { Directory.Delete(play, false); Directory.Move(displaced, play); }
        var engine = Path.Combine(root, "bin", "larp.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), engine, true);
        StartingProcess.BeforeUserCode(engine, () => Reject(() => Delete(last), "a starting game protects its backups"));
        Check(Intact(), "all guarded backups remain usable");
        Delete(middle);
        Check(SavePoints.Read(root).SequenceEqual([last, first]) && !File.Exists(midPath) && File.Exists(latestPath) &&
            File.Exists(firstPath), "selective delete removes the indexed ZIP and preserves ordering");
        Reject(() => Delete(first), "an old selection cannot be reused after deletion");
        Check(SavePoints.Create(root, Token) == (last, false), "deleting an older backup retains deduplication");
        SavePoints.Delete(root, SavePoints.Read(root), [last, first], Token);
        Check(!File.Exists(firstPath) && !File.Exists(latestPath) && SavePoints.Read(root).Count == 0,
            "explicitly selecting all can empty backup history");
        Check(File.ReadAllText(live) == "latest" && LocalFiles.Hash(personal) == LocalFiles.Hash(imported),
            "deleting backups never removes live progress, manual ZIPs or pre-import backups");
        Check(SavePoints.Create(root, Token).Created && SavePoints.Read(root).Count == 1,
            "normal backup resumes after clearing the list");
    }

    static void DeletePointUi(MainWindow window, string root)
    {
        var points = (ComboBox)window.FindName("PointsBox");
        var delete = (Button)window.FindName("DeletePointsButton");
        var refresh = (Button)window.FindName("RefreshSavesButton");
        var restore = (Button)window.FindName("RestorePointButton");
        var note = (TextBlock)window.FindName("PointsNote");
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void WaitFor(Func<bool> valid)
        {
            var elapsed = Stopwatch.StartNew();
            while (!valid() && elapsed.Elapsed.TotalSeconds < 12) { RenderPending(); Thread.Sleep(15); }
            if (!valid()) throw new TimeoutException("Backup deletion UI did not become ready");
        }
        void WithDialog(Action<DeletePointsWindow> action)
        {
            WaitFor(() => delete.IsEnabled);
            bool opened = false;
            Exception? failure = null;
            window.Dispatcher.BeginInvoke(() =>
            {
                var prompt = window.OwnedWindows.OfType<DeletePointsWindow>().SingleOrDefault();
                if (prompt == null) return;
                opened = true;
                try { action(prompt); }
                catch (Exception ex) { failure = ex; }
                finally { if (prompt.IsVisible) prompt.Close(); }
            }, DispatcherPriority.Loaded);
            Click(delete);
            if (failure != null) throw failure;
            Check(opened, "delete action opens its confirmation window");
            WaitFor(() => refresh.IsEnabled);
        }
        WaitFor(() => refresh.IsEnabled);
        var original = (SavePoint)points.SelectedItem;
        WithDialog(prompt =>
        {
            Check(prompt.Selected.SequenceEqual([original]) && !((Button)prompt.FindName("Older")).IsEnabled &&
                ((TextBlock)prompt.FindName("Warning")).Text.Contains("没有进度备份"),
                "one backup shows the final-copy warning and disables older-only selection");
            prompt.Close();
        });
        Check(SavePoints.Read(root).Single() == original, "closing the deletion window keeps the backup");
        Slot(root, "NewSlot", 1, "more progress");
        var newest = SavePoints.Create(root, Token).Point!;
        Click(refresh);
        WaitFor(() => refresh.IsEnabled && points.Items.Count == 2);
        points.SelectedItem = original;
        WithDialog(prompt =>
        {
            var toggle = (Button)prompt.FindName("ToggleAll");
            var confirm = (Button)prompt.FindName("Confirm");
            Check(prompt.Selected.SequenceEqual([original]), "the selected timestamp is prechecked");
            Click(toggle);
            Check(prompt.Selected.Length == 2 && ((TextBlock)prompt.FindName("CountText")).Text.Contains("2 / 2"),
                "select all updates the actual selection and count");
            Click(toggle);
            Check(!confirm.IsEnabled && prompt.Selected.Length == 0, "empty selection disables permanent deletion");
            Click((Button)prompt.FindName("Older"));
            Check(prompt.Selected.SequenceEqual([original]) && confirm.IsEnabled, "older-only excludes the newest");
            Click(confirm);
        });
        Check(points.Items.Count == 1 && newest == (SavePoint)points.SelectedItem && note.Text.Contains("1 份") &&
            restore.IsEnabled && !File.Exists(SavePoints.Archive(root, original)), "selection and size summary refresh after deleting an old point");
        WithDialog(prompt => Click((Button)prompt.FindName("Confirm")));
        Check(points.Items.Count == 0 && !delete.IsEnabled && !restore.IsEnabled && note.Text.Contains("还没有") &&
            !((CheckBox)window.FindName("BackupBeforePlay")).IsChecked!.Value && Get(root, "NewSlot") != null,
            "deleting the final backup disables actions without changing the setting or live progress");
    }
}
