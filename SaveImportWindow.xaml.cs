using System.Windows;
using System.Windows.Threading;

namespace LarpManager;

internal sealed class ImportChoice(SaveSlot incoming, SaveSlot? existing)
{
    public string Name => incoming.Name;
    public string Caption => incoming.Label + "  ·  " + incoming.Name;
    public string Details => incoming.Kind + "  ·  导入 " + incoming.TimeText +
        (existing == null ? "  ·  新增槽位" : "  ·  将替换本机 " + existing.TimeText + " 的存档");
    public bool Selected { get; set; } = true;
}

public partial class SaveImportWindow : Window
{
    readonly List<ImportChoice> choices;
    internal List<string> SelectedNames => choices.Where(c => c.Selected).Select(c => c.Name).ToList();
    internal SaveImportWindow(IEnumerable<SaveSlot> incoming, SaveInventory local, SavePoint? point = null)
    {
        InitializeComponent();
        var existing = local.Slots.ToDictionary(s => s.Name, StringComparer.Ordinal);
        var slots = incoming.ToList();
        choices = slots.Select(s => new ImportChoice(s, existing.GetValueOrDefault(s.Name))
            { Selected = point == null || s.Kind == "剧情存档" }).ToList();
        if (point != null)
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
        Confirm.IsEnabled = count > 0;
        CountText.Text = $"已选 {count} / {choices.Count} 项";
    }
    void Selection_Changed(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(UpdateCount, DispatcherPriority.DataBind);
    void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedNames.Count > 0) DialogResult = true;
    }
}
