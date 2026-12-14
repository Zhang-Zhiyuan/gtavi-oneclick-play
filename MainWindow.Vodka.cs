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
    const string VodkaMissingGame = "请选择包含 " + LocalFiles.GameExe + " 的游戏本体目录。";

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
                ? "开启插帧会同时启用 DLSS 超分和 Reflex。社区 DLSS 使用 MFG-Unlocker。请在游戏前台按 F9 核对实际帧率，切到后台时插帧可能暂停。"
                : "此显卡可选择 FSR 2×。开启插帧会同时启用 DLSS 超分和 Reflex。");
        void UpdateNote() => VodkaFrameNote.Text = AspectHint(Value(VodkaResolutionBox),
            SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) + frameNote;
        VodkaResolutionBox.SelectionChanged += (_, _) => UpdateNote();
        VodkaFrameBox.SelectionChanged += (_, _) => { if (VodkaSelected) RefreshVodka(); };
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
        var offer = VodkaRuntime.PreferredOffer(vodkaOffer);
        bool bundled = offer != null && offer == Releases.BundledVodka;
        EngineCaption.Text = "本机 VODKA";
        ChannelCaption.Text = bundled ? "内置稳定版" : "官方稳定版";
        OnlineVersion.Text = offer?.Tag ?? (vodkaChecking != null ? "检查中…" : "待检查");
        CheckButton.ToolTip = "检查启动器和 VODKA 官方稳定版";
        string? issue = null;
        VodkaBuild? build = null;
        bool ready = false, damaged = false;
        try { var runtime = Vodka; runtime.ValidateLocation(RootBox.Text, GameBox.Text); build = runtime.ReadInstalled(out damaged); ready = runtime.Ready(build); }
        catch (Exception ex) { issue = ex.Message; }
        var card = VodkaCard;
        var unsupported = VodkaRuntime.Unsupported(card);
        bool gameFound = LocalFiles.GameExists(GameBox.Text);
        string? frameIssue = ready && build != null && card != null
            ? VodkaRuntime.FrameIssue(build, VodkaRuntime.FrameMode(Value(VodkaFrameBox), card)) : null;
        int compare = offer != null && build != null ? ReleaseInfo.CompareVersions(offer.Tag, build.Tag) : 0;
        bool conflict = offer != null && build != null && VodkaRuntime.DifferentArchive(build, offer);
        LocalVersion.Text = build?.Tag ?? (damaged ? "待修复" : "未安装");
        InstallButton.Content = conflict ? "校验值不同" : damaged ? "校验并修复" : build == null ? "一键部署" : compare > 0 ? "一键更新" : compare < 0 ? "本机版本较新" : "校验并修复";
        string note = conflict ? "同版本安装包的校验值不同，已保留本机版本。" :
            compare < 0 ? "保留本机较新的版本，可联网检查更新。" :
            damaged ? "安装记录损坏，可校验并修复。" :
            build == null ? (bundled ? "可部署内置引擎。" : "首次部署将下载 VODKA 官方稳定版。") :
            compare > 0 ? "更新将保留共享进度与 VODKA 键位。" :
            !ready ? "运行文件不完整，请先校验并修复。" : "";
        if (frameIssue != null)
            note += frameIssue + (conflict || compare < 0 ? "" : $"也可点击「{InstallButton.Content}」补齐组件。");
        if (!conflict && compare >= 0 && (!ready || compare > 0 || frameIssue != null)) note += "缺少的运行库需联网下载。";
        if (!gameFound) note += VodkaMissingGame;
        if (note.Length == 0) note = "已就绪。使用此引擎可继续共享存档中的进度。";
        string? checkStatus = vodkaChecking != null ? "正在检查 VODKA 官方发布。 " : vodkaError;
        ReleaseNote.Text = issue ?? unsupported ?? checkStatus + note;
        VodkaPanel.IsEnabled = !busy;
        CheckButton.IsEnabled = !busy && vodkaChecking == null && launcherChecking == null;
        InstallButton.IsEnabled = !busy && (vodkaChecking == null || bundled) && issue == null && unsupported == null && compare >= 0 && !conflict;
        SaveButton.IsEnabled = !busy && unsupported == null;
        PlayButton.IsEnabled = SaveButton.IsEnabled && issue == null && frameIssue == null && ready && gameFound;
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
        catch (Exception ex)
        {
            if (vodkaChecking == operation && !closing && VodkaSelected)
            {
                vodkaOffer = null;
                vodkaChecked = default;
                vodkaError = "检查 VODKA 失败。" + ex.Message + " ";
            }
        }
        finally { if (vodkaChecking == operation) { vodkaChecking = null; if (!closing) Refresh(); } }
    }
    async Task DeployVodka()
    {
        if (VodkaRuntime.Unsupported(VodkaCard) is {} error) { Status(error, true); return; }
        // Pin the version displayed when clicked, even if GitHub is still responding.
        var known = VodkaRuntime.PreferredOffer(vodkaOffer);
        if (vodkaChecking is {} pending)
        {
            if (known == null || known != Releases.BundledVodka) return;
            vodkaChecking = null;
            pending.Cancel();
        }
        await Work(async (progress, ct) => {
            var runtime = Vodka;
            string larp = RootBox.Text, game = GameBox.Text;
            var card = VodkaCard!;
            StorePreferences(saveVodka:true);
            var offer = await Task.Run(() => runtime.Install(known, larp, game, card, progress, ct), ct);
            if (known == null && offer != null) { vodkaOffer = offer; vodkaChecked = DateTimeOffset.UtcNow; vodkaError = null; }
            progress.Report(new("正在连接两套引擎的存档…"));
            await Task.Run(() => SharedSaves.Connect(larp, runtime, game, ct), ct);
        }, "", true, () => "VODKA 和所需运行库已通过校验。" + (LocalFiles.GameExists(GameBox.Text) ? "可以启动游戏。" : VodkaMissingGame));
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
