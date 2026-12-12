using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace LarpManager;

public partial class MainWindow
{
    GitHubAsset? vodkaOffer;
    CancellationTokenSource? vodkaChecking;
    DateTimeOffset vodkaChecked;
    string? vodkaError;
    bool VodkaSelected => Value(EngineBox) == "vodka";
    GraphicsCard? VodkaCard => VodkaRuntime.Card(cards);
    VodkaRuntime Vodka => new(VodkaRootBox.Text, releases.Feed);

    void SetupEngines()
    {
        Set(EngineBox, ("larp","LarpCity"), ("vodka","VODKA"));
        Choose(EngineBox, prefs.Engine == "vodka" ? "vodka" : "larp");
        string parent = Path.IsPathFullyQualified(RootBox.Text) ? Path.GetDirectoryName(RootBox.Text) ?? releases.Home : releases.Home;
        VodkaRootBox.Text = string.IsNullOrWhiteSpace(prefs.VodkaRoot) ? Path.Combine(parent, "Vodka") : prefs.VodkaRoot;
        Set(VodkaConsoleBox, ("series-s","Xbox Series S"), ("series-x","Xbox Series X"));
        Choose(VodkaConsoleBox, prefs.VodkaConsole == "series-x" ? "series-x" : "series-s");
        Set(VodkaResolutionBox, ("auto","沿用游戏设置"), ("ultrawide","超宽屏 · 显示器原生"));
        foreach (string size in VodkaRuntime.Resolutions) Set(VodkaResolutionBox, (size,size.Replace("x"," × ")));
        Choose(VodkaResolutionBox, VodkaRuntime.Resolutions.Contains(prefs.VodkaResolution) || prefs.VodkaResolution == "ultrawide"
            ? prefs.VodkaResolution : "auto");
        Set(VodkaFrameBox, ("off","关闭"));
        var card = VodkaCard;
        int limit = card == null ? 0 : Hardware.NativeDlssLimit(card.Name);
        if (limit > 0)
            for (int i = 2; i <= Math.Min(limit, 4); i++) Set(VodkaFrameBox, ("native"+i, $"NVIDIA 官方 DLSS {i}×"));
        else if (card != null)
        {
            Set(VodkaFrameBox, ("fsr2","FSR 2×"));
            if (Hardware.SupportsCommunityDlssFg(card.Name))
                for (int i = 2; i <= 4; i++) Set(VodkaFrameBox, ("community"+i, $"社区 DLSS {i}×"));
        }
        Choose(VodkaFrameBox, card == null ? "off" : VodkaRuntime.FrameMode(prefs.VodkaFrames, card));
        string frameNote = VodkaRuntime.Unsupported(card) ?? (limit > 0
            ? "这块显卡使用 NVIDIA 官方 Streamline 插帧。开启插帧会同时启用 DLSS 超分和 Reflex。"
            : card != null && Hardware.SupportsCommunityDlssFg(card.Name)
                ? "开启插帧会同时启用 DLSS 超分和 Reflex。社区 DLSS 使用 VODKA 上游的 MFG-Unlocker，实际可用倍率取决于显卡和驱动。"
                : "此显卡可选择 FSR 2×。开启插帧会同时启用 DLSS 超分和 Reflex。");
        void UpdateNote() => VodkaFrameNote.Text = AspectHint(Value(VodkaResolutionBox),
            SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) + frameNote;
        VodkaResolutionBox.SelectionChanged += (_, _) => UpdateNote();
        UpdateNote();
    }
    async void Engine_Changed(object sender, SelectionChangedEventArgs e)
    {
        checking?.Cancel();
        vodkaChecking?.Cancel();
        Refresh();
        try { StorePreferences(); } catch (Exception ex) { Status(ex.Message, true); return; }
        Status(VodkaSelected ? "已切换至 VODKA。" : "已切换至 LarpCity。");
        if (!VodkaSelected) RefreshAfterGame();
        if (Tabs.SelectedItem == SavesTab) await ReadSavesAsync();
        if (networkOnLoad) await CheckUpdates(automatic:true);
    }
    void RefreshVodka()
    {
        EngineCaption.Text = "本机 VODKA";
        ChannelCaption.Text = "官方稳定版";
        OnlineVersion.Text = vodkaOffer?.Tag ?? (vodkaChecking != null ? "检查中…" : "待检查");
        CheckButton.ToolTip = "检查启动器和 VODKA 官方稳定版";
        string? issue = null;
        VodkaBuild? build = null;
        bool ready = false, damaged = false;
        try { var runtime = Vodka; runtime.ValidateLocation(RootBox.Text, GameBox.Text); build = runtime.ReadInstalled(out damaged); ready = runtime.Ready(build); }
        catch (Exception ex) { issue = ex.Message; }
        var unsupported = VodkaRuntime.Unsupported(VodkaCard);
        int compare = vodkaOffer != null && build != null ? ReleaseInfo.CompareVersions(vodkaOffer.Tag, build.Tag) : 0;
        LocalVersion.Text = build?.Tag ?? (damaged ? "待修复" : "未安装");
        InstallButton.Content = damaged ? "校验并修复" : build == null ? "一键部署" : compare > 0 ? "一键更新" : compare < 0 ? "本机版本较新" : "校验并修复";
        ReleaseNote.Text = issue ?? unsupported ?? vodkaError ?? (vodkaChecking != null ? "正在检查 VODKA 官方发布…" :
            damaged ? "安装记录损坏，可校验并修复。" : build == null ? "首次部署会从 VODKA 官方 Release 下载 Windows x64 版。" : !ready ? "运行文件不完整，请先校验并修复。" :
            compare > 0 ? "可以更新 VODKA。共享进度和本引擎的键位会保留。" : "已就绪。使用此引擎可继续共享存档中的进度。");
        VodkaPanel.IsEnabled = !busy;
        CheckButton.IsEnabled = !busy && vodkaChecking == null && launcherChecking == null;
        InstallButton.IsEnabled = !busy && vodkaChecking == null && issue == null && unsupported == null && compare >= 0;
        SaveButton.IsEnabled = !busy && unsupported == null;
        PlayButton.IsEnabled = SaveButton.IsEnabled && issue == null && ready && LocalFiles.GameExists(GameBox.Text);
        RefreshLauncher();
    }
    async Task CheckVodka(bool automatic)
    {
        if (automatic && vodkaOffer != null && LauncherUpdate.Recent(vodkaChecked)) return;
        vodkaChecking?.Cancel();
        using var operation = new CancellationTokenSource();
        vodkaChecking = operation;
        vodkaError = null;
        Refresh();
        try
        {
            // Release discovery is independent of the current install location.
            var found = await new VodkaRuntime(releases.Home, releases.Feed).Latest(operation.Token);
            if (vodkaChecking == operation && !closing && VodkaSelected)
            { vodkaOffer = found; vodkaChecked = DateTimeOffset.UtcNow; if (!busy) Status("已检查 VODKA 官方发布。"); }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex) { if (vodkaChecking == operation && !closing && VodkaSelected) vodkaError = "检查 VODKA 失败。" + ex.Message; }
        finally { if (vodkaChecking == operation) { vodkaChecking = null; if (!closing) Refresh(); } }
    }
    async Task DeployVodka()
    {
        if (VodkaRuntime.Unsupported(VodkaCard) is {} error) { Status(error, true); return; }
        await Work(async (progress, ct) => {
            var runtime = Vodka;
            string larp = RootBox.Text, game = GameBox.Text;
            var card = VodkaCard!;
            StorePreferences(saveVodka:true);
            var known = vodkaOffer;
            var offer = await Task.Run(() => runtime.Install(known, larp, game, card, progress, ct), ct);
            if (known == null && offer != null) { vodkaOffer = offer; vodkaChecked = DateTimeOffset.UtcNow; vodkaError = null; }
            progress.Report(new("正在连接两套引擎的存档…"));
            await Task.Run(() => SharedSaves.Connect(larp, runtime, game, ct), ct);
        }, "VODKA 和所需运行库已通过校验，可以启动游戏。", true);
    }
    void VodkaRoot_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFolderDialog { Title = "选择空目录或本启动器部署的 VODKA 目录" };
            if (Directory.Exists(VodkaRootBox.Text)) dialog.InitialDirectory = VodkaRootBox.Text;
            if (dialog.ShowDialog(this) != true) return;
            var runtime = new VodkaRuntime(dialog.FolderName, releases.Feed);
            runtime.ValidateLocation(RootBox.Text, GameBox.Text);
            VodkaRootBox.Text = runtime.Root; StorePreferences(); Refresh();
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }
}
