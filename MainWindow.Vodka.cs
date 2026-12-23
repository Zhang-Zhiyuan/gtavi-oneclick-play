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
        Choose(EngineBox, "larp");
        string parent = Path.IsPathFullyQualified(RootBox.Text) ? Path.GetDirectoryName(RootBox.Text) ?? releases.Home : releases.Home;
        VodkaRootBox.Text = string.IsNullOrWhiteSpace(prefs.VodkaRoot) ? Path.Combine(parent, "Vodka") : prefs.VodkaRoot;
    }

    string EngineRoot => VodkaSelected ? VodkaRootBox.Text : RootBox.Text;
    string larpKeyboardNote = "";
    bool switchingEngines, loadingPicture, vodkaReady, vodkaTrainerSupported;
    sealed record EngineDraft(Picture Edits, Picture? Disk, Dictionary<string,string> Details,
        Dictionary<string,string> DetailChanges, string Console, string Input, string Monitor, string Side, string? Error);
    readonly Dictionary<bool, EngineDraft> drafts = new();

    void PreviewKeys_Expanded(object sender, RoutedEventArgs e)
    {
        try
        {
            var root = LocalFiles.BasePath(RootBox.Text);
            KeyList.Text = VodkaBindings.Preview(root, VodkaSelected ? Vodka : null, Value(Input), FollowLarpKeys.IsChecked == true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            KeyList.Text = "无法预览键位。" + ex.Message;
        }
    }

    void ShowKeyboardNote()
    {
        KeyPreview.IsExpanded = false;
        var mode = Value(Input);
        KeyPreview.Visibility = mode == "pad" ? Visibility.Collapsed : Visibility.Visible;
        var style = Game.PromptStyle(mode, Value(ButtonPrompts));
        PromptNote.Text = mode == "pad"
            ? $"仅手柄模式显示 {(style == "playstation" ? "PlayStation" : "Xbox")} 图标。要在游戏中切换键鼠和手柄，请改选「自动识别键鼠和手柄」后重新启动游戏。"
            : style switch
            {
                "xbox" => "键鼠和手柄均可用，固定显示 Xbox 按键。选择「自动跟随输入」可让提示随设备切换。",
                "playstation" => "键鼠和手柄均可用，固定显示 PlayStation 符号。选择「自动跟随输入」可让提示随设备切换。",
                "keys" => "键鼠和手柄均可用，固定显示键鼠提示。选择「自动跟随输入」可让提示随设备切换。",
                _ => "游戏中推摇杆切到手柄，松开摇杆和扳机后移动鼠标或按键切回键鼠。按键提示自动跟随。"
            };
        FollowLarpKeys.Visibility = VodkaSelected ? Visibility.Visible : Visibility.Collapsed;
        FollowLarpKeys.IsEnabled = mode != "pad";
        VodkaGuide.Visibility = VodkaSelected && mode != "pad" ? Visibility.Visible : Visibility.Collapsed;
        KeyboardNote.Visibility = VodkaSelected || mode == "mnk" ? Visibility.Visible : Visibility.Collapsed;
        KeyboardNote.Text = !VodkaSelected ? larpKeyboardNote : mode == "pad"
            ? "仅使用手柄。切回键鼠或自动识别后，继续使用之前选择的键位。"
            : FollowLarpKeys.IsChecked == true
                ? "跟随 LARP 键位，保留 VODKA 鼠标灵敏度。同一个游戏图标可能对应不同操作。展开下方对照，按场景查看当前按键。"
                : "使用 VODKA 独立键位。F10 → Key bindings（旧版为 Controls）可改键，F6 锁定或释放鼠标。";
    }

    void SwitchEngineFields()
    {
        bool target = VodkaSelected;
        drafts[!target] = new(PictureFromControls(), savedPicture, new(loadedDetails), DetailEdits(),
            Value(ConsoleMode), Value(Input), Value(MonitorMode), Value(MonitorSide), settingsError);
        switchingEngines = true;
        try
        {
            Fps.ItemsSource = target
                ? new[] { VodkaProfile.DefaultFps, "20" }.Concat(FrameRates.Presets).ToArray()
                : FrameRates.Presets;
            LarpCrashNote.Text = $"可读取当前 {(target ? "VODKA" : "LarpCity")} 目录下的最近一次异常记录。";
            SensorPreview.Visibility = Visibility.Collapsed;
            ShowRecommendation();
            if (drafts.TryGetValue(target, out var draft))
            {
                settingsError = draft.Error;
                ShowPicture(draft.Edits);
                savedPicture = draft.Disk;
                loadedDetails.Clear();
                foreach (var (key, value) in draft.Details)
                {
                    loadedDetails[key] = value;
                    Choose(detailBoxes[key], draft.DetailChanges.GetValueOrDefault(key, value));
                }
                Choose(ConsoleMode, draft.Console);
                Choose(Input, draft.Input);
                Choose(MonitorMode, draft.Monitor);
                Choose(MonitorSide, draft.Side);
                if (!target) LoadOffer();
                RefreshAfterGame();
            }
            else LoadVodkaFields();
            ShowKeyboardNote();
            UpdateConsoleNote();
            MatchPreset();
            LoadTrainerState(keepChoice: true);
        }
        finally { switchingEngines = false; }
    }

    void LoadVodkaFields()
    {
        settingsError = null;
        try
        {
            Vodka.ValidateLocation(RootBox.Text, GameBox.Text);
            ShowPicture(VodkaProfile.Load(EngineRoot, prefs, VodkaCard));
            savedPicture = loadedPicture;
            ShowDetails(EngineRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            savedPicture = null;
            settingsError = "无法读取 VODKA 设置。" + ex.Message;
            ShowPicture(new("auto","default","default","off","fsr","default","default","default",VodkaProfile.DefaultFps));
            loadedDetails.Clear();
            foreach (var (key, box) in detailBoxes) { Choose(box, "default"); loadedDetails[key] = "default"; }
        }
        Choose(ConsoleMode, prefs.VodkaConsole == "series-x" ? "series-x" : "series-s");
        string input = prefs.VodkaInput ?? prefs.Input;
        Choose(Input, input is "pad" or "mnk" ? input : "auto");
        Choose(MonitorMode, PerformanceMode.Normalize(prefs.VodkaPerformanceHud ?? prefs.PerformanceHud));
        Choose(MonitorSide, (prefs.VodkaHudOnLeft ?? prefs.HudOnLeft) ? "left" : "right");
        MatchPreset();
    }

    void SaveVodkaSettings()
    {
        if (VodkaRuntime.Unsupported(VodkaCard) is {} error) throw new IOException(error);
        RefreshGameSettings(EngineRoot);
        if (savedPicture == null || settingsError != null) throw new IOException(settingsError ?? "无法读取 VODKA 画面设置。");
        var picture = ReadPicture();
        var next = ReadPreferences(saveVodka:true);
        VodkaProfile.Store(Vodka, next, preferencesFolder, savedPicture, picture, DetailEdits(), () => StoreGameProfile(next));
        prefs = next;
        LoadVodkaFields();
        ShowGameLanguage();
    }

    async void Engine_Changed(object sender, SelectionChangedEventArgs e)
    {
        checking?.Cancel();
        vodkaChecking?.Cancel();
        SwitchEngineFields();
        Refresh();
        if (Tabs.SelectedItem != SavesTab)
        {
            bool ready = VodkaSelected ? vodkaReady : currentVersion != null && !needsRepair;
            if (!ready || !LocalFiles.GameExists(GameBox.Text)) Tabs.SelectedItem = InstallationTab;
            else if (Tabs.SelectedItem == InstallationTab) Tabs.SelectedItem = GraphicsTab;
        }
        try { StorePreferences(); } catch (Exception ex) { Status(ex.Message, true); return; }
        Status(VodkaSelected ? "已切换至 VODKA。操作方式和故事模式修改器在「启动与监控 · 修改器」。" : "已切换至 LarpCity。");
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
        bool olderRadeon = card?.Platform == GpuPlatform.Amd && build != null && ReleaseInfo.CompareVersions(build.Tag, "v0.7.1") < 0;
        string? frameIssue = ready && build != null && card != null
            ? VodkaRuntime.FrameIssue(build, VodkaRuntime.FrameMode(VodkaProfile.FrameOption(PictureFromControls()), card)) : null;
        int compare = offer != null && build != null ? ReleaseInfo.CompareVersions(offer.Tag, build.Tag) : 0;
        bool conflict = offer != null && build != null && VodkaRuntime.DifferentArchive(build, offer);
        LocalVersion.Text = build?.Tag ?? (damaged ? "待修复" : "未安装");
        InstallButton.Content = conflict ? "校验值不同" : damaged ? "校验并修复" : build == null ? "一键部署" : compare > 0 ? "一键更新" : compare < 0 ? "本机版本较新" : "校验并修复";
        string note = conflict ? "同版本安装包的校验值不同，已保留本机版本。" :
            compare < 0 ? "保留本机较新的版本，可联网检查更新。" :
            damaged ? "安装记录损坏，可校验并修复。" :
            build == null ? (bundled ? "可部署内置引擎。" : "首次部署将下载 VODKA 官方稳定版。") :
            compare > 0 ? "更新保留进度和键位。" + (VodkaRuntime.ReusesShaderCache(build, offer!)
                ? "将复用兼容缓存，变化部分按需编译。" : "首次启动可能重新编译，旧缓存随还原版本保留。") :
            !ready ? "运行文件不完整，请先校验并修复。" : "";
        if (frameIssue != null)
            note += frameIssue + (conflict || compare < 0 ? "" : $"也可点击「{InstallButton.Content}」补齐组件。");
        if (!conflict && compare >= 0 && (!ready || compare > 0 || frameIssue != null)) note += "缺少的运行库需联网下载。";
        if (olderRadeon) note += "Radeon 请先更新至 VODKA v0.7.1 或更高版本。";
        if (!gameFound) note += VodkaMissingGame;
        if (note.Length == 0) note = "已就绪。使用此引擎可继续共享存档中的进度。";
        string? checkStatus = vodkaChecking != null ? "正在检查 VODKA 官方发布。 " : vodkaError;
        vodkaReady = ready;
        vodkaTrainerSupported = ready && build != null && VodkaRuntime.SupportsTrainer(build);
        ReleaseNote.Text = issue ?? unsupported ?? settingsError ?? checkStatus + note;
        VodkaOfflineButton.Content = "部署内置 " + (Releases.BundledVodka?.Tag ?? "稳定版");
        VodkaOfflineButton.IsEnabled = issue == null && unsupported == null && Releases.BundledVodka is {} pin &&
            (build == null || (ReleaseInfo.CompareVersions(build.Tag, pin.Tag) <= 0 && !VodkaRuntime.DifferentArchive(build, pin)));
        VodkaZipButton.IsEnabled = issue == null && unsupported == null && offer != null && !conflict && compare >= 0;
        var prior = issue == null && build != null ? Vodka.Previous(build) : null;
        VodkaRollbackButton.IsEnabled = prior != null;
        VodkaRollbackNote.Text = prior == null ? "更新后保留上一份已校验的运行版本。" : $"可还原至 {prior.Tag}，保留共享进度、画面和按键。";
        VodkaReviewButton.IsEnabled = ready;
        RefreshTrainer();
        VodkaPanel.IsEnabled = !busy;
        CheckButton.IsEnabled = !busy && vodkaChecking == null && launcherChecking == null;
        InstallButton.IsEnabled = !busy && (vodkaChecking == null || bundled) && issue == null && unsupported == null && compare >= 0 && !conflict;
        SaveButton.IsEnabled = !busy && unsupported == null && issue == null && settingsError == null && build != null;
        PlayButton.IsEnabled = SaveButton.IsEnabled && issue == null && frameIssue == null && ready && gameFound && !olderRadeon;
        RefreshLauncher();
    }
    async Task CheckVodka(bool automatic)
    {
        // A 451 also has a short cooldown. Manual checks always run immediately.
        if (automatic && LauncherUpdate.Recent(vodkaChecked)) return;
        vodkaChecking?.Cancel();
        using var operation = new CancellationTokenSource();
        vodkaChecking = operation;
        Refresh();
        try
        {
            // Release discovery is independent of the current install location.
            var found = await new VodkaRuntime(releases.Home, releases.Feed).Latest(operation.Token);
            if (vodkaChecking == operation && !closing && VodkaSelected)
            { vodkaOffer = found; vodkaError = null; vodkaChecked = DateTimeOffset.UtcNow; if (!busy) Status("已检查 VODKA 官方发布。"); }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (vodkaChecking == operation && !closing && VodkaSelected)
            {
                vodkaOffer = null;
                bool restricted = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.UnavailableForLegalReasons };
                vodkaChecked = restricted ? DateTimeOffset.UtcNow : default;
                vodkaError = restricted ? "VODKA 官方发布页访问受限（HTTP 451），未能确认最新版本。" :
                    "检查 VODKA 失败。" + ex.Message + " ";
            }
        }
        finally { if (vodkaChecking == operation) { vodkaChecking = null; if (!closing) Refresh(); } }
    }
    async Task DeployVodka(GitHubAsset? pinned = null, string? archive = null)
    {
        if (VodkaRuntime.Unsupported(VodkaCard) is {} error) { Status(error, true); return; }
        // Pin the version displayed when clicked, even if GitHub is still responding.
        var known = pinned ?? VodkaRuntime.PreferredOffer(vodkaOffer);
        if (vodkaChecking is {} pending)
        {
            if (known == null || known != Releases.BundledVodka) return;
            vodkaChecking = null;
            pending.Cancel();
        }
        await Work(async (progress, ct) => {
            var runtime = Vodka;
            string larp = RootBox.Text, game = GameBox.Text;
            var selected = VodkaKeyboardRequest();
            var card = VodkaCard!;
            StorePreferences();
            var offer = await Task.Run(() => runtime.Install(known, larp, game, card, progress, ct, archive, prefs.VodkaAutoClean), ct);
            if (known == null && offer != null) { vodkaOffer = offer; vodkaChecked = DateTimeOffset.UtcNow; vodkaError = null; }
            progress.Report(new("正在连接两套引擎的存档…"));
            await Task.Run(() => SharedSaves.Connect(larp, runtime, game, ct), ct);
            await Task.Run(() => VodkaBindings.Refresh(selected, runtime), ct);
            if (settingsError != null) LoadVodkaFields();
            else RefreshGameSettings(EngineRoot);
        }, "", true, () => "VODKA 和所需运行库已通过校验。" + (LocalFiles.GameExists(GameBox.Text) ? "可以启动游戏。" : VodkaMissingGame));
    }
    async void VodkaOffline_Click(object sender, RoutedEventArgs e)
    {
        if (Releases.BundledVodka is {} bundled) await DeployVodka(bundled);
    }

    async void VodkaZip_Click(object sender, RoutedEventArgs e)
    {
        var offer = VodkaRuntime.PreferredOffer(vodkaOffer);
        if (offer == null) return;
        var dialog = new OpenFileDialog { Filter = "VODKA 完整包|*.zip", Title = $"选择官方 VODKA {offer.Tag} 完整包" };
        if (dialog.ShowDialog(this) == true) await DeployVodka(offer, dialog.FileName);
    }

    void VodkaPage_Click(object sender, RoutedEventArgs e) => OpenWebsite(VodkaRuntime.Repository + "/releases");

    // Updating or rolling back can refresh keys using the current choices,
    // without committing an unrelated draft to the launcher's preferences.
    Preferences VodkaKeyboardRequest()
    {
        var selected = ReadPreferences();
        selected.VodkaInput = Value(Input);
        selected.VodkaFollowLarpKeys = FollowLarpKeys.IsChecked == true;
        return selected;
    }

    async void VodkaRollback_Click(object sender, RoutedEventArgs e)
    {
        var runtime = Vodka;
        var selected = VodkaKeyboardRequest();
        await Work((progress, ct) => Task.Run(() =>
        {
            runtime.Restore(progress, ct, selected.VodkaAutoClean);
            VodkaBindings.Refresh(selected, runtime);
        }, ct),
            "已还原 VODKA，游戏进度和设置已保留。", true);
    }

    void VodkaAutoClean_Click(object sender, RoutedEventArgs e)
    {
        bool previous = prefs.VodkaAutoClean;
        try
        {
            prefs.VodkaAutoClean = VodkaAutoClean.IsChecked == true;
            prefs.Store(preferencesFolder);
            Status(prefs.VodkaAutoClean ? "已开启 VODKA 旧版缓存清理。" : "已关闭 VODKA 旧版缓存清理。");
        }
        catch (Exception ex)
        {
            VodkaAutoClean.IsChecked = prefs.VodkaAutoClean = previous;
            Status(ex.Message, true);
        }
    }

    async void VodkaReview_Click(object sender, RoutedEventArgs e)
    {
        var runtime = Vodka;
        string result = "";
        await Work(async (progress, ct) =>
        {
            progress.Report(new("正在核对 VODKA 历史缓存的归属和格式…"));
            var preview = await Task.Run(() => runtime.ReviewCaches(ct), ct);
            if (preview.Count == 0) { result = "未发现可安全清理的 VODKA 旧缓存。"; return; }
            result = $"可清理 {preview.Count:N0} 个文件，共 {preview.Size}。";
            if (MessageBox.Show(this, result + "保留当前版与回退版缓存。现在清理吗？", "清理 VODKA 历史缓存",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            result = (await Task.Run(() => runtime.ReviewCaches(ct, preview), ct)).CleanedText;
        }, "", true, () => result);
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
            VodkaRootBox.Text = runtime.Root; LoadVodkaFields(); StorePreferences(); Refresh();
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }
}
