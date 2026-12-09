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
    internal SaveImportWindow(IEnumerable<SaveSlot> incoming, SaveInventory local)
    {
        InitializeComponent();
        var existing = local.Slots.ToDictionary(s => s.Name, StringComparer.Ordinal);
        choices = incoming.Select(s => new ImportChoice(s, existing.GetValueOrDefault(s.Name))).ToList();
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
