using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Navigation;
using Microsoft.Win32;

namespace LarpManager;

public partial class MainWindow : Window
{
    sealed record Choice(string Value, string Label) { public override string ToString() => Label; }

    Preferences prefs;
    readonly Releases releases;
    readonly LauncherUpdate launcherUpdates;
    LauncherOffer? launcherOffer;
    bool launcherFromCache;
    string? launcherError;
    CancellationTokenSource? launcherChecking;
    readonly IReadOnlyList<GraphicsCard> cards;
    GpuPlatform? installedPlatform;
    bool bundledOffer;
    PackageSource packageSource;
    string? checkError;
    readonly bool networkOnLoad;
    readonly string? preferencesFolder;
    ReleaseInfo? release;
    Picture loadedPicture = Picture.Recommended;
    Picture? savedPicture;
    Picture? nvidiaSelection;
    GpuPlatform? displayedPlatform;
    string? settingsError;
    readonly Dictionary<string, ComboBox> detailBoxes = new();
    readonly Dictionary<string, string> loadedDetails = new();
    string loadedTextLanguage = "keep";
    string? currentVersion, previousVersion;
    StoryTrainer.State trainer;
    TrainerMenuKey.Menu trainerMenu = new(TrainerMenuKey.Default, true);
    string? trainerError;
    bool recovery, needsRepair, closing, initialized, cachedOnly, busy, quitAfterWork;
    CancellationTokenSource? activeWork, checking;
    int pipelineSession;

