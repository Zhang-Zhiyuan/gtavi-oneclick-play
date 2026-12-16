using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace LarpManager;

// Foreground-only edge detection. Never open on a repeat, a key held across
// an Alt-Tab, or while another application has focus.
internal sealed class GuideToggle
{
    bool held = true;
    internal bool Open { get; private set; }
    internal bool Update(bool active, bool down)
    {
        if (!active) { held=true; Open=false; return false; }
        bool pressed=down && !held;
        held=down;
        if (pressed) Open=!Open;
        return pressed;
    }
    internal void Dismiss() => Open=false;
}

internal static class VodkaGuidePanel
{
    static SolidColorBrush Ink(byte r,byte g,byte b) => new(Color.FromRgb(r,g,b));
    static TextBlock Text(string value, double size, Brush color, bool strong=false) => new()
    {
        Text=value, FontSize=size, Foreground=color,
        FontWeight=strong ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment=VerticalAlignment.Center
    };

    internal static Viewbox Create(VodkaKeyGuide? guide, string subtitle)
    {
        var accent=Ink(124,235,197);
        var quiet=Ink(195,212,212);
        var heading=new DockPanel { Margin=new Thickness(7,1,7,12) };
        var close=Text("F2  收起",15,accent,true);
        close.Margin=new Thickness(25,0,0,0);
        DockPanel.SetDock(close,Dock.Right);
        heading.Children.Add(close);
        heading.Children.Add(Text("键位对照",23,Brushes.White,true));
        heading.Children.Add(new TextBlock
        {
            Text="VODKA   /   "+subtitle, FontSize=14, Foreground=quiet, VerticalAlignment=VerticalAlignment.Center,
            Margin=new Thickness(18,4,0,0)
        });
        var page=new StackPanel { Width=1012 };
        page.Children.Add(heading);
        if (guide!=null)
        {
            var hint=Text("/ 任选其一　　 + 同时按下　　 · 分隔不同动作",14,quiet);
            hint.HorizontalAlignment=HorizontalAlignment.Right;
            heading.Children.Add(hint);
            var columns=new UniformGrid { Columns=2 };
            foreach (var section in guide.Sections)
            {
                var content=new StackPanel();
                void Line(string name,string prompt,string keys,bool header=false)
                {
                    var line=new DockPanel { Height=header ? 29 : 23 };
                    Border Cell(TextBlock label,HorizontalAlignment alignment,double width=double.NaN) => new()
                    {
                        Width=width, Child=new Viewbox
                        {
                            Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly,
                            HorizontalAlignment=alignment, Child=label
                        }
                    };
                    line.Children.Add(Cell(Text(name,header ? 17 : 14,header ? accent : quiet,header),HorizontalAlignment.Left,165));
                    line.Children.Add(Cell(Text(prompt,14,header ? accent : quiet,header),HorizontalAlignment.Center,110));
                    line.Children.Add(Cell(Text(keys,header ? 14 : 15,header ? accent : Brushes.White,true),HorizontalAlignment.Right));
                    content.Children.Add(line);
                }
                Line(section.Title,"常见键鼠提示","当前按键",true);
                foreach (var row in section.Rows) Line(row.Name,row.Prompt,row.Keys);
                columns.Children.Add(new Border
                {
                    Margin=new Thickness(5), Background=Ink(33,48,51), CornerRadius=new CornerRadius(8),
                    Padding=new Thickness(16,12,16,12), Child=content
                });
            }
            page.Children.Add(columns);
        }
        var note=Text(guide?.Note ?? "键位文件暂时不可用。请在 F10 中保存键位，再按 F2 重新打开。",14,quiet);
        note.Margin=new Thickness(7,10,7,0);
        page.Children.Add(note);
        var frame=new Border
        {
            Padding=new Thickness(15,16,15,14), Background=new SolidColorBrush(Color.FromArgb(247,13,25,28)),
            BorderBrush=Ink(65,95,88), BorderThickness=new Thickness(1), CornerRadius=new CornerRadius(13), Child=page
        };
        TextBlock.SetFontFamily(frame,new FontFamily("Segoe UI, Microsoft YaHei UI"));
        return new Viewbox { Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly, Child=frame };
    }

    internal static void Fit(Viewbox panel,int width,int height,uint dpi)
    {
        double scale=dpi==0 ? 1 : dpi/96.0;
        panel.MaxWidth=Math.Max(1,width*0.94/scale);
        panel.MaxHeight=Math.Max(1,height*0.9/scale);
    }
}
