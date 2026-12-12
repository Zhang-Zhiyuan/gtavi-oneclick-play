using System.Windows;
using System.Windows.Threading;

namespace LarpManager;

internal sealed class ImportChoice(SaveSlot incoming, SaveSlot? existing, bool repair = false)
{
    public string Name => incoming.Name;
    public string Caption => incoming.Label + "  ·  " + incoming.Name;
    public string Details => incoming.Kind + "  ·  导入 " + incoming.TimeText +
        (repair ? "  ·  修复不完整槽位" : existing == null ? "  ·  新增槽位" : "  ·  将替换本机 " + existing.TimeText + " 的存档");
    public bool Selected { get; set; } = true;
}

public partial class SaveImportWindow : Window
{
    readonly List<ImportChoice> choices;
    readonly bool repair;
    internal List<string> SelectedNames => choices.Where(c => c.Selected).Select(c => c.Name).ToList();
    internal SaveImportWindow(IEnumerable<SaveSlot> incoming, SaveInventory local, SavePoint? point = null)
    {
        InitializeComponent();
        var existing = local.Slots.ToDictionary(s => s.Name, StringComparer.Ordinal);
        repair = local.Incomplete.Count > 0;
        var slots = incoming.Where(s => !repair || local.Incomplete.ContainsKey(NativeSaves.FolderName(s.Name))).ToList();
        choices = slots.Select(s => new ImportChoice(s, existing.GetValueOrDefault(s.Name), repair)
            { Selected = repair ? slots.Count == 1 && s.Kind == "剧情存档" : point == null || s.Kind == "剧情存档" }).ToList();
        if (repair)
        {
            Title = Heading.Text = "修复不完整的存档";
            Hint.Text = choices.Count == 0 ? "这份备份不含对应槽位，请取消并选择其他备份。" :
                "只列出与本机不完整槽位同名的存档。每次勾选一项，新版本会保留原有文件。全部修复后即可正常导入。";
            Confirm.Content = "确认修复";
        }
        else if (point != null)
        {
            Title = "核对要恢复的存档";
            Heading.Text = $"恢复备份 · {point.Utc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
            Hint.Text = (choices.Any(c => c.Selected) ? "已默认勾选剧情存档。需要还原玩家资料或游戏设置时，请单独勾选。" :
                "此备份不含剧情存档，请勾选需要恢复的条目。") +
                "恢复前会另存本机同名槽位。";
            Confirm.Content = "确认恢复";
        }
        Choices.ItemsSource = choices;
        UpdateCount();
    }
    void UpdateCount()
    {
        int count = choices.Count(c => c.Selected);
        Confirm.IsEnabled = repair ? count == 1 : count > 0;
        CountText.Text = $"已选 {count} / {choices.Count} 项";
    }
    void Selection_Changed(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(UpdateCount, DispatcherPriority.DataBind);
    void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (repair ? SelectedNames.Count == 1 : SelectedNames.Count > 0) DialogResult = true;
    }
}