    public MainWindow() : this(Preferences.Load(), new Releases(), true) { }
    public MainWindow(Preferences preferences, Releases service, bool checkOnOpen, string? preferencesFolder = null,
        IReadOnlyList<GraphicsCard>? detectedCards=null)
    {
        InitializeComponent();
        Title += " " + typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
        prefs = preferences;
        BackupBeforePlay.IsChecked = prefs.BackupBeforePlay;
        releases = service;
        launcherUpdates = new(service);
        launcherOffer = launcherUpdates.Cached();
        launcherFromCache = launcherOffer != null;
        networkOnLoad = checkOnOpen;
        this.preferencesFolder = preferencesFolder;
        cards = detectedCards ?? GraphicsAdapters.Detect();
        var work = SystemParameters.WorkArea;
        Width = Math.Min(Width, work.Width);
        Height = Math.Min(Height, work.Height);
        RootBox.Text = prefs.InstallRoot;
        GameBox.Text = prefs.GameDir;
        SetupChoices();
        SetupGyro();
        SetupEngines();
        larpKeyboardNote = KeyboardNote.Text;
        RootBox.TextChanged += (_, _) => KeyPreview.IsExpanded = false;
        VodkaRootBox.TextChanged += (_, _) => KeyPreview.IsExpanded = false;
        VodkaAutoClean.IsChecked = prefs.VodkaAutoClean;
        RootBox.TextChanged += (_, _) => LarpCrashNote.Text = "可读取当前 LarpCity 目录下的最近一次异常记录。";
        VodkaRootBox.TextChanged += (_, _) => LarpCrashNote.Text = $"可读取当前 {EngineName} 目录下的最近一次异常记录。";
        TrainerKeyBox.ItemsSource = TrainerMenuKey.Choices;
        TrainerKeyApply.IsEnabled = false;
        TrainerKeyBox.SelectionChanged += (_, _) => TrainerKeyApply.IsEnabled = TrainerKeyBox.SelectedItem is string;
        Choose(PlatformBox,prefs.Platform is "amd" or "nvidia"?prefs.Platform:"auto");
        Choose(Channel, prefs.Channel == "preview" ? "preview" : "stable");
        Choose(ConsoleMode, prefs.Console == "series-x" ? "series-x" : "series-s");
        UpdateConsoleNote();
        FollowLarpKeys.IsChecked = prefs.VodkaFollowLarpKeys;
        VodkaGuide.IsChecked = prefs.VodkaKeyGuideEnabled;
        VodkaGuide.Checked += (_, _) => RefreshTrainer();
        VodkaGuide.Unchecked += (_, _) => RefreshTrainer();
        FollowLarpKeys.Checked += (_,_) => ShowKeyboardNote();
        FollowLarpKeys.Unchecked += (_,_) => ShowKeyboardNote();
        Input.SelectionChanged += (_, _) => { ShowKeyboardNote(); RefreshTrainer(); };
        ButtonPrompts.SelectionChanged += (_, _) => ShowKeyboardNote();
        Choose(ButtonPrompts, Game.PromptChoice(prefs.ButtonPrompts));
        SetupGameplay();
        Choose(Input, prefs.Input is "auto" or "pad" ? prefs.Input : "mnk");
        MonitorMode.SelectionChanged += (_, _) => MonitorSide.IsEnabled = PerformanceMode.ShowsHardware(Value(MonitorMode));
        Choose(MonitorMode, PerformanceMode.Normalize(prefs.PerformanceHud));
        Choose(MonitorSide, prefs.HudOnLeft ? "left" : "right");
        LoadInstallation();
        LoadOffer(); Refresh();
        if (VodkaRuntime.IsAlternate(prefs.Engine))
        {
            Choose(EngineBox, prefs.Engine);
            SwitchEngineFields();
            Refresh();
            if (!vodkaReady || !LocalFiles.GameExists(GameBox.Text)) Tabs.SelectedItem = InstallationTab;
        }
        if(!VodkaSelected && (currentVersion==null || needsRepair || !LocalFiles.GameExists(GameBox.Text))) Tabs.SelectedItem=InstallationTab;
        initialized = true;
        EngineBox.SelectionChanged += Engine_Changed;
        if (VodkaSelected) Status($"已选择 {EngineName}。");
        WatchPresets();
        Tabs.SelectionChanged += async (_, e) =>
        {
            if (e.OriginalSource == Tabs && Tabs.SelectedItem == SavesTab) await ReadSavesAsync();
        };
        Quality.SelectionChanged += (_, _) => UpdateRenderNote();
        Resolution.SelectionChanged += (_, _) => UpdateRenderNote();
        Upscaler.SelectionChanged += (_, _) => UpdateRenderNote();
        FrameGen.SelectionChanged += (_, _) =>
        {
            UpdateRenderNote();
            if (!VodkaSelected || switchingEngines || FrameGen.SelectedItem == null || loadingPicture) return;
            ShowFrameInputs(Value(FrameGen) != "off", Value(Upscaler), Value(Reflex));
            RefreshVodka();
        };
        Fps.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_,_)=>UpdateFrameRateNote()));
        ConsoleMode.SelectionChanged += (_, _) => UpdateConsoleNote();
        StreamBudget.SelectionChanged += (_, _) => UpdateConsoleNote();
        Channel.SelectionChanged += Channel_Changed;
        PlatformBox.SelectionChanged += Channel_Changed;
        Activated += (_,_) =>
        {
            if (!initialized || busy) return;
            RefreshAfterGame();
            if (Tabs.SelectedItem == SavesTab && !readingSaves) _ = ReadSavesAsync();
        };
        Loaded += async (_, _) => { if (networkOnLoad) await CheckUpdates(automatic: true); };
        Closing += OnClosing;
    }

    static void Set(ComboBox box, params (string Value, string Label)[] choices)
    {
        foreach (var (value, label) in choices) box.Items.Add(new Choice(value, label));
    }
    static string Value(ComboBox box) => (box.SelectedItem as Choice)?.Value ?? "default";
    static void Choose(ComboBox box, string value)
    {
        var item = box.Items.OfType<Choice>().FirstOrDefault(x => x.Value == value);
        if (item == null) { item = new Choice(value, "现有配置 · " + value); box.Items.Add(item); }
        box.SelectedItem = item;
    }
    void SetupChoices()
    {
        SetupPresets();
        Set(Quality,("native","原生抗锯齿"),("ultra quality","超高质量"),("quality","质量"),("balanced","平衡"),("performance","性能"),("ultra performance","极致性能"),("default","游戏默认"));
        Set(Sharp,("default","游戏默认"),("off","关闭"));
        for(int i=1;i<=10;i++){ string v=(i/10m).ToString("0.#",CultureInfo.InvariantCulture);Set(Sharp,(v,v)); }
        Set(Blur,("off","关闭"),("on","开启"),("default","游戏默认"));
        Fps.ItemsSource = FrameRates.Presets;
        Set(ConsoleMode,("series-s","Xbox Series S · 较省显存"),("series-x","Xbox Series X · 更高细节"));
        Set(Input,("mnk","键鼠 · 直接鼠标视角"),("auto","自动识别键鼠和手柄"),("pad","仅手柄"));
        Set(ButtonPrompts, ("auto","自动跟随输入"), ("xbox","Xbox · A B X Y"), ("playstation","PlayStation · × ○ □ △"), ("keys","键盘和鼠标"));
        Set(MonitorMode, ("hardware","紧凑面板 · 帧率、功耗与显存"), ("detailed","详细帧率（含插帧）+ 硬件"),
            ("mini","仅精简帧率"), ("off","关闭自动显示"));
        Set(MonitorSide, ("right","右侧中段"), ("left","左侧中段"));
        foreach (var option in GraphicsDetail.Options)
        {
            var group = new StackPanel { Margin = new Thickness(0, 0, 12, 11) };
            group.Children.Add(new TextBlock { Text = option.Label, Style = (Style)FindResource("Label") });
            var box = new ComboBox();
            AutomationProperties.SetName(box, option.Label);
            AutomationProperties.SetAutomationId(box, option.Key);
            Set(box, option.Choices);
            group.Children.Add(box);
            DetailGrid.Children.Add(group);
            detailBoxes.Add(option.Key, box);
        }
        Set(TextLanguage,("keep","保留游戏内选择"));
        foreach(var language in GameTextLanguage.Choices) Set(TextLanguage,(language.Tag,language.Label));
        Set(Channel,("stable","稳定版"),("preview","候选版（仅在线）"));
        Set(PlatformBox,("auto","自动识别"),("amd","AMD Radeon"),("nvidia","NVIDIA"));
    }
    string ChannelValue => Value(Channel);
    GpuPlatform? TargetPlatform => VodkaSelected ? VodkaCard?.Platform : Value(PlatformBox) switch
    {
        "amd"=>GpuPlatform.Amd, "nvidia"=>GpuPlatform.Nvidia, _=> cards.FirstOrDefault()?.Platform ?? installedPlatform
    };
    bool Switching => installedPlatform.HasValue && TargetPlatform.HasValue && installedPlatform!=TargetPlatform;
    void LoadOffer()
    {
        release=null;cachedOnly=false;bundledOffer=false;checkError=null;
        packageSource=PackageSource.Online;
        if(TargetPlatform is not {} platform)return;
        var cached=releases.Cached(ChannelValue,platform);
        release=Releases.PreferredOffer(cached,platform,ChannelValue);
        bundledOffer=release!=null && release!=cached;
        cachedOnly=release!=null && !bundledOffer;
    }
    void ShowDetails(string root, bool keepEdits = false)
    {
        var values = VodkaSelected ? VodkaProfile.Values(root) : Picture.ReadSettings(root);
        foreach (var option in GraphicsDetail.Options)
        {
            string current = values.GetValueOrDefault(option.Key, "default");
            var box = detailBoxes[option.Key];
            if (!keepEdits || Value(box) == loadedDetails.GetValueOrDefault(option.Key, "default"))
                Choose(box, current);
            loadedDetails[option.Key] = current;
        }
    }
    Dictionary<string, string> DetailEdits() => detailBoxes
        .Where(pair => Value(pair.Value) != loadedDetails.GetValueOrDefault(pair.Key, "default"))
        .ToDictionary(pair => pair.Key, pair => Value(pair.Value));

    async void Sensors_Click(object sender, RoutedEventArgs e)
    {
        SensorButton.IsEnabled = false;
        try
        {
            var platform=TargetPlatform;
            SensorPreview.Text = await Task.Run(() =>
            {
                using var sensors = new HardwareSensors(platform);
                return sensors.Read(explainMissingCpu: true);
            });
        }
        catch (Exception) { SensorPreview.Text = "当前无法读取硬件传感器。"; }
        finally
        {
            SensorPreview.Visibility = Visibility.Visible;
            SensorButton.IsEnabled = true;
        }
    }
    void ShowGameLanguage()
    {
        loadedTextLanguage="keep";
        try
        {
            string? actual=GameTextLanguage.Read(RootBox.Text);
            if(GameTextLanguage.Choices.Any(x=>x.Tag==actual)) loadedTextLanguage=actual!;
            TextLanguage.IsEnabled=true;
            LanguageNote.Text="游戏语言在下次启动时生效。";
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            TextLanguage.IsEnabled=false;
            LanguageNote.Text="无法读取游戏语言设置。"+ex.Message;
        }
        Choose(TextLanguage,loadedTextLanguage);
    }
    void StoreLaunchSettings(string root, Picture picture)
    {
        var next = ReadPreferences(saveLaunch: true);
        string gamePath = Path.Combine(root, "game-dir.txt");
        var writes = new List<(string Path, string? Text)>();
        if (LocalFiles.GameExists(next.GameDir) && (!File.Exists(gamePath) ||
            !File.ReadAllText(gamePath).Trim().Equals(next.GameDir, StringComparison.OrdinalIgnoreCase)))
            writes.Add((gamePath, next.GameDir + Environment.NewLine));
        writes.Add((Preferences.FilePath(preferencesFolder), System.Text.Json.JsonSerializer.Serialize(next, LocalFiles.Json)));
        picture.Store(root, DetailEdits(), () => StoreGameProfile(next), writes, next.Input);
        prefs = next;
        loadedPicture = picture;
        savedPicture = picture;
        ShowDetails(root);
        ShowGameLanguage();
    }
    bool CommunityAvailable => TargetCard is { Platform: GpuPlatform.Nvidia } nvidia &&
        Hardware.SupportsCommunityDlssFg(nvidia.Name) && EngineKey is not ("tequila" or "emu") && (VodkaSelected || currentVersion == null || CommunityDlssg.CompatibleVersion(currentVersion));

    Picture ForDisplay(Picture p)
    {
        p=p.ForPlatform(TargetPlatform,TargetCard);
        if (EngineKey == "clancy" && p.StreamBudget == "1500") p = p with { StreamBudget = "2000" };
        if (p.Generator == CommunityDlssg.Provider && !CommunityAvailable)
            p = p with { Generator = "fsr", FrameGeneration = p.FrameGeneration is "default" or "off" ? p.FrameGeneration : "2x" };
        return p;
    }

    void RefreshAfterGame()
    {
        if (settingsError != null)
        {
            if (VodkaSelected) { LoadVodkaFields(); Refresh(); }
            else LoadInstallation();
            return;
        }
        if (Value(TextLanguage) == loadedTextLanguage) ShowGameLanguage();
        LoadTrainerState(keepChoice: true);
        RefreshTrainer();
        if (!VodkaSelected && (currentVersion == null || recovery || needsRepair || Switching)) return;
        try { RefreshGameSettings(EngineRoot); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        { Status("暂时无法刷新画面设置。" + ex.Message, true); }
    }

    // F10 can save new values while the launcher is open. Only overlay the
    // player's unsaved edits on the latest settings, including on a direct launch.
    bool WideResolutionSupported => currentVersion != null && ReleaseInfo.CompareVersions(currentVersion, "v1.3.1") >= 0;
    void RefreshGameSettings(string root, bool versionChanged = false)
    {
        if (savedPicture is not { } before) return;
        var disk = ForDisplay(VodkaSelected ? VodkaProfile.Load(root, EngineSettings, VodkaCard, RuntimeKey) : Picture.Load(root));
        if (disk != before || versionChanged)
        {
            var merged = MergePicture(before, ReadPicture(false), disk);
            if (!VodkaSelected && !WideResolutionSupported && merged.Resolution == "3840x1200")
                merged = merged with { Resolution = disk.Resolution };
            ShowPicture(merged);
            savedPicture = disk;
        }
        ShowDetails(root, keepEdits: true);
        MatchPreset();
    }

    static Picture MergePicture(Picture before, Picture edit, Picture latest)
    {
        bool keepFrames = edit.FrameGeneration != before.FrameGeneration || edit.Generator != before.Generator;
        return new(
            edit.Resolution == before.Resolution ? latest.Resolution : edit.Resolution,
            edit.Upscaler == before.Upscaler ? latest.Upscaler : edit.Upscaler,
            edit.Quality == before.Quality ? latest.Quality : edit.Quality,
            keepFrames ? edit.FrameGeneration : latest.FrameGeneration,
            keepFrames ? edit.Generator : latest.Generator,
            edit.Sharpening == before.Sharpening ? latest.Sharpening : edit.Sharpening,
            edit.Reflex == before.Reflex ? latest.Reflex : edit.Reflex,
            edit.Blur == before.Blur ? latest.Blur : edit.Blur,
            edit.Fps == before.Fps ? latest.Fps : edit.Fps,
            edit.StreamBudget == before.StreamBudget ? latest.StreamBudget : edit.StreamBudget);
    }

    void ShowPicture(Picture p)
    {
        loadingPicture = true;
        try { ShowPictureCore(p); }
        finally { loadingPicture = false; }
        if (VodkaSelected && initialized && !switchingEngines) RefreshVodka();
    }

    // Keep the UI and the worker on the same combination, even after
    // switching engines, applying a preset or merging an F10 change.
    void ShowFrameInputs(bool automatic, string upscaler, string reflex)
    {
        var platform = TargetPlatform;
        bool nvidia = platform == GpuPlatform.Nvidia;
        if (automatic && platform is {} gpu)
            (upscaler, reflex) = VodkaProfile.FrameInputs(gpu, upscaler, reflex);
        Upscaler.Items.Clear();
        if (nvidia && (TargetCard == null || Hardware.SupportsDlss(TargetCard.Name)))
            Set(Upscaler, ("dlss", "NVIDIA DLSS"));
        Set(Upscaler, ("fsr", "AMD FSR"));
        if (!automatic) Set(Upscaler, ("off", "游戏自带缩放"), ("default", "游戏默认"));
        Choose(Upscaler, upscaler);
        Reflex.IsEnabled = nvidia;
        Reflex.Items.Clear();
        Set(Reflex, ("on", "开启"), ("boost", "开启 + Boost"));
        if (!automatic || !nvidia) Set(Reflex, ("off", "关闭"), ("default", "游戏默认"));
        Choose(Reflex, reflex);
    }

    void ShowPictureCore(Picture p)
    {
        p = ForDisplay(p);
        displayedPlatform = TargetPlatform;
        Resolution.Items.Clear();
        if (VodkaSelected)
        {
            Set(Resolution, ("auto","沿用游戏设置"));
            if (VodkaRuntime.SupportsResolution(EngineKey, "ultrawide")) Set(Resolution, ("ultrawide","超宽屏 · 显示器原生"));
        }
        else Set(Resolution, ("default","游戏默认"));
        foreach (var res in VodkaSelected ? VodkaRuntime.ResolutionsFor(RuntimeKey) : Picture.Resolutions)
        {
            if (!VodkaSelected && res == "3840x1200" && !WideResolutionSupported) continue;
            Set(Resolution,(res,res.Replace("x"," × ")));
        }
        FrameGen.Items.Clear();
        Set(FrameGen,("off","关闭"));
        int nativeLimit = TargetCard is {Platform:GpuPlatform.Nvidia} card ? Hardware.NativeDlssLimit(card.Name) : 0;
        if (VodkaSelected) nativeLimit = Math.Min(4, nativeLimit);
        if (nativeLimit > 0)
            for (int multiplier = 2; multiplier <= nativeLimit; multiplier++)
                Set(FrameGen, ($"{multiplier}x|dlss", $"NVIDIA 官方 DLSS {multiplier}×"));
        else Set(FrameGen,("2x|fsr","FSR 2×"));
        if (CommunityAvailable)
            foreach (string mode in VodkaSelected ? VodkaRuntime.DlssModes : CommunityDlssg.Modes)
                Set(FrameGen, (mode + "|" + CommunityDlssg.Provider, $"社区 DLSS-G {mode[0]}×" + (mode == "2x" ? "" : "（实验）")));
        if (!VodkaSelected) Set(FrameGen,("default","游戏默认"));
        loadedPicture=p;
        ShowFrameInputs(VodkaSelected && p.FrameGeneration != "off", p.Upscaler, p.Reflex);
        Choose(Resolution,p.Resolution);Choose(Quality,p.Quality);
        Choose(FrameGen,p.FrameGeneration is "off" or "default" ? p.FrameGeneration : p.FrameGeneration+"|"+p.Generator);
        Fps.Text=p.Fps;Choose(Sharp,p.Sharpening);Choose(Blur,p.Blur);
        bool allow1500 = EngineKey != "clancy";
        if (StreamBudget.Items.OfType<Choice>().Any(c => c.Value == "1500") != allow1500)
            SetBudgetChoices(allow1500);
        Choose(StreamBudget,p.StreamBudget);
        UpdateRenderNote();
        UpdateFrameRateNote();
    }
    Picture PictureFromControls()
    {
        var fg=Value(FrameGen).Split('|',2);
        var generator = fg.Length == 2 ? fg[1] : loadedPicture.Generator == CommunityDlssg.Provider ? "fsr" : loadedPicture.Generator;
        return new Picture(Value(Resolution),Value(Upscaler),Value(Quality),fg[0],
            generator,Value(Sharp),Value(Reflex),Value(Blur),Fps.Text.Trim(),Value(StreamBudget));
    }
    Picture ReadPicture(bool validate=true)
    {
        var pic=PictureFromControls().ForPlatform(TargetPlatform,TargetCard);
        if (validate)
        {
            if (VodkaSelected) VodkaProfile.Validate(pic, RuntimeKey);
            else pic.Validate();
        }
        return pic;
    }
    void UpdateRenderNote()
    {
        string mode=Value(Quality), algo=Value(Upscaler);
        string message=algo is "dlss" or "fsr" ? mode switch
        {
            "native" => "原生抗锯齿使用完整输出分辨率，显卡负载较高。",
            "ultra quality" => "超高质量约以输出分辨率的 77% 渲染，适合优先保留细节。",
            "quality" => "质量模式约以输出分辨率的 67% 渲染。想再清晰一些，可选「超高质量」。",
            "balanced" => "平衡模式约以输出分辨率的 58% 渲染。",
            "performance" => "性能模式约以输出分辨率的 50% 渲染，远景细节会减少。",
            "ultra performance" => "极致性能约以输出分辨率的 33% 渲染。",
            _ => "超分画质使用游戏默认值。"
        } : "分辨率会在下一次启动游戏时生效。";
        string generation = Value(FrameGen);
        if (generation == "2x|fsr") message += " FSR 2× 每两帧之间生成一帧。";
        if (generation.EndsWith("|dlss", StringComparison.Ordinal))
            message += UsesVodkaKeys ? " 使用 NVIDIA 官方 Streamline 帧生成，倍率受显卡和驱动限制。" :
                " 使用 NVIDIA 官方 NGX 帧生成，实际倍率受显卡和驱动报告的上限限制。";
        bool community = generation.EndsWith("|" + CommunityDlssg.Provider, StringComparison.Ordinal);
        if (community && UsesVodkaKeys)
        {
            if (EngineKey == "continued")
                message += " 621.47 驱动有闪退反馈，建议优先 2×，若闪退请先关闭插帧。";
            message += $" 社区 DLSS-G {generation[0]}× 会自动配置超分和 Reflex。加载时插帧可能暂停，进入剧情后按 F9 查看。启用修改器时，插帧菜单默认用 Scroll Lock。";
        }
        else if (community)
        {
            message += " 社区 DLSS-G 需要 R580 或更新驱动和 Windows 硬件加速 GPU 计划。游戏会启用 Reflex。";
            message += generation.StartsWith("2x|", StringComparison.Ordinal)
                ? " 键鼠可从 2× 开始，按 F9 查看游戏的插帧统计。"
                : " 高倍率会占用更多 GPU 时间。接近显示器刷新率时，可选能达到目标的最低倍率。";
        }
        if (VodkaSelected && generation != "off" && !community)
            message += TargetPlatform == GpuPlatform.Amd ? " Radeon 使用 FSR 超分和插帧。" : " 插帧需要超分和 Reflex，切到后台时可能暂停。";
        RenderNote.Text=AspectHint(Value(Resolution), SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) + message;
    }

    internal static string AspectHint(string resolution, double screenWidth, double screenHeight)
    {
        if (screenWidth <= 0 || screenHeight <= 0 || resolution.Split('x') is not [var w, var h] ||
            !int.TryParse(w, out int width) || !int.TryParse(h, out int height) || width <= 0 || height <= 0) return "";
        double ratio = width * screenHeight / (height * screenWidth);
        if (Math.Abs(ratio - 1) < 0.02) return "";
        return ratio > 1 ? "所选分辨率比主屏更宽，等比显示时上下可能出现黑边。" :
            "所选分辨率比主屏更窄，等比显示时左右可能出现黑边。";
    }

    void UpdateConsoleNote()
    {
        bool seriesX = Value(ConsoleMode) == "series-x";
        int limit = seriesX ? 6236 : 3977;
        ConsoleNote.Text=seriesX
            ? "Series X 默认输出 4K，纹理和几何流送预算约 6236 MiB，适合显存充裕时保留更多细节。手选分辨率优先。"
            : "Series S 默认输出 1080p，纹理和几何流送预算约 3977 MiB，适合降低显存压力。手选分辨率优先。";
        if (int.TryParse(Value(StreamBudget), out int budget) && budget > limit)
            ConsoleNote.Text += $" 当前流送预算 {budget} MiB 超过主机默认值，游戏仍按约 {limit} MiB 流送。";
    }

    void UpdateFrameRateNote()
    {
        string rate=Fps.Text.Trim();
        bool high=FrameRates.IsHigh(rate);
        if (VodkaSelected)
        {
            FrameRateNote.Text = high ? $"{EngineName} 基础渲染目标为 {rate} FPS。插帧后的显示帧率请按 F9 查看。" :
                "可沿用游戏内限制，选择 20、30、40、60 或输入 61–1000 FPS。此上限用于插帧前的基础渲染。";
            return;
        }
        FrameRateNote.Text=high
            ? $"基础渲染目标为 {rate} FPS。"
                +(currentVersion is "v1.4.0" or "v1.4.0-amd" or "v1.3.1" or "v1.3.1-amd" ? "当前 LARP 版本原生支持高帧率。" : "实际高帧率支持取决于所用运行版。")
            : "可选择常用帧率，或输入 61–1000 FPS。此上限用于插帧前的基础渲染。";
    }

    void LoadInstallation(bool readPicture=true)
    {
        try
        {
            var installer=new Installer(RootBox.Text);
            var beforeVersion = currentVersion;
            installedPlatform=GraphicsAdapters.Installed(installer.Root);
            currentVersion=LocalFiles.VersionAt(installer.Root);
            needsRepair=currentVersion==null ? LocalFiles.HasInstallation(installer.Root) : installer.MissingRuntimeFiles();
            if(needsRepair)currentVersion=installer.KnownVersion();
            recovery=installer.NeedsRecovery;
            previousVersion=installer.RollbackVersion();
            AutoCleanCache.IsChecked=installer.AutoCleanCache;
            ShowRecommendation();
            bool versionChanged = beforeVersion != currentVersion;
            if(readPicture || settingsError != null || versionChanged)
            {
                bool merge = !readPicture && settingsError == null && savedPicture != null && beforeVersion != null;
                settingsError = null;
                try
                {
                    if (merge) RefreshGameSettings(installer.Root, versionChanged:true);
                    else LoadPicture(installer.Root);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    savedPicture = null;
                    settingsError = "无法读取画面设置，解除文件占用后切回启动器即可重试。" + ex.Message;
                }
                if (!merge || Value(TextLanguage) == loadedTextLanguage) ShowGameLanguage();
            }
            string? game=LocalFiles.GameAt(installer.Root);
            if(!LocalFiles.GameExists(GameBox.Text)&&game!=null) GameBox.Text=game;
            if(recovery) Status("上次操作中断。点击「恢复安装」即可回到操作前的状态。",true);
            else if(needsRepair) Status("运行文件不完整，请先修复。",true);
            else if(settingsError!=null) Status(settingsError,true);
            else if(currentVersion==null) Status("选择 LARP 目录后，点击「一键部署」。");
            else if(!LocalFiles.GameExists(GameBox.Text)) Status("请在「安装与恢复」选择游戏本体目录。");
            else Status("已读取本机设置，保存后将在下次启动时生效。");
        }
        catch(Exception ex){currentVersion=null; previousVersion=null; installedPlatform=null;recovery=false;needsRepair=false;Status(ex.Message,true);}
        LoadTrainerState();
        Refresh();
    }
    void LoadPicture(string root)
    {
        bool fresh = currentVersion == null && !needsRepair && !File.Exists(Path.Combine(root,LocalFiles.Picture))
            && !File.Exists(Path.Combine(root,"options.ini")) && !File.Exists(FrameRates.OverridePath(root));
        var picture = Picture.Load(root);
        nvidiaSelection = TargetPlatform == GpuPlatform.Amd && installedPlatform == GpuPlatform.Nvidia ? picture : null;
        if (fresh && recommendedPreset == null && TargetCard == null)
            picture = picture with { Upscaler = "fsr", Reflex = "off" };
        ShowPicture(picture);
        savedPicture = loadedPicture;
        ShowDetails(root);
        if (fresh && recommendedPreset != null)
        {
            Fps.Text = recommendedPreset.Tier == GraphicsTier.Entry ? "30" : "60";
            ApplyPreset(recommendedPreset);
        }
        else MatchPreset();
    }
    void LoadTrainerState(bool keepChoice = false)
    {
        bool keepFollow = keepChoice && Part(AimFollow) != trainerMenu.Aim.Follow;
        bool keepShot = keepChoice && Part(AimShot) != trainerMenu.Aim.Shot;
        string? pending = keepChoice && TrainerKeyBox.SelectedItem is string choice && choice != trainerMenu.Key ? choice : null;
        trainer = default;
        trainerError = null;
        trainerMenu = new(TrainerMenuKey.Default, true);
        if (currentVersion != null || VodkaSelected || SharedSaves.HasStore(RootBox.Text))
            try
            {
                trainer = StoryTrainer.Read(RootBox.Text);
                if (trainer.Installed) trainerMenu = TrainerMenuKey.Read(RootBox.Text, EngineKey, ContinuedNative);
            }
            catch (Exception ex) { trainerError = ex.Message; }
        TrainerKeyBox.SelectedItem = pending ?? (trainerError == null && TrainerMenuKey.Choices.Contains(trainerMenu.Key) ? trainerMenu.Key : null);
        if (!keepFollow) Choose(AimFollow, trainerMenu.Aim.Follow ?? "off");
        if (!keepShot) Choose(AimShot, trainerMenu.Aim.Shot ?? "off");
    }
    void Refresh()
    {
        EngineBox.IsEnabled = !busy;
        VodkaPath.Visibility = VodkaPanel.Visibility = VodkaSelected ? Visibility.Visible : Visibility.Collapsed;
        LarpPath.Visibility = LarpPanel.Visibility = VodkaSelected ? Visibility.Collapsed : Visibility.Visible;
        PathFields.IsEnabled = LaunchFields.IsEnabled = !busy;
        GraphicsFields.IsEnabled = !busy && settingsError == null;
        LogsButton.IsEnabled = Directory.Exists(Path.Combine(EngineRoot, "logs"));
        var card = VodkaSelected ? VodkaCard : TargetCard;
        GpuLabel.Text = card?.Name ?? (VodkaSelected ? "未检测到兼容的显卡" :
            TargetPlatform is {} p ? p.Label()+" · 未检测到对应显卡" : "未识别显卡");
        if (VodkaSelected && card?.Platform == GpuPlatform.Amd) GpuLabel.Text += " · 实验性";
        if (card is { DedicatedVideoBytes: > 0 }) GpuLabel.Text += $" · {card.DedicatedVideoBytes/(double)(1UL<<30):0.#} GiB";
        if (VodkaSelected) { RefreshVodka(); UpdateSaveButtons(); return; }
        EngineCaption.Text = "本机 LARP";
        CheckButton.ToolTip = "检查启动器和所选显卡的 LARP 版本";
        LocalVersion.Text=currentVersion??(needsRepair?"待修复":"未安装");
        ChannelCaption.Text=(bundledOffer?(Releases.Packaged?"内置":"已知"):"官方")+(ChannelValue=="preview"?"候选版":"稳定版");
        OnlineVersion.Text=release?.BuildTag??(checking!=null?"检查中…":packageSource==PackageSource.Missing?"不可用":"待检查");
        int compare=release!=null && currentVersion!=null ? ReleaseInfo.CompareVersions(release.BuildTag,currentVersion) : 1;
        bool canDeploy=release!=null && compare>=0;
        string action=recovery?"恢复安装":compare<0?"本机版本较新":Switching?"切换显卡版":needsRepair?"校验并修复":currentVersion==null?"一键部署":compare==0 && release!=null?"校验并修复":"一键更新";
        bool missing=packageSource==PackageSource.Missing;
        InstallButton.Content=missing && !recovery && compare>=0?"无可用安装包":action;
        bool cacheChange=release?.SeparateCache(currentVersion)??false;
        ReleaseNote.Text=recovery?"检测到未完成的安装操作。":
            TargetPlatform==null?"请在「安装与恢复」选择显卡版本。":
            missing && compare>=0?(release==null?"发布源不可用，可在「安装与恢复」查看内置稳定版。":"仅有版本记录，请在「安装与恢复」选择匹配的完整 ZIP。"):
            Switching?"此目录已安装 "+installedPlatform!.Value.Label()+" 版，当前选择 "+TargetPlatform.Value.Label()+" 版。":
            release==null?"可以检查官方发布，或在「安装与恢复」使用内置稳定版。":
            needsRepair?"检测到已有安装缺少关键文件，修复时会保留存档、键位和画面设置。":
            cacheChange && compare>0?"升级后首次启动会重建着色器，旧缓存随还原点保留。":
            currentVersion==null?"部署 Windows "+TargetPlatform.Value.Label()+" 组件，首次启动会编译着色器。":
            compare==0?"当前版本一致，可以校验和修复运行文件。":
            compare<0 && Releases.CanReturnToStable(currentVersion,Releases.BuiltIn(release.Platform)) && !release.Preview?
                "本机为候选版。可在「安装与恢复」切回内置稳定版。":
            compare<0?"当前通道发布的版本早于本机版本。":"更新会保留现有设置、键位和存档。";
        if (!recovery && !missing && canDeploy && compare > 0 && !StoryTrainer.Supports(release!.BuildTag))
        {
            if (trainer.Enabled && StoryTrainer.Supports(currentVersion))
                ReleaseNote.Text += " 更新后将暂停加载故事模式修改器。要继续使用，请保留当前版或在「安装与恢复」还原。";
            else if (currentVersion == null)
                ReleaseNote.Text += " 使用故事模式修改器请选择内置稳定版。";
        }
        if(checking==null && checkError!=null) ReleaseNote.Text="未能确认 LARP 最新版本。"+ReleaseNote.Text;
        if(cachedOnly && release!=null) ReleaseNote.Text+=" 版本信息来自上次检查。";
        RollbackNote.Text=previousVersion==null?"首次升级后，这里会显示可还原的版本。":"可还原至 "+previousVersion+"，保留个人存档与设置。";
        if(checking!=null) NetworkNote.Text="正在检查 LarpCity 官方发布…";
        else if(checkError!=null) NetworkNote.Text=checkError;
        else if(bundledOffer && release!=null) NetworkNote.Text=(Releases.Packaged?"内置完整包，可离线部署":"已知官方完整包")+" · Windows "+release.Platform.Label();
        else if(release!=null) NetworkNote.Text=(cachedOnly?"上次成功检查":"已检查官方发布")+" · "+release.Checked.ToLocalTime().ToString("yyyy-MM-dd HH:mm")+" · Windows "+release.Platform.Label();
        else NetworkNote.Text="尚未取得官方完整包的版本和校验值。";
        if(ChannelValue=="preview" && checking==null && checkError==null) NetworkNote.Text+=" 候选版供测试使用，日常游玩建议选择稳定版。";
        RefreshLauncher();
        CheckButton.IsEnabled=!busy && checking==null && launcherChecking==null;
        bool canConfigure = currentVersion != null || needsRepair || settingsError == null;
        InstallButton.IsEnabled=!busy && (recovery || !missing && canDeploy && checking==null && canConfigure);
        var pin=TargetPlatform is {} edition?Releases.BuiltIn(edition):null;
        bool canPin=pin!=null && (currentVersion==null || ReleaseInfo.CompareVersions(pin.BuildTag,currentVersion)>=0);
        bool canReturn=pin!=null && Releases.CanReturnToStable(currentVersion,pin);
        OfflineButton.Content=(canReturn?"切回稳定版 ":"部署内置 ")+Releases.BuiltIn(TargetPlatform??GpuPlatform.Nvidia).Tag;
        OfflineButton.IsEnabled=!busy && !recovery && (canPin || canReturn) && Releases.Packaged && canConfigure;
        ZipButton.IsEnabled=!busy && (canDeploy||canPin) && !recovery && canConfigure;
        RollbackButton.IsEnabled=!busy && previousVersion!=null && !recovery;
        CacheFields.IsEnabled=!busy && currentVersion!=null && !needsRepair && !recovery;
        ReleaseFields.IsEnabled=!busy;
        SaveButton.IsEnabled=!busy && !recovery && !needsRepair && currentVersion!=null && !Switching && settingsError==null;
        PlayButton.IsEnabled=SaveButton.IsEnabled && LocalFiles.GameExists(GameBox.Text);
        RefreshTrainer();
        UpdateSaveButtons();
    }
    bool TrainerSupported => VodkaSelected ? vodkaTrainerSupported : StoryTrainer.Supports(currentVersion);
    bool TrainerNeedsPreparation => VodkaSelected && vodkaNeedsPreparation;

    string UnsupportedTrainerNote()
    {
        if (TrainerNeedsPreparation) return $"{EngineName} 已部署。请在「安装与恢复」打开首次准备，完成后即可使用修改器。";
        if (VodkaSelected) return $"请先部署支持原生插件的 {EngineName} 正式版。";
        if (release != null && packageSource != PackageSource.Missing && StoryTrainer.Supports(release.BuildTag) &&
            (currentVersion == null || ReleaseInfo.CompareVersions(release.BuildTag,currentVersion) > 0))
            return $"请在「安装与恢复」部署支持修改器的 LARP 正式版 {release.BuildTag}。";
        return currentVersion == null ? "请先部署支持修改器的 LARP 正式版。" :
            $"暂未验证 LARP {currentVersion} 的修改器兼容性。请检查启动器更新，或还原到受支持的正式版。";
    }

    void RefreshTrainer()
    {
        bool trainerSupported = TrainerSupported;
        DescribeSprint();
        DescribeAim();
        bool available = VodkaSelected ? vodkaReady : !recovery && !needsRepair && !Switching;
        bool toolsOnly = trainer.HostHealthy && trainer.QuickTools != TrainerQuickTools.Status.Current;
        TrainerNote.Text = trainerError ?? (!trainerSupported ? UnsupportedTrainerNote() :
            !trainer.Installed ? $"Kerosene {StoryTrainer.Version} · " + (Releases.Packaged ? "内置，可离线安装。" : "首次安装需从作者发布页下载。") :
            trainer.QuickTools == TrainerQuickTools.Status.Conflict ? "快捷工具目录存在同名文件冲突，请移开同名文件后重试。" :
            trainer.UpdateAvailable ? $"可更新至 Kerosene {StoryTrainer.Version}。" +
                (trainer.CanAutoUpgrade ? "下次启动游戏时自动升级。" : "保留设置和启用状态。") :
            !trainer.HostHealthy ? "修改器主文件待修复。" :
            trainer.QuickTools == TrainerQuickTools.Status.Damaged ? "快捷工具已损坏，可离线修复。修复前会备份现有文件。" :
            !trainer.Enabled ? "已停用，保留修改器设置。" :
            !trainerMenu.QuickToolsEnabled ? "游戏菜单中已停用快捷工具，可在「扩展 → 扩展设置」重新启用。" :
            toolsOnly ? $"Kerosene {StoryTrainer.Version} · 已启用，下次启动游戏时会离线更新快捷工具。" : $"Kerosene {StoryTrainer.Version} · 已启用，下次启动游戏时加载。");
        TrainerInstall.Content = !trainer.Installed ? "安装并启用" : trainer.UpdateAvailable ? "更新修改器" :
            toolsOnly && trainer.QuickTools == TrainerQuickTools.Status.Outdated ? "更新快捷工具" : toolsOnly ? "修复快捷工具" : "修复文件";
        TrainerInstall.IsEnabled = !busy && trainerSupported && available && trainerError == null &&
            trainer.QuickTools != TrainerQuickTools.Status.Conflict;
        TrainerMenuHint.Text = trainerError != null ? "当前无法确认菜单呼出键。" :
            TrainerNeedsPreparation ? "完成引擎首次准备后可设置呼出键。" :
            !trainer.Installed ? $"安装并启用后，默认按 {TrainerMenuKey.Default} 呼出菜单。" :
            !trainerSupported ? (VodkaSelected ? $"修改器设置已保留，更新 {EngineName} 后生效。" :
                $"当前 LARP {currentVersion} 暂不支持修改器，设置已保留。") :
            trainer.UpdateAvailable ? "升级后会重新核对修改器的呼出键。" :
            !trainer.Enabled ? $"重新启用后，进游戏按 {trainerMenu.Key} 呼出菜单。" :
            !trainer.Healthy ? $"修复后，进游戏按 {trainerMenu.Key} 呼出菜单。" :
            $"按 {trainerMenu.Key} 打开或收起菜单。";
        if (trainer.Enabled && trainer.Healthy && UsesVodkaKeys && VodkaGuide.IsChecked == true && Value(Input) != "pad" && trainerMenu.ExplicitF2)
            TrainerMenuHint.Text += trainerMenu.Key == "F2" ? "呼出键与 F2 对照冲突，建议改用 Home。"
                : "修改器内有手动绑定的 F2，可在修改器里改键或关闭 F2 对照。";
        if (trainer.Enabled && trainer.Healthy && EngineKey is ("emu" or "clancy") && trainerMenu.Key is ("F5" or "F6" or "F7" or "F8" or "F9" or "F10"))
            TrainerMenuHint.Text += "该键可能与引擎快捷键冲突，建议改用 Home。";
        bool configured = trainer.HostHealthy && trainerError == null;
        TrainerPadHint.Text = TrainerNeedsPreparation ? "完成引擎首次准备后可使用手柄呼出修改器。" :
            !trainerSupported ? "当前引擎暂不可加载修改器。" : trainerError != null ? "无法确认当前手柄呼出键。" :
            trainer.UpdateAvailable ? "更新后可查看手柄呼出键。" : trainerMenu.PadHint;
        TrainerPadEnable.Visibility = configured && trainerMenu.PadCombo == null ? Visibility.Visible : Visibility.Collapsed;
        TrainerPadEnable.IsEnabled = TrainerInstall.IsEnabled;
        string favoritePath = configured && trainerMenu.WeaponCount > 0 ? "「收藏夹 → 武器」可领取已收藏的枪。" : "";
        TrainerWeaponHint.Text = (configured ? $"常用武器已收藏 {trainerMenu.WeaponCount}/{TrainerFavorites.Total}。{favoritePath}" : "") +
            "完整列表在「武器 → 发放武器」。枪位满时可能替换原枪。";
        TrainerFillFavorites.Visibility = configured && trainerMenu.WeaponCount < TrainerFavorites.Total ? Visibility.Visible : Visibility.Collapsed;
        TrainerFillFavorites.IsEnabled = TrainerInstall.IsEnabled;
        TrainerKeyControls.Visibility = trainer.Installed ? Visibility.Visible : Visibility.Collapsed;
        TrainerKeyControls.IsEnabled = TrainerInstall.IsEnabled;
        TrainerToggle.Visibility = trainer.Installed ? Visibility.Visible : Visibility.Collapsed;
        TrainerToggle.Content = trainer.Enabled ? "停用修改器" : "启用修改器";
        TrainerToggle.IsEnabled = !busy && (trainer.Enabled || (TrainerInstall.IsEnabled && trainer.Healthy));
    }

    void TrainerJump_Click(object sender, RoutedEventArgs e) => TrainerCard.BringIntoView();

    async void TrainerInstall_Click(object sender, RoutedEventArgs e)
    {
        var root = RootBox.Text;
        var runtime = VodkaSelected ? Vodka : null;
        await Work((progress, token) => Task.Run(() => StoryTrainer.Install(root, progress, token, vodka: runtime), token),
            !trainer.Installed ? "修改器已安装并启用。下次进入游戏按 Home 打开菜单。" :
            trainer.UpdateAvailable ? $"修改器已更新至 Kerosene {StoryTrainer.Version}，已保留启用状态和个人设置。" :
            trainer.HostHealthy && trainer.QuickTools == TrainerQuickTools.Status.Outdated ? "快捷工具已更新，下次启动游戏时生效。" :
            trainer.HostHealthy && trainer.QuickTools != TrainerQuickTools.Status.Current ? "快捷工具已修复。" : "修改器文件已修复。", true, trainerOnly: true);
    }

    async void TrainerToggle_Click(object sender, RoutedEventArgs e)
    {
        var root = RootBox.Text;
        bool enable = !trainer.Enabled;
        var runtime = VodkaSelected ? Vodka : null;
        await Work((_, _) => Task.Run(() => StoryTrainer.SetEnabled(root, enable, runtime)),
            enable ? "修改器已启用，下次启动游戏时加载。" : "修改器已停用，下次启动游戏时生效。", false, trainerOnly: true);
    }
    async void TrainerKeyApply_Click(object sender, RoutedEventArgs e)
    {
        if (TrainerKeyBox.SelectedItem is not string key) return;
        string root = RootBox.Text;
        await Work((_, _) => Task.Run(() => TrainerMenuKey.Set(root, key)),
            $"游戏菜单呼出键已设为 {key}，下次进入故事模式时生效。", false, trainerOnly: true);
    }
    async void TrainerPadEnable_Click(object sender, RoutedEventArgs e)
    {
        string root = RootBox.Text;
        await Work((_, _) => Task.Run(() => TrainerMenuKey.EnablePad(root)),
            "已恢复修改器的手柄输入，原组合键保留，下次启动生效。", false, trainerOnly: true);
    }
    async void TrainerFillFavorites_Click(object sender, RoutedEventArgs e)
    {
        string root = RootBox.Text;
        int count = 0;
        await Work((_, _) => Task.Run(() => count = TrainerMenuKey.AddWeaponFavorites(root)),
            "", false, () => count == 0 ? "常用武器已全部收藏。" : $"已添加 {count} 项收藏。下次启动后在「收藏夹 → 武器」领取。", trainerOnly: true);
    }
    void Status(string text,bool error=false)
    {
        StatusText.Text=text;
        StatusText.Foreground=error?Brushes.Firebrick:new SolidColorBrush(Color.FromRgb(48,87,67));
    }
    Preferences ReadPreferences(bool saveLaunch=false, bool saveVodka=false)
    {
        var next = prefs.WithProfiles();
        next.InstallRoot = RootBox.Text;
        next.GameDir = GameBox.Text;
        next.Channel = ChannelValue;
        next.Platform = Value(PlatformBox);
        next.Engine = EngineKey;
        var profile = next.Profile(EngineKey);
        if (VodkaSelected) profile.VodkaRoot = VodkaRootBox.Text;
        if (saveVodka)
        {
            if (EngineKey == "continued") next.ContinuedNative = Value(RendererBox) == "native";
            profile.VodkaConsole = Value(ConsoleMode);
            profile.VodkaResolution = Value(Resolution);
            profile.VodkaFrames = VodkaProfile.FrameOption(PictureFromControls());
            profile.VodkaInput = Value(Input);
            profile.VodkaFollowLarpKeys = FollowLarpKeys.IsChecked == true;
            profile.VodkaKeyGuideEnabled = VodkaGuide.IsChecked == true;
            profile.VodkaPerformanceHud = Value(MonitorMode);
            profile.VodkaHudOnLeft = Value(MonitorSide) == "left";
            profile.VodkaFps = VodkaProfile.LaunchRate(RuntimeKey, Fps.Text.Trim()) ? Fps.Text.Trim() : "default";
            profile.VodkaStreamBudget = Value(StreamBudget);
        }
        if (saveLaunch || saveVodka)
        {
            next.Gyro = ReadGyro();
            next.ButtonPrompts = Game.PromptChoice(Value(ButtonPrompts));
            next.Gameplay = ReadGameplay();
        }
        if (saveLaunch)
        {
            next.Console = Value(ConsoleMode);
            next.Input = Value(Input);
            next.PerformanceHud = Value(MonitorMode);
            next.HudOnLeft = Value(MonitorSide) == "left";
        }
        return next;
    }
    void StorePreferences(bool saveVodka=false)
    {
        var next = ReadPreferences(saveVodka:saveVodka);
        // Switching engines can propose a default folder without opening the picker.
        if (VodkaSelected) next.ValidateEngineRoot(EngineKey, VodkaRootBox.Text);
        next.Store(preferencesFolder);
        prefs=next;
    }
    async Task CheckOnline(bool automatic = false)
    {
        checking?.Cancel();
        if(TargetPlatform is not {} platform){checking=null;Refresh();return;}
        if(automatic && release!=null && !bundledOffer && checkError==null && LauncherUpdate.Recent(release.Checked)){checking=null;Refresh();return;}
        using var operation=new CancellationTokenSource();
        checking=operation;
        string channel=ChannelValue;
        Refresh();
        try
        {
            var fresh=await releases.Check(channel,operation.Token,platform);
            if(checking==operation && !closing && !VodkaSelected)
            {
                release=Releases.Packaged?Releases.PreferredOffer(fresh,platform,channel):fresh;
                bundledOffer=release!=fresh;cachedOnly=false;checkError=null;
                packageSource=PackageSource.Online;
                if(!busy) Status("已检查 LARP 官方发布。");
            }
        }
        catch(OperationCanceledException) when(operation.IsCancellationRequested){}
        catch(Exception ex)
        {
            if(checking==operation && !closing && !VodkaSelected)
            {
                LoadOffer();
                PackageSource source;
                try { source=await releases.OfflineSource(release,operation.Token); }
                catch(OperationCanceledException) when(operation.IsCancellationRequested){return;}
                if(checking!=operation || operation.IsCancellationRequested || closing || VodkaSelected ||
                   TargetPlatform!=platform || ChannelValue!=channel)return;
                packageSource=source;
                if(source==PackageSource.Embedded){bundledOffer=true;cachedOnly=false;}
                checkError=ex.Message+(source switch {
                    PackageSource.Embedded => " 内置 "+release!.BuildTag+" 可离线使用。",
                    PackageSource.VerifiedCache => " 本地 "+release!.BuildTag+" 完整包已通过校验。",
                    _ => " 当前通道没有可用的离线完整包。"
                });
                if(!busy) Status(checkError,true);
            }
        }
        finally{if(checking==operation){checking=null;if(!closing)Refresh();}}
    }
    Task CheckUpdates(bool automatic = false) => Task.WhenAll(VodkaSelected ? CheckVodka(automatic) : CheckOnline(automatic),CheckLauncher(automatic));
    async void Check_Click(object sender,RoutedEventArgs e)=>await CheckUpdates();
    void RefreshLauncher()
    {
        string local="启动器 v"+LauncherUpdate.Current.ToString(3);
        string state=launcherChecking!=null?"正在检查…":launcherError!=null?"检查失败 · "+launcherError:
            launcherOffer==null?"尚未检查":
            launcherFromCache?$"上次核对 {launcherOffer.Checked.ToLocalTime():MM-dd HH:mm} · 正式版 {launcherOffer.Tag}":
            launcherOffer.IsNewer?"可更新至 "+launcherOffer.Tag:
            LauncherUpdate.VersionOf(launcherOffer.Tag)==LauncherUpdate.Current?"已是最新正式版":"本机版本高于正式版 "+launcherOffer.Tag;
        LauncherStatus.Text=local+"  ·  "+state;
        if(launcherOffer!=null && launcherChecking==null && launcherError==null)
            LauncherStatus.ToolTip="上次核对 "+launcherOffer.Checked.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        else LauncherStatus.ToolTip=null;
        UpdateLauncherButton.Visibility=launcherOffer?.IsNewer==true && launcherError==null ? Visibility.Visible : Visibility.Collapsed;
        UpdateLauncherButton.IsEnabled=!busy && launcherChecking==null && launcherError==null;
    }
    async Task<LauncherOffer?> RefreshLauncherOffer(CancellationToken ct)
    {
        try
        {
            var fresh=await launcherUpdates.Check(ct);
            launcherOffer=fresh;
            launcherFromCache=false;
            launcherError=null;
            return fresh;
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
        catch(Exception ex)
        {
            launcherError=ex.Message;
            return null;
        }
    }
    async Task CheckLauncher(bool automatic)
    {
        if(launcherChecking!=null || automatic && launcherError==null && launcherOffer!=null && LauncherUpdate.Recent(launcherOffer.Checked)) return;
        using var operation=new CancellationTokenSource();
        launcherChecking=operation;
        Refresh();
        try { await RefreshLauncherOffer(operation.Token); }
        catch(OperationCanceledException) when(operation.IsCancellationRequested) { }
        finally { launcherChecking=null; if(!closing) Refresh(); }
    }
    async void UpdateLauncher_Click(object sender,RoutedEventArgs e)
    {
        if(busy || launcherChecking!=null || launcherError!=null || launcherOffer?.IsNewer!=true) return;
        bool handoff=false;
        string result="";
        await Work(async (progress,ct)=>
        {
            progress.Report(new("正在核对启动器的最新正式 Release…"));
            var offer=await RefreshLauncherOffer(ct) ?? throw new IOException(launcherError);
            if(!offer.IsNewer) { result="本机启动器无需更新。";return; }
            var cached=await launcherUpdates.Download(offer,progress,ct);
            progress.Report(new("正在准备替换启动器并重启…"));
            await Task.Run(()=>LauncherUpdate.HandOff(cached,offer,ct),ct);
            handoff=true;
            result="已校验新版启动器，即将重启。";
        },"",true,()=>result);
        if(handoff && !closing) Close();
    }
    async void Channel_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(!initialized)return;
        if(sender==PlatformBox && settingsError==null)
        {
            var preset=SelectedPreset;
            ShowRecommendation();
            // PlatformBox already points to the new GPU. Capture the displayed
            // values before mapping a custom NVIDIA configuration to Radeon.
            var controls = PictureFromControls();
            if (displayedPlatform == GpuPlatform.Nvidia && TargetPlatform == GpuPlatform.Amd)
                nvidiaSelection = preset == null ? controls : null;
            if (displayedPlatform == GpuPlatform.Amd && TargetPlatform == GpuPlatform.Nvidia && nvidiaSelection != null)
            {
                ShowPicture(MergePicture(nvidiaSelection.ForPlatform(GpuPlatform.Amd), controls, nvidiaSelection));
                nvidiaSelection = null;
                MatchPreset();
            }
            else if(preset!=null) ApplyPreset(preset);
            else { ShowPicture(controls); MatchPreset(); }
        }
        LoadOffer();Refresh();
        try{StorePreferences();}catch(Exception ex){Status(ex.Message,true);}
        if(networkOnLoad)await CheckOnline(automatic:true);
    }
    void SelectPath(bool component)
    {
        try
        {
            var initial=component?RootBox.Text:GameBox.Text;
            var dialog=new OpenFolderDialog{Title=component?"选择空目录或现有 Larp 组件目录":"选择含 game_scarlett_master.exe 的游戏本体目录",Multiselect=false};
            if(Directory.Exists(initial))dialog.InitialDirectory=initial;
            if(dialog.ShowDialog(this)!=true)return;
            var path=LocalFiles.BasePath(dialog.FolderName);
            if(component)
            {
                prefs.ValidateEngineRoot("larp", path);
                LocalFiles.ValidateInstallRoot(path);RootBox.Text=path;
                GameBox.Text=LocalFiles.GameAt(path)??GameBox.Text;
                LoadInstallation();LoadOffer();Refresh();if(networkOnLoad)_=CheckOnline();
            }
            else
            {
                if(!LocalFiles.GameExists(path))throw new IOException("此目录中找不到 "+LocalFiles.GameExe+"。");
                GameBox.Text=path;Refresh();Status("已选择游戏目录。");
            }
            StorePreferences();
        }
        catch(Exception ex){Status(ex.Message,true);}
    }
    void Root_Click(object sender,RoutedEventArgs e)=>SelectPath(true);
    void Game_Click(object sender,RoutedEventArgs e)=>SelectPath(false);

    void SaveSettings()
    {
        var root=LocalFiles.BasePath(RootBox.Text);
        var installer = new Installer(root);
        if(installer.NeedsRecovery)throw new IOException("请先恢复中断的安装。");
        using var guard=LocalFiles.Lock(root);
        LocalFiles.RequireStopped(root);
        if(LocalFiles.VersionAt(root)==null)throw new IOException("请先部署 LARP。");
        if(installer.MissingRuntimeFiles())throw new IOException("LARP 运行文件不完整，请先校验并修复。");
        if(GraphicsAdapters.Installed(root) is {} edition && edition!=TargetPlatform)throw new IOException("请先切换安装版本或选回当前显卡版本。");
        RefreshGameSettings(root);
        StoreLaunchSettings(root, ReadPicture());
    }
    async void Save_Click(object sender,RoutedEventArgs e)
    {
        if (busy) return;
        busy=true;Refresh();
        try
        {
            await PrepareSharedSaves();
            if (VodkaSelected) { SaveVodkaSettings(); Status($"{EngineName} 设置已保存，下次启动时生效。"); }
            else { SaveSettings(); Status("设置已保存，下次启动游戏时生效。"); }
        }
        catch(Exception ex){Status(ex.Message,true);}
        finally{busy=false;Refresh();if(quitAfterWork)Close();}
    }
    async void Play_Click(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        busy=true;Refresh();
        using var watch = new CancellationTokenSource();
        activeWork = watch;
        void Observe()
        {
            Status("正在等待游戏画面，首次启动可能需要编译着色器。停止等待不会关闭游戏。");
            StopWaitingButton.Visibility = Visibility.Visible;
        }
        try
        {
            await PrepareSharedSaves();
            watch.Token.ThrowIfCancellationRequested();
            if (!await ProtectProgress(watch.Token)) return;
            watch.Token.ThrowIfCancellationRequested();
            bool useVodka = VodkaSelected;
            string engine = useVodka ? EngineName : "LARP";
            if (useVodka) SaveVodkaSettings(); else SaveSettings();
            Status($"正在启动 {engine}…");
            bool rendered = await Game.Start(RootBox.Text, GameBox.Text, Value(ConsoleMode), Value(Input), Value(MonitorMode),
                Value(MonitorSide) == "left", watch.Token, Observe,
                (pid, log) => _ = ObservePipelines(pid, log, watch.Token), useVodka ? prefs : null, prefs.Gyro, prefs.ButtonPrompts, prefs.Gameplay);
            if (VodkaSelected == useVodka && (!useVodka || EngineName == engine))
                Status(rendered ? (EngineKey == "reborn" ? "游戏主窗口已出画面。暂停游戏后打开 Vodka Reborn，F9 切换性能面板。" :
                    $"{engine} 游戏主窗口已出画面。F10 打开画面与键位设置，F9 切换性能面板。") :
                    $"{engine} 仍在运行，尚未检测到主窗口出画面。可打开运行日志查看着色器编译进度。");
        }
        catch(OperationCanceledException) when(watch.IsCancellationRequested)
        {
            Status(StopWaitingButton.IsVisible ? "已停止等待。游戏进程会继续运行。" : "已取消启动。");
        }
        catch(Exception ex){Status(ex.Message,true);}
        finally
        {
            StopWaitingButton.Visibility = Visibility.Collapsed;
            activeWork=null;busy=false;Refresh();if(quitAfterWork)Close();
        }
    }
    void StopWaiting_Click(object sender, RoutedEventArgs e) => activeWork?.Cancel();
    async Task ObservePipelines(int pid, string log, CancellationToken stop)
    {
        int session = ++pipelineSession;
        string root = Path.GetDirectoryName(Path.GetDirectoryName(log))!;
        bool Watching() => !closing && !stop.IsCancellationRequested && session == pipelineSession &&
            root == EngineRoot;
        try
        {
            using var game = Process.GetProcessById(pid);
            var progress = new PipelineProgress();
            var elapsed = Stopwatch.StartNew();
            while (Watching() && !game.HasExited)
            {
                await Task.Run(() => progress.Poll(log, elapsed.Elapsed));
                if (!Watching() || game.HasExited) break;
                if (progress.Text.Length != 0)
                {
                    PipelineNote.Text = progress.Text;
                    PipelineNote.Visibility = Visibility.Visible;
                }
                else PipelineNote.Visibility = Visibility.Collapsed;
                if (progress.Ready) { await Task.Delay(6000); break; }
                await Task.Delay(elapsed.Elapsed.TotalMinutes >= 2 ? 5000 : 1800);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or Win32Exception) { /* Log telemetry is optional. */ }
        finally { if (session == pipelineSession) PipelineNote.Visibility = Visibility.Collapsed; }
    }
    async Task Work(Func<IProgress<WorkProgress>,CancellationToken,Task> perform,string success,bool allowCancel,Func<string>? completed=null,
        bool trainerOnly = false)
    {
        if(busy)return;
        busy=true;
        using var operation=new CancellationTokenSource();
        activeWork=operation;
        CancelButton.Visibility=allowCancel?Visibility.Visible:Visibility.Collapsed;
        CancelButton.IsEnabled=true;
        ProgressBar.Visibility=Visibility.Visible;ProgressBar.IsIndeterminate=true;
        Refresh();
        string result=success;bool error=false;
        var progress=new Progress<WorkProgress>(p=>
        {
            if(activeWork!=operation)return;
            Status(p.Text);
            ProgressBar.IsIndeterminate=p.Percent<0;
            if(p.Percent>=0)ProgressBar.Value=Math.Clamp(p.Percent,0,100);
        });
        try{await perform(progress,operation.Token);if(completed!=null)result=completed();}
        catch(OperationCanceledException){result="操作已取消。";error=false;}
        catch(Exception ex){result=ex.Message;error=true;}
        finally
        {
            activeWork=null;busy=false;
            CancelButton.Visibility=Visibility.Collapsed;ProgressBar.Visibility=Visibility.Collapsed;
            if (trainerOnly || VodkaSelected) { LoadTrainerState(keepChoice: trainerOnly); Refresh(); } else LoadInstallation(false);
            Status(result,error);
            if(quitAfterWork)Close();
        }
    }
    async Task Deploy(string? local,ReleaseInfo? specific=null,bool explicitSwitch=false)
    {
        Installer installer;
        try{installer=new Installer(RootBox.Text);}catch(Exception ex){Status(ex.Message,true);return;}
        if(installer.NeedsRecovery)
        {
            await Work(async (_,_)=>{await Task.Run(installer.Recover);LoadInstallation();},"已恢复上次操作前的版本。",false);
            return;
        }
        var target=specific??release;
        if(target==null){Status("请选择显卡版本或检查官方发布。",true);return;}
        if(target.Platform!=TargetPlatform){Status("完整包与所选显卡版本不匹配。",true);return;}
        bool downgrade = explicitSwitch && currentVersion!=null && ReleaseInfo.CompareVersions(target.BuildTag,currentVersion)<0;
        if (downgrade &&
            MessageBox.Show(this,$"将从 {currentVersion} 切换至稳定版 {target.BuildTag}，保留存档与设置。首次启动可能重新编译着色器。继续吗？",
                "切换至稳定版",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if (target.Preview && currentVersion!=target.BuildTag &&
            MessageBox.Show(this,$"{target.BuildTag} 是候选测试版，可能出现卡顿或崩溃。首次启动可能需要重新编译着色器。故事模式修改器将暂停加载。存档和设置会保留。继续安装吗？",
                "安装 LARP 候选版",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if (!target.Preview && trainer.Enabled && StoryTrainer.Supports(currentVersion) && !StoryTrainer.Supports(target.BuildTag) &&
            MessageBox.Show(this,$"安装 {target.BuildTag} 后将暂停加载故事模式修改器，设置会保留。继续更新吗？",
                "修改器兼容性",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(Switching && MessageBox.Show(this,"将此目录切换到 "+target.Platform.Label()+" 版，并备份原有运行文件和着色器缓存。继续吗？",
            "切换显卡版本",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        bool fresh=currentVersion==null && !needsRepair;
        var game=GameBox.Text;
        Picture? initial=null;
        try{ LocalFiles.ValidateInstallRoot(installer.Root);LocalFiles.RequireStopped(installer.Root); if(fresh)initial=ReadPicture();StorePreferences(); }
        catch(Exception ex){Status(ex.Message,true);return;}
        string success = fresh ? "已部署 "+target.BuildTag+(LocalFiles.GameExists(game)?"，可以启动游戏。":"。请选择游戏本体目录。") :
            "已完成 "+target.BuildTag+" 的安装与校验。";
        await Work(async(progress,ct)=>
        {
            var zip=await releases.Package(target,progress,ct,local,offline:packageSource!=PackageSource.Online);
            await installer.Install(zip,target,game,progress,ct,allowPinnedSwitch:downgrade);
            if(initial!=null)
            {
                using var guard=LocalFiles.Lock(installer.Root);
                LocalFiles.RequireStopped(installer.Root);
                StoreLaunchSettings(installer.Root, initial);
                ShowPicture(initial);
            }
        },success,true,()=>success+installer.CleanupMessage);
    }
    async void Install_Click(object sender,RoutedEventArgs e)
    {
        if (VodkaSelected) await DeployVodka();
        else await Deploy(null);
    }
    async void Offline_Click(object sender,RoutedEventArgs e)
    {
        if(TargetPlatform is {} platform)await Deploy(null,Releases.BuiltIn(platform),explicitSwitch:true);
    }
    async void Zip_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Title="选择所选通道对应的官方 FULL.zip",Filter="官方完整包 (*.zip)|*.zip",CheckFileExists=true};
        if(dialog.ShowDialog(this)==true && TargetPlatform is {} platform)
        {
            try
            {
                var chosen=await Releases.IdentifyZip(dialog.FileName,release,Releases.BuiltIn(platform),CancellationToken.None);
                if(!closing && TargetPlatform==platform) await Deploy(dialog.FileName,chosen);
            }
            catch(Exception ex){Status(ex.Message,true);}
        }
    }
    async void Rollback_Click(object sender,RoutedEventArgs e)
    {
        if(previousVersion==null)return;
        string version=previousVersion;
        if(MessageBox.Show(this,"将还原运行文件至 "+version+"，并恢复该版本的着色器缓存（如有）。继续吗？","还原 LARP",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var installer=new Installer(RootBox.Text);
        var success="已还原至 "+version+"。";
        await Work(async(progress,_)=>{progress.Report(new("正在校验还原点并恢复上一版"));await Task.Run(installer.Rollback);LoadInstallation();},success,false,()=>success+installer.CleanupMessage);
    }
    void AutoCleanCache_Click(object sender,RoutedEventArgs e)
    {
        try
        {
            bool enabled=AutoCleanCache.IsChecked==true;
            new Installer(RootBox.Text).SetAutoCleanCache(enabled);
            Status(enabled?"已开启旧缓存自动清理。":"已关闭旧缓存自动清理。");
        }
        catch(Exception ex){LoadInstallation(false);Status(ex.Message,true);}
    }
    async void ReviewCache_Click(object sender,RoutedEventArgs e)
    {
        var installer=new Installer(RootBox.Text);
        string message="";
        await Work(async(progress,ct)=>
        {
            progress.Report(new("正在核对旧缓存的归属、格式和大小…"));
            var preview=await Task.Run(()=>installer.ScanArchivedCache(ct),ct);
            ct.ThrowIfCancellationRequested();
            if(preview.Count==0){message="未发现可安全清理的旧缓存。";return;}
            message=$"可清理 {preview.Count:N0} 个旧缓存文件，共 {preview.Size}。";
            if(MessageBox.Show(this,message+"\n\n保留当前和最近一份回退缓存。清理后，如还原到更早的版本，LARP 会按需重建缓存。现在清理吗？",
                "清理旧版缓存",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            progress.Report(new("正在清理刚才核对过的旧缓存…"));
            message=(await Task.Run(()=>installer.CleanScannedCache(preview,ct),ct)).CleanedText;
        },"",true,()=>message);
    }
    void Cancel_Click(object sender,RoutedEventArgs e)
    {
        activeWork?.Cancel();CancelButton.IsEnabled=false;Status("正在取消，等待当前文件操作结束…");
    }
    void Crash_Click(object sender, RoutedEventArgs e)
    {
        bool vodka = VodkaSelected;
        var note = LarpCrashNote;
        try
        {
            note.Text = EngineCrash.LatestReport(vodka ? VodkaRootBox.Text : RootBox.Text, EngineName);
        }
        catch (Exception ex) { note.Text = "读取异常记录失败。" + ex.Message; }
    }
    void Logs_Click(object sender,RoutedEventArgs e)
    {
        try{Process.Start(new ProcessStartInfo(Path.Combine(EngineRoot,"logs")){UseShellExecute=true});}
        catch(Exception ex){Status(ex.Message,true);}
    }
    void OpenWebsite(string address)
    {
        try{Process.Start(new ProcessStartInfo(address){UseShellExecute=true});}
        catch(Exception ex){Status(ex.Message,true);}
    }
    void Page_Click(object sender,RoutedEventArgs e)=>OpenWebsite(release?.Page??GitHubReleases.LarpReleases);
    void LauncherPage_Click(object sender,RoutedEventArgs e)=>OpenWebsite(LauncherUpdate.Page);
    void Share_RequestNavigate(object sender,RequestNavigateEventArgs e)
    {
        e.Handled=true;
        OpenWebsite(e.Uri.OriginalString);
    }
    void OnClosing(object? sender,CancelEventArgs e)
    {
        if(busy){e.Cancel=true;quitAfterWork=true;activeWork?.Cancel();Status("正在结束当前操作，完成后管理器会自动关闭。");return;}
        closing=true;checking?.Cancel();launcherChecking?.Cancel();vodkaChecking?.Cancel();
    }
}
