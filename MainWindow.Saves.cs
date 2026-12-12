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
                ? $"已读取 {inventory.Slots.Count} 项，另有 {inventory.Issues.Count} 项无法读取。{inventory.Issues[0]}"
                : inventory.Slots.Count > 0 ? $"共 {inventory.Slots.Count} 项。只想备份剧情进度时，选中对应槽位后导出。"
                : LocalFiles.HasInstallation(root) || SharedSaves.HasStore(root) ? "当前还没有存档。可以先导入备份，或在游戏中保存一次后刷新。"
                : "请先部署 LarpCity 或 VODKA，再管理共享进度。";
        }
        catch (Exception ex)
        {
            if (scan == saveScan && root == RootBox.Text) SavesNote.Text = "读取失败。" + ex.Message;
        }
        finally { if (scan == saveScan) { readingSaves = false; UpdateSaveButtons(); } }
    }

    void UpdateSaveButtons()
    {
        if (SaveList == null || SaveBackupsButton == null) return;
        bool idle = !busy && !readingSaves;
        bool installed = idle && !recovery && (currentVersion != null || needsRepair || SharedSaves.HasStore(RootBox.Text));
        RefreshSavesButton.IsEnabled = idle;
        ExportSlotButton.IsEnabled = installed && SaveList.SelectedItem is SaveSlot;
        ExportAllButton.IsEnabled = installed && saveInventory is { Slots.Count: > 0, Issues.Count: 0 };
        ImportZipButton.IsEnabled = ImportFolderButton.IsEnabled = installed && saveInventory is { Issues.Count: 0 };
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
    async Task ImportSaves(string source, bool folder)
    {
        string root = RootBox.Text, message = "";
        await Work(async (progress, ct) =>
        {
            progress.Report(new("正在读取并校验导入的存档…"));
            await PrepareSharedSaves();
            LocalFiles.RequireStopped(root);
            using var prepared = await Task.Run(() => new PreparedSaves(source, folder, ct));
            var local = await Task.Run(() => SaveManager.Read(root));
            if (local.Issues.Count > 0) throw new IOException("本机有存档无法完整读取：" + local.Issues[0]);
            ct.ThrowIfCancellationRequested();
            var preview = new SaveImportWindow(prepared.Slots, local) { Owner = this };
            if (preview.ShowDialog() != true) throw new OperationCanceledException();
            var selected = preview.SelectedNames;
            progress.Report(new("正在备份同名存档并导入所选槽位…"));
            var backup = await Task.Run(() => SaveManager.Import(root, prepared, selected, local, ct));
            message = $"已导入 {selected.Count} 项。" + (backup == null ? "" : SaveManager.BackupMessage(backup));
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
