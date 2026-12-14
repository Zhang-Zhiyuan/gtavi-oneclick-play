using System.Windows;
using System.Windows.Controls;

namespace LarpManager;

public partial class DeletePointsWindow : Window
{
    readonly List<CheckBox> rows = [];
    internal SavePoint[] Selected => rows.Where(row => row.IsChecked == true).Select(row => (SavePoint)row.Tag).ToArray();

    internal DeletePointsWindow(IReadOnlyList<SavePoint> points, SavePoint current)
    {
        InitializeComponent();
        foreach (var point in points)
        {
            var row = new CheckBox
            {
                Tag = point, Content = point + (rows.Count == 0 ? "   ·   最新" : ""),
                IsChecked = point == current, Padding = new Thickness(6, 0, 0, 0),
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 9, 0, 9)
            };
            row.Checked += SelectionChanged;
            row.Unchecked += SelectionChanged;
            rows.Add(row);
            Choices.Children.Add(row);
        }
        Older.IsEnabled = rows.Count > 1;
        RefreshSelection();
    }

    void SelectionChanged(object sender, RoutedEventArgs e) => RefreshSelection();
    void RefreshSelection()
    {
        var selected = Selected;
        int count = selected.Length;
        CountText.Text = $"已选 {count} / {rows.Count} 份" +
            (count == 0 ? "" : $" · {SavePoint.FormatSize(selected.Sum(p => p.Size))}");
        ToggleAll.Content = count == rows.Count ? "取消全选" : "全选";
        Confirm.IsEnabled = count > 0;
        Confirm.Content = count == 0 ? "永久删除" : $"永久删除 {count} 份";
        Warning.Text = count == 0 ? "请先勾选要删除的备份。" :
            (count == rows.Count ? "删除后将没有进度备份。" : rows[0].IsChecked == true ? "已选中最新备份。" : "将保留最新备份。") +
            "所选文件不会进入回收站，删除后无法撤销。";
    }

    void Older_Click(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows) row.IsChecked = row != rows[0];
    }
    void ToggleAll_Click(object sender, RoutedEventArgs e)
    {
        bool check = Selected.Length != rows.Count;
        foreach (var row in rows) row.IsChecked = check;
    }
    void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (Selected.Length != 0) DialogResult = true;
    }
}
