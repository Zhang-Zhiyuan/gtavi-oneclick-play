using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LarpManager;

public partial class MainWindow
{
    bool changingPreset;
    GraphicsPreset? recommendedPreset;
    GraphicsCard? TargetCard => VodkaSelected ? VodkaCard : cards.FirstOrDefault(card => card.Platform == TargetPlatform);
    GraphicsPreset? SelectedPreset => GraphicsPreset.All.FirstOrDefault(p => p.Tier.ToString() == Value(PresetBox));

    void SetupPresets()
    {
        Set(PresetBox, ("custom", "自定义"));
        foreach (var preset in GraphicsPreset.All) Set(PresetBox, (preset.Tier.ToString(),preset.Label));
        SetBudgetChoices(allow1500:true);
    }

    void SetBudgetChoices(bool allow1500)
    {
        StreamBudget.Items.Clear();
        Set(StreamBudget, ("default","使用主机配置的默认预算"));
        foreach (var mb in new[] {"1500","2000","2500","3000","3977","6236"})
            if (allow1500 || mb != "1500") Set(StreamBudget,(mb,mb+" MiB"));
    }

    void WatchPresets()
    {
        PresetBox.SelectionChanged += (_,_) =>
        {
            if (!switchingEngines && !changingPreset && SelectedPreset is {} preset) ApplyPreset(preset);
        };
        GraphicsFields.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_,e) =>
        {
            if (!switchingEngines && !changingPreset && e.OriginalSource != PresetBox) MatchPreset();
        }));
    }

    void ShowRecommendation()
    {
        var card=TargetCard;
        recommendedPreset=GraphicsPreset.Recommend(card);
        RecommendButton.IsEnabled=recommendedPreset!=null;
        PresetNote.Text=recommendedPreset==null ? "可手动选择预设。套用后可继续微调，保存时生效。" :
            $"本机推荐「{recommendedPreset.Label}」。套用预设会保留基础帧率上限，保存时生效。";
    }

    void Recommend_Click(object sender, RoutedEventArgs e)
    {
        if (recommendedPreset!=null) ApplyPreset(recommendedPreset);
    }

    void ApplyPreset(GraphicsPreset preset)
    {
        if (!VodkaSelected) nvidiaSelection = null;
        changingPreset=true;
        try
        {
            ShowPicture(preset.CreatePicture(TargetCard,Fps.Text.Trim()));
            Choose(ConsoleMode,preset.ConsoleMode);
            UpdateConsoleNote();
            foreach (var (key,value) in preset.Details) Choose(detailBoxes[key],value);
            Choose(PresetBox,preset.Tier.ToString());
        }
        finally { changingPreset=false; }
        if (initialized) Status($"已套用「{preset.Label}」，点击「保存设置」或「保存并启动游戏」生效。");
    }

    void MatchPreset()
    {
        var picture=ReadPicture(false);
        var match=GraphicsPreset.All.FirstOrDefault(p =>
        {
            if (p.ConsoleMode!=Value(ConsoleMode)) return false;
            var target=ForDisplay(p.CreatePicture(TargetCard,picture.Fps));
            if (picture.FrameGeneration=="off") target=target with { Generator=picture.Generator };
            return target==picture && p.Details.All(pair=>Value(detailBoxes[pair.Key])==pair.Value);
        });
        changingPreset=true;
        try { Choose(PresetBox,match?.Tier.ToString() ?? "custom"); }
        finally { changingPreset=false; }
    }
}
