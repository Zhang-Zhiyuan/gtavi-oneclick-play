using System.Net;
using System.Net.Http;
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
    string EngineKey => VodkaRuntime.IsAlternate(Value(EngineBox)) ? Value(EngineBox) : "larp";
    bool VodkaSelected => EngineKey != "larp";
    string RuntimeKey => VodkaSelected ? EngineKey : "vodka";
    string EngineName => VodkaSelected ? VodkaRuntime.NameFor(RuntimeKey) : "LarpCity";
    bool LocalPackageOnly => VodkaRuntime.IsLocalOnly(RuntimeKey);
    bool UsesVodkaKeys => VodkaRuntime.UsesVodkaKeys(EngineKey);
    bool ContinuedNative => EngineKey == "continued" && Value(RendererBox) == "native";
    EnginePreferences EngineSettings => prefs.Profile(RuntimeKey);
    string previousEngine = "larp";
    readonly Dictionary<string, (GitHubAsset? Offer, DateTimeOffset Time, string? Error)> releaseChecks = new();
    GraphicsCard? VodkaCard => VodkaRuntime.Card(cards);
    VodkaRuntime Vodka => new(VodkaRootBox.Text, releases.Feed, RuntimeKey);
    const string VodkaMissingGame = "请选择包含 " + LocalFiles.GameExe + " 的游戏本体目录。";

    void SetupEngines()
    {
        Set(EngineBox, ("larp","LarpCity"), ("vodka","VODKA · 原版"), ("continued","Vodka Continued"),
            ("reborn","Vodka Reborn"), ("anachronic","Anachronic"), ("clancy","Clancy"), ("lmb","LMB"),
            ("tequila","TEQUILA · 旧版"), ("emu","EMU-XBOX · 旧版"));
        Choose(EngineBox, "larp");
        Set(RendererBox, ("legacy","Legacy · 经典"), ("native","Native · 原生"));
        Choose(RendererBox, prefs.ContinuedNative ? "native" : "legacy");
        RendererBox.SelectionChanged += (_, _) =>
        {
            if (!initialized || EngineKey != "continued" || switchingEngines) return;
            LoadTrainerState(keepChoice: true);
            Refresh();
        };
        SetEngineRoot();
    }
    void SetEngineRoot()
    {
        string parent = Path.IsPathFullyQualified(RootBox.Text) ? Path.GetDirectoryName(RootBox.Text) ?? releases.Home : releases.Home;
        var profile = EngineSettings;
        VodkaRootBox.Text = string.IsNullOrWhiteSpace(profile.VodkaRoot)
            ? Path.Combine(parent, RuntimeKey == "vodka" ? "Vodka" : EngineName) : profile.VodkaRoot;
        FollowLarpKeys.IsChecked = profile.VodkaFollowLarpKeys;
        VodkaGuide.IsChecked = profile.VodkaKeyGuideEnabled;
    }

    string EngineRoot => VodkaSelected ? VodkaRootBox.Text : RootBox.Text;
    string larpKeyboardNote = "";
    bool switchingEngines, loadingPicture, vodkaReady, vodkaTrainerSupported, vodkaNeedsPreparation;
    sealed record EngineDraft(Picture Edits, Picture? Disk, Dictionary<string,string> Details,
        Dictionary<string,string> DetailChanges, string Console, string Input, string Monitor, string Side, string? Error,
        bool FollowKeys, bool Guide);
    readonly Dictionary<string, EngineDraft> drafts = new();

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
        VodkaGuide.Visibility = UsesVodkaKeys && mode != "pad" ? Visibility.Visible : Visibility.Collapsed;
        KeyboardNote.Visibility = VodkaSelected || mode == "mnk" ? Visibility.Visible : Visibility.Collapsed;
        KeyboardNote.Text = !VodkaSelected ? larpKeyboardNote : mode == "pad"
            ? "仅使用手柄。切回键鼠或自动识别后，继续使用之前选择的键位。"
            : !UsesVodkaKeys ? (FollowLarpKeys.IsChecked == true
                ? "启动时同步 LarpCity 的 controls.ini，载具等操作以当前引擎支持的键位为准。"
                : "使用独立 controls.ini，可在游戏内按 F10 调整。")
            : FollowLarpKeys.IsChecked == true
                ? $"跟随 LARP 键位，保留 {EngineName} 鼠标灵敏度。同一个游戏图标可能对应不同操作。展开下方对照，按场景查看当前按键。"
                : EngineKey == "reborn" ? "使用 Vodka Reborn 独立键位。暂停游戏后打开 Vodka Reborn 调整设置。"
                : $"使用 {EngineName} 独立键位。F10 → Key bindings（旧版为 Controls）可改键，F6 锁定或释放鼠标。";
    }

    void SwitchEngineFields()
    {
        bool target = VodkaSelected;
        drafts[previousEngine] = new(PictureFromControls(), savedPicture, new(loadedDetails), DetailEdits(),
            Value(ConsoleMode), Value(Input), Value(MonitorMode), Value(MonitorSide), settingsError,
            FollowLarpKeys.IsChecked == true, VodkaGuide.IsChecked == true);
        switchingEngines = true;
        try
        {
            if (previousEngine != "larp")
                releaseChecks[previousEngine] = (vodkaOffer, vodkaChecked, vodkaError);
            vodkaChecking?.Cancel();
            vodkaChecking = null;
            (vodkaOffer, vodkaChecked, vodkaError) = releaseChecks.GetValueOrDefault(RuntimeKey);
            previousEngine = EngineKey;
            RendererPanel.Visibility = EngineKey == "continued" ? Visibility.Visible : Visibility.Collapsed;
            SetEngineRoot();
            Fps.ItemsSource = target
                ? new[] { VodkaProfile.DefaultFps, "20" }.Concat(FrameRates.Presets).ToArray()
                : FrameRates.Presets;
            LarpCrashNote.Text = $"可读取当前 {EngineName} 目录下的最近一次异常记录。";
            SensorPreview.Visibility = Visibility.Collapsed;
            ShowRecommendation();
            if (drafts.TryGetValue(EngineKey, out var draft))
            {
                settingsError = draft.Error;
                FollowLarpKeys.IsChecked = draft.FollowKeys;
                VodkaGuide.IsChecked = draft.Guide;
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

    void ValidateVodkaLocation(VodkaRuntime runtime)
    {
        prefs.ValidateEngineRoot(runtime.Engine, runtime.Root);
        runtime.ValidateLocation(RootBox.Text, GameBox.Text);
    }

    void LoadVodkaFields()
    {
        settingsError = null;
        try
        {
            ValidateVodkaLocation(Vodka);
            ShowPicture(VodkaProfile.Load(EngineRoot, EngineSettings, VodkaCard, RuntimeKey));
            savedPicture = loadedPicture;
            ShowDetails(EngineRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            savedPicture = null;
            settingsError = $"无法读取 {EngineName} 设置。" + ex.Message;
            ShowPicture(new("auto","default","default","off","fsr","default","default","default",VodkaProfile.DefaultFps));
            loadedDetails.Clear();
            foreach (var (key, box) in detailBoxes) { Choose(box, "default"); loadedDetails[key] = "default"; }
        }
        Choose(ConsoleMode, EngineSettings.VodkaConsole == "series-x" ? "series-x" : "series-s");
        string input = EngineSettings.VodkaInput ?? prefs.Input;
        Choose(Input, input is "pad" or "mnk" ? input : "auto");
        Choose(MonitorMode, PerformanceMode.Normalize(EngineSettings.VodkaPerformanceHud ?? prefs.PerformanceHud));
        Choose(MonitorSide, (EngineSettings.VodkaHudOnLeft ?? prefs.HudOnLeft) ? "left" : "right");
        MatchPreset();
    }

    void SaveVodkaSettings()
    {
        if (VodkaRuntime.Unsupported(VodkaCard, RuntimeKey) is {} error) throw new IOException(error);
        RefreshGameSettings(EngineRoot);
        if (savedPicture == null || settingsError != null) throw new IOException(settingsError ?? $"无法读取 {EngineName} 画面设置。");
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
        Status(VodkaSelected ? $"已切换至 {EngineName}。操作方式和故事模式修改器在「启动与监控 · 修改器」。" : "已切换至 LarpCity。");
        if (Tabs.SelectedItem == SavesTab) await ReadSavesAsync();
        if (networkOnLoad) await CheckUpdates(automatic:true);
    }
    void RefreshVodka()
    {
        var offer = VodkaRuntime.Offer(RuntimeKey, vodkaOffer);
        bool bundled = offer != null && offer == Releases.BundledVodka;
        bool confirmedBundle = bundled && vodkaOffer != null && Releases.IsBundledVodka(vodkaOffer);
        EngineCaption.Text = "本机 " + EngineName;
        bool localOnly = LocalPackageOnly;
        bool adjacent = VodkaRuntime.AdjacentArchive(RuntimeKey, offer) != null;
        RuntimeHeading.Text = EngineName + (localOnly ? " · 本地便携包" : " · 正式版");
        RuntimeDirectory.Text = EngineName + " 组件目录";
        RuntimePage.Content = EngineName + " 发布页";
        RuntimeProject.NavigateUri = localOnly ? null : new Uri(VodkaRuntime.Project(RuntimeKey));
        RuntimePage.Visibility = localOnly ? Visibility.Collapsed : Visibility.Visible;
        RuntimeProject.Inlines.Clear();
        if (!localOnly) RuntimeProject.Inlines.Add(EngineName + " 项目说明");
        RuntimeSummary.Text = RuntimeKey switch
        {
            "continued" => "在「画面设置」切换 Legacy 和 Native。RTX 20 / 30 系可先试社区 2×，若 621.47 驱动下闪退，先关闭插帧排查。",
            "reborn" => "基于 VODKA 0.9.2 的独立分支。暂停游戏后打开 Vodka Reborn，可调整自适应神经渲染等选项。按 F2 查看键位对照。",
            "anachronic" => "仅限 GeForce RTX。先部署，再点「打开首次准备」，在 Get Ready 中确认许可并开始准备，需约 25 GB。完成后关闭上游窗口，回到一键玩启动以共享进度。",
            "clancy" => "自动模式下，载具和限时操作提示随键鼠或手柄切换。RTX 20 / 30 系社区插帧为实验选项，也可选择 FSR 2×。启动器不会修改显卡驱动设置。",
            "lmb" => "0.9 系列使用 Native，首次准备需约 65 GB。部署后点「打开首次准备」，在 Choose Source Folder 选择游戏本体目录，保留默认输出位置，再点 Prepare to Play。完成后关闭上游窗口，回到一键玩启动。",
            "tequila" => "旧版官方文件已下架，可继续使用现有安装或导入 3.2.1 便携 ZIP。与 recompdev 的同名项目分别维护。",
            "emu" => "上游已改名为 MERLIN。保留旧版安装，可导入 0.0.4 便携 ZIP。RTX 20 / 30 系可选 FSR 2×，40 / 50 系使用官方插帧。",
            _ => "支持 GeForce RTX，Radeon RDNA 2 及更新显卡为实验性支持。初次部署或缺少运行库时需要联网。"
        } + " 引擎共享进度和修改器，画面、操作和缓存各自保留。";
        VodkaOfflineButton.Visibility = RuntimeKey == "vodka" ? Visibility.Visible : Visibility.Collapsed;
        VodkaLazyPanel.Visibility = VodkaRuntime.SupportsLazy(EngineKey) ? Visibility.Visible : Visibility.Collapsed;
        VodkaLazy.Content = EngineName + " 按需编译图形管线";
        VodkaLazy.IsChecked = EngineSettings.VodkaLazyPipelines;
        ChannelCaption.Text = localOnly ? "可导入版本" : bundled && !confirmedBundle ? "内置稳定版" : RuntimeKey != "vodka" && vodkaOffer == null ? "已核验版本" : "官方稳定版";
        OnlineVersion.Text = offer?.Tag ?? (vodkaChecking != null ? "检查中…" : vodkaError != null ? "不可用" : "待检查");
        CheckButton.ToolTip = localOnly ? $"仅检查启动器更新，{EngineName} 仍可导入本地 ZIP" : $"检查启动器和 {EngineName} 官方稳定版";
        string? issue = null;
        VodkaBuild? build = null;
        bool ready = false, damaged = false, prepared = true;
        bool needsSetup = RuntimeKey == "anachronic";
        string? rendererIssue = null;
        try
        {
            var runtime = Vodka;
            ValidateVodkaLocation(runtime);
            build = runtime.ReadInstalled(out damaged);
            ready = runtime.Ready(build);
            needsSetup |= (build?.Tag ?? offer?.Tag) is {} tag && VodkaRuntime.NativeSetup(RuntimeKey, tag);
            if (needsSetup)
                prepared = ready && build != null && LocalFiles.GameExists(GameBox.Text) &&
                    (RuntimeKey == "lmb" ? runtime.LmbPrepared(build, GameBox.Text) : runtime.AnachronicPrepared(build, GameBox.Text));
            if (ContinuedNative && ready)
                rendererIssue = runtime.ContinuedNativeIssue(build, VodkaCard);
        }
        catch (Exception ex) { issue = ex.Message; }
        if (EngineKey == "continued")
            RendererHint.Text = rendererIssue ?? (ContinuedNative
                ? "首次使用需准备着色器。部分 NVIDIA 显卡长时间运行会闪退，遇到问题可切回 Legacy。"
                : "默认使用经典渲染器。若想比较性能，可切换到 Native，保存后下次启动生效。");
        var card = VodkaCard;
        var unsupported = VodkaRuntime.Unsupported(card, RuntimeKey);
        bool gameFound = LocalFiles.GameExists(GameBox.Text);
        bool olderRadeon = RuntimeKey == "vodka" && card?.Platform == GpuPlatform.Amd && build != null && ReleaseInfo.CompareVersions(build.Tag, "v0.7.1") < 0;
        string? frameIssue = ready && build != null && card != null
            ? Vodka.FrameIssue(build, VodkaRuntime.FrameMode(VodkaProfile.FrameOption(PictureFromControls()), card)) : null;
        int compare = offer != null && build != null ? ReleaseInfo.CompareVersions(offer.Tag, build.Tag) : 0;
        bool conflict = offer != null && build != null && VodkaRuntime.DifferentArchive(build, offer);
        LocalVersion.Text = build?.Tag ?? (damaged ? "待修复" : "未安装");
        InstallButton.Content = conflict ? "校验值不同" : damaged ? "校验并修复" : build == null ? "一键部署" : compare > 0 ? "一键更新" : compare < 0 ? "本机版本较新" : "校验并修复";
        if (localOnly && !conflict && compare >= 0) InstallButton.Content = ready ? "校验本地文件" : "导入便携 ZIP";
        if (adjacent && !ready && !conflict && compare >= 0) InstallButton.Content = "校验并部署";
        string note = conflict ? "同版本安装包的校验值不同，已保留本机版本。" :
            compare < 0 ? "保留本机较新的版本，可联网检查更新。" :
            adjacent && !ready ? $"已找到 optional 目录下的 {EngineName} 安装包，部署前将校验文件。" :
            localOnly && !ready ? $"请导入 {offer!.Name}。" :
            damaged ? "安装记录损坏，可校验并修复。" :
            build == null ? (bundled ? "可部署内置引擎。" : $"首次部署将下载 {EngineName} 官方稳定版。") :
            compare > 0 ? "更新保留进度和键位。" + (VodkaRuntime.ReusesShaderCache(build, offer!)
                ? "将复用兼容缓存，变化部分按需编译。" : "首次启动可能重新编译，旧缓存随还原版本保留。") :
            !ready ? "运行文件不完整，请先校验并修复。" : "";
        if (frameIssue != null)
            note += frameIssue + (conflict || compare < 0 ? "" : $"也可点击「{InstallButton.Content}」补齐组件。");
        if ((RuntimeKey is "vodka" or "continued" or "reborn") && !conflict && compare >= 0 && (!ready || compare > 0 || frameIssue != null)) note += "缺少的运行库需联网下载。";
        if (ready && !prepared && gameFound) note += "安装包已就绪，请在「安装与恢复」打开首次准备。";
        if (olderRadeon) note += $"Radeon 请先更新至 {EngineName} v0.7.1 或更高版本。";
        if (!gameFound) note += VodkaMissingGame;
        if (note.Length == 0) note = "已就绪。使用此引擎可继续共享存档中的进度。";
        string? checkStatus = vodkaChecking != null ? $"正在检查 {EngineName} 官方发布。" : vodkaError;
        if (checkStatus == null && confirmedBundle) checkStatus = $"{EngineName} 官方稳定版与内置包一致。";
        vodkaNeedsPreparation = ready && needsSetup && !prepared;
        vodkaReady = ready && prepared;
        vodkaTrainerSupported = vodkaReady && build != null && VodkaRuntime.SupportsTrainer(build, RuntimeKey);
        ReleaseNote.Text = checkStatus + (issue ?? unsupported ?? settingsError ?? rendererIssue ?? note);
        VodkaOfflineButton.Content = "部署内置 " + (Releases.BundledVodka?.Tag ?? "稳定版");
        AnachronicSetupButton.Visibility = needsSetup ? Visibility.Visible : Visibility.Collapsed;
        AnachronicSetupButton.IsEnabled = needsSetup && !busy && ready && gameFound && unsupported == null && issue == null && !conflict;
        AnachronicSetupButton.Content = needsSetup && prepared ? "管理准备文件…" : "打开首次准备…";
        VodkaOfflineButton.IsEnabled = RuntimeKey == "vodka" && issue == null && unsupported == null && Releases.BundledVodka is {} pin &&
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
        PlayButton.IsEnabled = SaveButton.IsEnabled && issue == null && frameIssue == null && rendererIssue == null && vodkaReady && gameFound && !olderRadeon;
        RefreshLauncher();
    }
    async Task CheckVodka(bool automatic)
    {
        if (LocalPackageOnly) return;
        // Don't hammer an unavailable feed on engine switches. A manual check always runs.
        if (automatic && LauncherUpdate.Recent(vodkaChecked)) return;
        vodkaChecking?.Cancel();
        using var operation = new CancellationTokenSource();
        vodkaChecking = operation;
        Refresh();
        try
        {
            // Release discovery is independent of the current install location.
            var found = await new VodkaRuntime(releases.Home, releases.Feed, RuntimeKey).Latest(operation.Token);
            if (vodkaChecking == operation && !closing && VodkaSelected)
            { vodkaOffer = found; vodkaError = null; vodkaChecked = DateTimeOffset.UtcNow; if (!busy) Status($"已检查 {EngineName} 官方发布。"); }
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (vodkaChecking == operation && !closing && VodkaSelected)
            {
                vodkaOffer = null;
                if (ex is HttpRequestException { StatusCode: {} code } &&
                    code is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or
                        HttpStatusCode.Gone or HttpStatusCode.UnavailableForLegalReasons)
                {
                    vodkaChecked = DateTimeOffset.UtcNow;
                    vodkaError = $"{EngineName} 更新源不可用（HTTP {(int)code}），未能确认最新版本。";
                    if (!busy) Status($"{EngineName} 自动检查暂停 15 分钟，仍可点击「检查更新」重试。", true);
                }
                else
                {
                    vodkaChecked = default;
                    vodkaError = $"检查 {EngineName} 失败，未能确认最新版本。";
                    if (!busy) Status($"{EngineName} 更新检查失败。" + ex.Message, true);
                }
            }
        }
        finally { if (vodkaChecking == operation) { vodkaChecking = null; if (!closing) Refresh(); } }
    }
    async Task DeployVodka(GitHubAsset? pinned = null, string? archive = null)
    {
        if (VodkaRuntime.Unsupported(VodkaCard, RuntimeKey) is {} error) { Status(error, true); return; }
        // Pin the version displayed when clicked, even if a check is still running.
        var known = pinned ?? VodkaRuntime.Offer(RuntimeKey, vodkaOffer);
        var adjacent = archive == null ? VodkaRuntime.AdjacentArchive(RuntimeKey, known) : null;
        if (archive == null && adjacent == null && LocalPackageOnly && !vodkaReady)
        {
            await PickVodkaZip();
            return;
        }
        if (vodkaChecking is {} pending)
        {
            // A local ZIP is already pinned to the version shown when the picker opened.
            // Do not discard it when a background release check is still pending.
            if (known == null || (archive == null && adjacent == null && known != Releases.BundledVodka)) return;
            vodkaChecking = null;
            pending.Cancel();
        }
        await Work(async (progress, ct) => {
            var runtime = Vodka;
            string larp = RootBox.Text, game = GameBox.Text;
            ValidateVodkaLocation(runtime);
            var selected = VodkaKeyboardRequest();
            var card = VodkaCard!;
            StorePreferences();
            var offer = await Task.Run(() => runtime.Install(known, larp, game, card, progress, ct, archive, prefs.VodkaAutoClean, adjacent), ct);
            if (known == null && offer != null) { vodkaOffer = offer; vodkaChecked = DateTimeOffset.UtcNow; vodkaError = null; }
            progress.Report(new("正在连接共享存档…"));
            await Task.Run(() => SharedSaves.Connect(larp, runtime, game, ct), ct);
            await Task.Run(() => VodkaBindings.Refresh(selected, runtime), ct);
            if (settingsError != null) LoadVodkaFields();
            else RefreshGameSettings(EngineRoot);
        }, "", true, () => RuntimeKey == "anachronic" || RuntimeKey == "lmb" && Vodka.Installed() is {} b && VodkaRuntime.NativeSetup(RuntimeKey,b.Tag)
            ? $"{EngineName} 安装包已校验。如尚未准备，请在「安装与恢复」打开首次准备。" :
            $"{EngineName} 和所需运行库已通过校验。" + (LocalFiles.GameExists(GameBox.Text) ? "可以启动游戏。" : VodkaMissingGame));
    }
    async void AnachronicSetup_Click(object sender, RoutedEventArgs e)
    {
        if (RuntimeKey is not ("anachronic" or "lmb") || busy) return;
        await Work(async (progress, ct) =>
        {
            var runtime = Vodka;
            string game = GameBox.Text;
            ValidateVodkaLocation(runtime);
            if (!LocalFiles.GameExists(game)) throw new IOException(VodkaMissingGame);
            if (VodkaRuntime.Unsupported(VodkaCard, RuntimeKey) is {} error) throw new IOException(error);
            using var guard = runtime.Lock();
            runtime.RequireStopped();
            var build = runtime.Installed() ?? throw new IOException($"请先部署 {runtime.Name}。");
            progress.Report(new($"正在核对 {runtime.Name} 首次准备工具…"));
            if (runtime.Engine == "lmb")
            {
                if (!VodkaRuntime.NativeSetup(runtime.Engine,build.Tag)) throw new IOException("此版本无需首次准备。");
                var wizard = await Task.Run(() => runtime.LmbSetup(build, game), ct);
                ct.ThrowIfCancellationRequested();
                using var window = System.Diagnostics.Process.Start(wizard) ?? throw new IOException("未能打开 LMB。");
                progress.Report(new("在 LMB 中选择与一键玩相同的游戏本体目录，保留默认输出位置，点 Prepare to Play。完成后退出上游窗口。取消等待不会关闭上游程序。"));
                await window.WaitForExitAsync(ct);
                if (!runtime.LmbPrepared(build,game)) throw new IOException("LMB 准备尚未完成，可重新打开首次准备。");
                return;
            }
            System.Diagnostics.ProcessStartInfo setup;
            try { setup = await Task.Run(() => runtime.AnachronicSetup(build, game), ct); }
            catch (VodkaRuntime.InvalidSetupConfig ex)
            {
                ct.ThrowIfCancellationRequested();
                if (MessageBox.Show(this, ex.Message + "\n\n是否保留损坏文件并重新创建配置？原文件将以 .invalid 结尾保存在原目录。需要在 Get Ready 中重新确认许可和准备游戏。",
                    "恢复 Anachronic 准备配置", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    throw;
                setup = await Task.Run(() => runtime.AnachronicSetup(build, game, recoverInvalidConfig:true), ct);
            }
            ct.ThrowIfCancellationRequested();
            using var child = System.Diagnostics.Process.Start(setup) ?? throw new IOException("未能打开 Anachronic。");
            progress.Report(new("请在 Get Ready 完成准备后关闭上游窗口，回到一键玩启动。取消等待不会关闭上游程序。"));
            await child.WaitForExitAsync(ct);
            if (!runtime.AnachronicPrepared(build, game))
                throw new IOException("准备尚未完成。下次可重新打开 Get Ready。");
        }, $"{EngineName} 准备完成，可在一键玩启动。", true);
    }

    async void VodkaOffline_Click(object sender, RoutedEventArgs e)
    {
        if (RuntimeKey == "vodka" && Releases.BundledVodka is {} bundled) await DeployVodka(bundled);
    }

    async void VodkaZip_Click(object sender, RoutedEventArgs e) => await PickVodkaZip();

    async Task PickVodkaZip()
    {
        var offer = VodkaRuntime.Offer(RuntimeKey, vodkaOffer);
        if (offer == null) return;
        var dialog = new OpenFileDialog { Filter = $"{EngineName} 完整包|*.zip", Title = $"选择官方 {EngineName} {offer.Tag} 完整包", FileName = offer.Name };
        if (dialog.ShowDialog(this) != true) return;
        if (RuntimeKey == "lmb" && Path.GetFileName(dialog.FileName).Equals(VodkaRuntime.LmbPortable.Name, StringComparison.OrdinalIgnoreCase))
            offer = VodkaRuntime.LmbPortable;
        await DeployVodka(offer, dialog.FileName);
    }

    void VodkaPage_Click(object sender, RoutedEventArgs e) => OpenWebsite(VodkaRuntime.Project(RuntimeKey) + "/releases");

    // Updating or rolling back can refresh keys using the current choices,
    // without committing an unrelated draft to the launcher's preferences.
    Preferences VodkaKeyboardRequest()
    {
        var selected = ReadPreferences();
        selected.Profile(RuntimeKey).VodkaInput = Value(Input);
        selected.Profile(RuntimeKey).VodkaFollowLarpKeys = FollowLarpKeys.IsChecked == true;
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
            $"已还原 {EngineName}，游戏进度和设置已保留。", true);
    }

    void VodkaLazy_Click(object sender, RoutedEventArgs e)
    {
        if (!VodkaRuntime.SupportsLazy(EngineKey)) return;
        var next = prefs.WithProfiles();
        var selected = next.Profile(EngineKey);
        selected.VodkaLazyPipelines = VodkaLazy.IsChecked == true;
        try
        {
            next.Store(preferencesFolder);
            prefs = next;
            Status(selected.VodkaLazyPipelines ? $"{EngineName} 下次启动时按需编译图形管线。" : $"{EngineName} 已恢复默认编译方式。");
        }
        catch (Exception ex)
        {
            VodkaLazy.IsChecked = EngineSettings.VodkaLazyPipelines;
            Status(ex.Message, true);
        }
    }

    void VodkaAutoClean_Click(object sender, RoutedEventArgs e)
    {
        bool previous = prefs.VodkaAutoClean;
        try
        {
            prefs.VodkaAutoClean = VodkaAutoClean.IsChecked == true;
            prefs.Store(preferencesFolder);
            Status(prefs.VodkaAutoClean ? $"已开启 {EngineName} 旧版缓存清理。" : $"已关闭 {EngineName} 旧版缓存清理。");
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
            progress.Report(new($"正在核对 {EngineName} 历史缓存的归属和格式…"));
            var preview = await Task.Run(() => runtime.ReviewCaches(ct), ct);
            if (preview.Count == 0) { result = $"未发现可安全清理的 {EngineName} 旧缓存。"; return; }
            result = $"可清理 {preview.Count:N0} 个文件，共 {preview.Size}。";
            if (MessageBox.Show(this, result + "保留当前版与回退版缓存。现在清理吗？", $"清理 {EngineName} 历史缓存",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            result = (await Task.Run(() => runtime.ReviewCaches(ct, preview), ct)).CleanedText;
        }, "", true, () => result);
    }

    void VodkaRoot_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFolderDialog { Title = $"选择空目录或本启动器部署的 {EngineName} 目录" };
            if (Directory.Exists(VodkaRootBox.Text)) dialog.InitialDirectory = VodkaRootBox.Text;
            if (dialog.ShowDialog(this) != true) return;
            var runtime = new VodkaRuntime(dialog.FolderName, releases.Feed, RuntimeKey);
            ValidateVodkaLocation(runtime);
            VodkaRootBox.Text = runtime.Root; LoadVodkaFields(); StorePreferences(); Refresh();
        }
        catch (Exception ex) { Status(ex.Message, true); }
    }
}
