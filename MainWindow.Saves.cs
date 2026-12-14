using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LarpManager;

public partial class MainWindow
{
    const string SaveZipFilter = "GTAVI 存档包 (*.zip)|*.zip";
    SaveInventory? saveInventory;
    int saveScan;
    bool readingSaves;
    Task? linkingSaves;
    (string Larp, string Vodka, string Game) linkingPaths;

    void BackupBeforePlay_Click(object sender, RoutedEventArgs e)
    {
        bool previous = prefs.BackupBeforePlay;
        try
        {
            prefs.BackupBeforePlay = BackupBeforePlay.IsChecked == true;
            prefs.Store(preferencesFolder);
            Status(prefs.BackupBeforePlay ? "已开启启动前备份。" : "已关闭启动前备份，已有备份会保留。");
        }
        catch (Exception ex)
        {
            BackupBeforePlay.IsChecked = prefs.BackupBeforePlay = previous;
            Status("无法保存备份设置。" + ex.Message, true);
        }
    }

    async Task<bool> ProtectProgress(CancellationToken ct)
    {
        if (!prefs.BackupBeforePlay) return true;
        string root = RootBox.Text;
        Status("正在检查共享存档，进度有变化时会先备份…");
        try
        {
            var result = await Task.Run(() => SavePoints.Create(root, ct), ct);
            if (result.Created && Tabs.SelectedItem == SavesTab) RefreshPoints(root, newest: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            ct.ThrowIfCancellationRequested();
            LocalFiles.RequireStopped(root);
            if (MessageBox.Show(this, "启动前备份未完成。"+ ex.Message +
                "\n\n跳过本次备份并继续启动游戏吗？", "进度备份", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) == MessageBoxResult.Yes) return true;
            Status("已取消启动，可在「存档管理」检查备份。", true);
            return false;
        }
    }

    void RefreshPoints(string root, bool newest = false)
    {
        var selected = (PointsBox.SelectedItem as SavePoint)?.Id;
        PointsBox.ItemsSource = null;
        try
        {
            var points = SavePoints.Read(root);
            PointsBox.ItemsSource = points;
            PointsBox.SelectedItem = (!newest ? points.Find(p => p.Id == selected) : null) ?? points.FirstOrDefault();
            PointsNote.Text = points.Count == 0 ? "还没有进度备份。在游戏中保存并退出后，可点「立即备份」。" :
                $"共 {points.Count} 份，占用 {SavePoint.FormatSize(points.Sum(p => p.Size))}。可按时间恢复或批量删除。";
        }
        catch (Exception ex) { PointsNote.Text = "读取备份失败。" + ex.Message; }
        UpdateSaveButtons();
    }

    async void CreatePoint_Click(object sender, RoutedEventArgs e)
    {
        string root = RootBox.Text;
        string message = "";
        bool newest = false;
        await Work(async (progress, ct) =>
        {
            progress.Report(new("正在校验并备份共享存档…"));
            await PrepareSharedSaves();
            var (point, created) = await Task.Run(() => SavePoints.Create(root, ct), ct);
            newest = point != null;
            message = point == null ? "没有可备份的存档。" :
                created ? $"已备份并核对 {point.Count} 项存档。" : "本机存档与最近备份一致，已跳过重复备份。";
        }, "", true, () => message);
        if (!closing) RefreshPoints(root, newest);
    }

    void Point_Changed(object sender, SelectionChangedEventArgs e) => UpdateSaveButtons();
    async void RestorePoint_Click(object sender, RoutedEventArgs e)
    {
        if (PointsBox.SelectedItem is SavePoint point)
            await ImportSaves(SavePoints.Archive(RootBox.Text, point), false, point);
    }

    async void DeletePoints_Click(object sender, RoutedEventArgs e)
    {
        if (!DeletePointsButton.IsEnabled || PointsBox.SelectedItem is not SavePoint point) return;
        string root = RootBox.Text, message = "";
        var displayed = PointsBox.Items.Cast<SavePoint>().ToArray();
        await Work(async (progress, ct) =>
        {
            LocalFiles.RequireStopped(root);
            var dialog = new DeletePointsWindow(displayed, point) { Owner = this };
            if (dialog.ShowDialog() != true) throw new OperationCanceledException();
            var selected = dialog.Selected;
            progress.Report(new("正在核对所选备份…"));
            await Task.Run(() => SavePoints.Delete(root, displayed, selected, ct), ct);
            message = $"已删除 {selected.Length} 份进度备份，共 {SavePoint.FormatSize(selected.Sum(p => p.Size))}。";
        }, "", false, () => message);
        if (!closing) RefreshPoints(RootBox.Text);
    }

    Task PrepareSharedSaves()
    {
        var paths = (Larp: RootBox.Text, Vodka: VodkaRootBox.Text, Game: GameBox.Text);
        if (linkingSaves is { IsCompleted: false } && paths == linkingPaths) return linkingSaves;
        var runtime = Vodka;
        if (!runtime.Managed) return Task.CompletedTask;
        linkingPaths = paths;
        return linkingSaves = Task.Run(() => SharedSaves.Connect(paths.Larp, runtime, paths.Game, default));
    }

    async Task ReadSavesAsync()
    {
        int scan = ++saveScan;
        string root = RootBox.Text;
        string? selected = (SaveList.SelectedItem as SaveSlot)?.Name;
        readingSaves = true;
        SaveList.ItemsSource = null;
        PointsNote.Text = "正在读取备份…";
        saveInventory = null;
        SavesNote.Text = "正在读取本机存档…";
        UpdateSaveButtons();
        try
        {
            await PrepareSharedSaves();
            var inventory = await Task.Run(() => SaveManager.Read(root));
            if (scan != saveScan || root != RootBox.Text) return;
            saveInventory = inventory;
            SaveList.ItemsSource = inventory.Slots;
            SaveList.SelectedItem = inventory.Slots.FirstOrDefault(s => s.Name == selected) ?? inventory.Slots.FirstOrDefault();
            SavesNote.Text = inventory.Issues.Count > 0
                ? inventory.CanRestore
                    ? $"有 {inventory.Incomplete.Count} 个槽位不完整。可从备份逐个修复，保留原文件。{inventory.Incomplete.Keys.First()}"
                    : $"已读取 {inventory.Slots.Count} 项，另有 {inventory.Issues.Count} 项无法读取。{inventory.Issues[0]}"
                : inventory.Slots.Count > 0 ? $"共 {inventory.Slots.Count} 项。只想备份剧情进度时，选中对应槽位后导出。"
                : LocalFiles.HasInstallation(root) || SharedSaves.HasStore(root) ? "当前还没有存档。可以先导入备份，或在游戏中保存一次后刷新。"
                : "请先部署 LarpCity 或 VODKA，再管理共享进度。";
        }
        catch (Exception ex)
        {
            if (scan == saveScan && root == RootBox.Text) SavesNote.Text = "读取失败。" + ex.Message;
        }
        finally
        {
            if (scan == saveScan)
            {
                readingSaves = false;
                RefreshPoints(RootBox.Text);
            }
        }
    }

    void UpdateSaveButtons()
    {
        if (SaveList == null || SaveBackupsButton == null) return;
        bool idle = !busy && !readingSaves;
        bool installed = idle && !recovery && (currentVersion != null || needsRepair || SharedSaves.HasStore(RootBox.Text));
        RefreshSavesButton.IsEnabled = idle;
        ExportSlotButton.IsEnabled = installed && SaveList.SelectedItem is SaveSlot;
        ExportAllButton.IsEnabled = installed && saveInventory is { Slots.Count: > 0, Issues.Count: 0 };
        ImportZipButton.IsEnabled = ImportFolderButton.IsEnabled = installed && saveInventory is { CanRestore: true };
        BackupBeforePlay.IsEnabled = !busy;
        PointsBox.IsEnabled = idle && PointsBox.Items.Count > 0;
        CreatePointButton.IsEnabled = ExportAllButton.IsEnabled;
        RestorePointButton.IsEnabled = ImportZipButton.IsEnabled && PointsBox.SelectedItem is SavePoint;
        DeletePointsButton.IsEnabled = installed && PointsBox.SelectedItem is SavePoint;
        OpenSavesButton.IsEnabled = idle && Directory.Exists(Path.Combine(RootBox.Text, NativeSaves.RelativeProfile));
        SaveBackupsButton.IsEnabled = idle && Directory.Exists(Path.Combine(RootBox.Text, "backups", "saves"));
    }

    async void RefreshSaves_Click(object sender, RoutedEventArgs e) => await ReadSavesAsync();
    void SaveList_Changed(object sender, SelectionChangedEventArgs e) => UpdateSaveButtons();
    async void ExportSlot_Click(object sender, RoutedEventArgs e)
    {
        if (SaveList.SelectedItem is SaveSlot slot) await ExportSaves(slot.Name);
    }
    async void ExportAll_Click(object sender, RoutedEventArgs e) => await ExportSaves(null);

    async Task ExportSaves(string? name)
    {
        string root = RootBox.Text;
        string stem = name == null ? "全部存档" : string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_'));
        var dialog = new SaveFileDialog { Title = name == null ? "导出全部存档" : "导出所选存档", Filter = SaveZipFilter,
            DefaultExt = ".zip", AddExtension = true, OverwritePrompt = true, FileName = $"GTAVI-{stem[..Math.Min(stem.Length, 80)]}-{DateTime.Now:yyyyMMdd-HHmmss}.zip" };
        if (dialog.ShowDialog(this) != true) return;
        string destination = dialog.FileName;
        await Work(async (progress, ct) =>
        {
            progress.Report(new("正在校验并导出存档…"));
            await PrepareSharedSaves();
            await Task.Run(() => SaveManager.Export(root, name, destination, ct));
        }, "已导出至 " + destination, true);
    }

    async void ImportSaveZip_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择要导入的 GTAVI 存档包", Filter = SaveZipFilter, CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) await ImportSaves(dialog.FileName, false);
    }
    async void ImportSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择游戏存档配置文件夹或单个槽位文件夹", Multiselect = false };
        if (dialog.ShowDialog(this) == true) await ImportSaves(dialog.FolderName, true);
    }
    async Task ImportSaves(string source, bool folder, SavePoint? point = null)
    {
        string root = RootBox.Text, message = "";
        await Work(async (progress, ct) =>
        {
            progress.Report(new("正在读取并校验导入的存档…"));
            await PrepareSharedSaves();
            LocalFiles.RequireStopped(root);
            using var prepared = await Task.Run(() => point == null ? new PreparedSaves(source, folder, ct) : SavePoints.Open(root, point, ct));
            var local = await Task.Run(() => SaveManager.Preview(root, ct));
            ct.ThrowIfCancellationRequested();
            var preview = new SaveImportWindow(prepared.Slots, local, point) { Owner = this };
            if (preview.ShowDialog() != true) throw new OperationCanceledException();
            var selected = preview.SelectedNames;
            bool repair = local.Incomplete.Count != 0;
            progress.Report(new(repair ? "正在校验并修复存档…" : "正在备份同名存档并导入所选槽位…"));
            var backup = await Task.Run(() => SaveManager.Import(root, prepared, selected, local, ct));
            message = (repair ? "已修复一个槽位，原不完整版本已保留。" : $"已导入 {selected.Count} 项。") +
                (backup == null ? "" : SaveManager.BackupMessage(backup));
            if (selected.Contains("SettingsProfileSettings")) ShowGameLanguage();
        }, "", true, () => message);
        if (!closing && Tabs.SelectedItem == SavesTab) await ReadSavesAsync();
    }
    void OpenSaves_Click(object sender, RoutedEventArgs e) => OpenSaveFolder(NativeSaves.Profile(RootBox.Text));
    void SaveBackups_Click(object sender, RoutedEventArgs e) => OpenSaveFolder(SaveManager.BackupFolder(RootBox.Text));
    void OpenSaveFolder(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { Status(ex.Message, true); }
    }
}
