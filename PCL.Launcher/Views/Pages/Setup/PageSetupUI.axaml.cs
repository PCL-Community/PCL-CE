using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.App.Media;
using PCL.Core.App.Tools;
using PCL.Core.Media;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Core.UI.Background;
using PCL.Core.UI.Hints;
using PCL.Core.UI.Theme;
using PCL.Core.Utils.Validate;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Controls.Common;
using PCL.Views.Pages.Launch;
using PCL.Views.Shell;

namespace PCL.Views.Pages.Setup;

/// <summary>
/// 外观设置页：窗口透明度、深浅色模式、配色主题、字体、标题栏类型、背景、背景音乐、自定义主页与功能隐藏。 状态与配置写入由
/// <see cref="PageSetupUIViewModel" /> 承担；页面负责动态控件构建、文件选择与标题栏刷新。
/// </summary>
public partial class PageSetupUI : MyPageRight, ISetupResetPage
{
    private static readonly (string Tag, string Key)[] ThemeColorKeys =
    [
        (nameof(ColorTheme.SkyBlue), "Setup.Ui.Theme.Color.SkyBlue"),
        (nameof(ColorTheme.CatBlue), "Setup.Ui.Theme.Color.CatBlue"),
        (nameof(ColorTheme.DeathBlue), "Setup.Ui.Theme.Color.CrashBlue"),
        (nameof(ColorTheme.HmclBlue), "Setup.Ui.Theme.Color.Hmcl")
    ];

    private readonly BackgroundFfmpegSettings _FfmpegSettings;
    private readonly List<MyCheckBox> _hideChecks = [];
    private readonly MyRadioBox[] _homepageRadios;
    private readonly MyRadioBox[] _logoTypeRadios;
    private readonly MyRadioBox[] _macTitleBarStyleRadios;
    private readonly List<ColorTheme> _themeColorOptions = [];
    private int _backgroundStateGeneration;
    private bool _backgroundStateSubscribed;
    private bool _clearingBackground;
    private bool _loaded;
    private bool _reloading;
    private bool _selectingLogo;

    public PageSetupUI()
    {
        InitializeComponent();
        PanScroll = PanBack;
        _FfmpegSettings = this.TryFindResource(
                "BackgroundFfmpegSettings",
                out var ffmpegSettingsResource)
            && ffmpegSettingsResource is BackgroundFfmpegSettings ffmpegSettings
                ? ffmpegSettings
                : throw new InvalidOperationException(
                    "BackgroundFfmpegSettings resource is missing.");
        _logoTypeRadios = [RadioLogoType0, RadioLogoType1, RadioLogoType2, RadioLogoType3];
        _homepageRadios = [RadioCustomType0, RadioCustomType1, RadioCustomType2, RadioCustomType3];
        _macTitleBarStyleRadios = [RadioMacTitleBarStyle0, RadioMacTitleBarStyle1];

        SliderLauncherOpacity.getHintText =
            new Func<object, object>(PageSetupUIViewModel.FormatLauncherOpacityHint);
        SliderBackgroundOpacity.getHintText =
            new Func<object, object>(PageSetupUIViewModel.FormatBackgroundOpacityHint);
        SliderBlurValue.getHintText =
            new Func<object, object>(PageSetupUIViewModel.FormatPixelHint);
        SliderMusicVolume.getHintText =
            new Func<object, object>(PageSetupUIViewModel.FormatMusicVolumeHint);

        SelectorColorMode.SelectionChanged += (_, index, raiseByMouse) =>
        {
            if (!raiseByMouse) return;
            WriteIfReady(() =>
            {
                Config.Preference.Theme.ColorMode = index switch
                {
                    1 => ColorMode.Light,
                    2 => ColorMode.Dark,
                    _ => ColorMode.System
                };
                ViewModel.RefreshVisibleMode();
            });
        };

        PickerLightColor.ColorPicked += (_, color) =>
            WriteIfReady(() => ViewModel.ApplyLightCustomColor(color));
        PickerDarkColor.ColorPicked += (_, color) =>
            WriteIfReady(() => ViewModel.ApplyDarkCustomColor(color));
        PickerLightColor.HueSpreadPicked += (_, hueSpread) =>
            WriteIfReady(() => ViewModel.ApplyLightHueSpread(hueSpread));
        PickerDarkColor.HueSpreadPicked += (_, hueSpread) =>
            WriteIfReady(() => ViewModel.ApplyDarkHueSpread(hueSpread));

        TextCustomNet.ValidateRules.Add(
            new HttpValidator
            {
                AllowsNullOrEmpty = true
            });
        TextCustomNet.ValidatedTextChanged += (_, _) => WriteIfReady(() =>
        {
            Config.Preference.Homepage.CustomUrl = TextCustomNet.Text ?? string.Empty;
            ViewModel.CustomNetText = TextCustomNet.Text ?? string.Empty;
        });

        var supportsTitleBarStyle = ApplicationRuntime.Current.Platform.Capabilities
            .SupportsTitleBarStyleSelection;
        foreach (var radio in _macTitleBarStyleRadios)
            radio.IsEnabled = supportsTitleBarStyle;
        if (!supportsTitleBarStyle)
        {
            LabMacTitleBarStyle.Bind(
                TextBlock.ForegroundProperty,
                new DynamicResourceExtension(InputTheme.DisabledTextKey));
            PanMacTitleBarStyle.SetLocalizedValue(
                ToolTip.TipProperty,
                "Setup.Ui.Logo.MacTitleBarStyle.OnlyMacOS");
        }

        foreach (var (index, radio) in _macTitleBarStyleRadios.Index())
            radio.Check += (_, _) => WriteIfReady(() =>
            {
                if (!radio.Checked) return;
                Config.Preference.MacTitleBarStyle = index;
                _RefreshLogoTypeLock();
            });
        CheckLockWindowSize.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.LockWindowSize = CheckLockWindowSize.Checked == true);
        CheckShowLaunchingHint.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.ShowLaunchingHint = CheckShowLaunchingHint.Checked == true);
        CheckBackgroundPlainOnly.Change += (_, _) => WriteIfReady(() =>
        {
            Config.Preference.Background.PlainOnly = CheckBackgroundPlainOnly.Checked == true;
            BackgroundHost.Current?.ApplyPlainOnlySetting();
            ApplyPlainOnlyVisibility();
        });
        CheckBackgroundColorful.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.Background.BackgroundColorful =
                CheckBackgroundColorful.Checked == true);
        CheckLogoLeft.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.TopBarLeftAlign = CheckLogoLeft.Checked == true);
        CheckBlur.Change += (_, _) => WriteIfReady(() =>
        {
            if (Config.Preference.Background.PlainOnly) return;
            Config.Preference.Blur.IsEnabled = CheckBlur.Checked == true;
            PanBlurValue.IsVisible = CheckBlur.Checked == true;
        });

        CheckMusicRandom.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.Music.ShufflePlayback = CheckMusicRandom.Checked == true);
        CheckMusicAuto.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.Music.StartOnStartup = CheckMusicAuto.Checked == true);
        CheckMusicStart.Change += (_, _) => WriteIfReady(() =>
        {
            Config.Preference.Music.StartInGame = CheckMusicStart.Checked == true;
            if (CheckMusicStart.Checked == true && CheckMusicStop.Checked == true)
                CheckMusicStop.Checked = false;
        });
        CheckMusicStop.Change += (_, _) => WriteIfReady(() =>
        {
            Config.Preference.Music.StopInGame = CheckMusicStop.Checked == true;
            if (CheckMusicStop.Checked == true && CheckMusicStart.Checked == true)
                CheckMusicStart.Checked = false;
        });
        CheckMusicSMTC.Change += (_, _) => WriteIfReady(() =>
            Config.Preference.Music.EnableSMTC = CheckMusicSMTC.Checked == true);

        foreach (var (index, radio) in _logoTypeRadios.Index())
            radio.Check += (_, _) => WriteIfReady(() =>
            {
                if (!radio.Checked) return;
                Config.Preference.WindowTitleType = (LauncherTitleType)index;
                RefreshLogoPanels();
                RefreshTitleBar();
            });

        foreach (var (type, radio) in _homepageRadios.Index())
        {
            radio.Check += (_, _) => WriteIfReady(() =>
            {
                if (!radio.Checked) return;
                var home = Config.Preference.Homepage;
                if (type == 3
                    && string.IsNullOrEmpty(home.SelectedPresetId)
                    && ViewModel.SelectedHomepagePreset is { } preset)
                    home.SelectedPresetId = preset.Id;
                home.Type = type;
                RefreshHomepagePanels();
            });
        }

        ComboUiFont.SelectionChanged += (_, _) =>
            WriteIfReady(() => Config.Preference.Font = ComboUiFont.SelectedFontTag);
        ComboUiMotdFont.SelectionChanged += (_, _) =>
            WriteIfReady(() => Config.Preference.MotdFont = ComboUiMotdFont.SelectedFontTag);

        BtnLauncherDonate.Click += (_, _) => Basics.OpenPath("https://afdian.com/a/LTCat");
        BtnLogoChange.Click += (_, _) => OnChangeLogo();
        BtnLogoDelete.Click += (_, _) => OnDeleteLogo();
        BtnBackgroundOpen.Click += (_, _) => OpenBackgroundFolder();
        BtnBackgroundRefresh.Click += async (_, _) => await RefreshBackgroundAsync();
        BtnBackgroundClear.Click += async (_, _) => await ClearBackgroundAsync();
        BtnMusicOpen.Click += (_, _) => OpenFolder(MusicFolder);
        BtnMusicRefresh.Click += (_, _) =>
        {
            if (MediaService.Current is not { IsMusicAvailable: true } media)
            {
                HintService.Show(Hints.Error(Lang.Text("Music.Error.OperationFailed")));
                RefreshMusicState();
                return;
            }

            media.RefreshMusic(true);
            RefreshMusicState();
        };
        BtnMusicClear.Click += async (_, _) => await ClearMusicAsync();
        BtnCustomRefresh.Click += (_, _) =>
        {
            PageLaunchRight.Current?.ForceRefresh();
            HintService.Show(Hints.Success(Lang.Text("Setup.Ui.Homepage.Refresh.Success")));
        };
        BtnCustomTutorial.Click += (_, _) =>
            Basics.OpenPath("https://docs.pclc.cc/ce/customization/xaml-format");
        BtnCustomFolder.Click += (_, _) => OpenFolder(Paths.Data);

        BuildHideGrid();
        BuildThemeColorItems();
        DataContext = ViewModel;

        HiddenFeatureState.Changed += OnHiddenFeatureStateChanged;

        Loaded += (_, _) =>
        {
            ThemeService.ColorModeChanged -= OnThemeColorModeChanged;
            ThemeService.ColorModeChanged += OnThemeColorModeChanged;
            if (_loaded) return;
            _loaded = true;
            if (!_navigated) Reload();
            ViewModel.ShowLauncherHint();
        };
        Loaded += (_, _) => SubscribeBackgroundState();
        Unloaded += (_, _) =>
        {
            ThemeService.ColorModeChanged -= OnThemeColorModeChanged;
            UnsubscribeBackgroundState();
        };
    }

    public PageSetupUIViewModel ViewModel { get; } = new();

    public void Reset()
    {
        try
        {
            Config.Preference.Reset();
            Reload();
            HiddenFeatureState.Notify();
            HintService.Show(Hints.Success(Lang.Text("Setup.Ui.Initialized"), false));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Ui.Error.InitFailed"),
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Ui.Error.InitFailed"));
        }
    }

    private void OnThemeColorModeChanged(bool isDarkMode, ColorTheme theme)
    {
        ViewModel.RefreshVisibleMode();
    }

    private void SubscribeBackgroundState()
    {
        if (_backgroundStateSubscribed) return;
        _backgroundStateSubscribed = true;
        BackgroundHost.StateChanged += OnBackgroundStateChanged;
    }

    private void UnsubscribeBackgroundState()
    {
        if (!_backgroundStateSubscribed) return;
        _backgroundStateSubscribed = false;
        BackgroundHost.StateChanged -= OnBackgroundStateChanged;
    }

    private void OnBackgroundStateChanged()
    {
        _ = RefreshBackgroundStateAsync();
    }

    private bool _navigated;

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        PanBack.ScrollToHome();
        if (_navigated || !_loaded) Reload();
        _navigated = true;
    }

    public void Reload()
    {
        _reloading = true;
        try
        {
            ViewModel.Reload(_themeColorOptions);
            var colorMode = Config.Preference.Theme.ColorMode;
            SelectorColorMode.Select(
                colorMode switch
                {
                    ColorMode.Light => 1,
                    ColorMode.Dark => 2,
                    _ => 0
                },
                false);
            _macTitleBarStyleRadios[Math.Clamp(Config.Preference.MacTitleBarStyle, 0, 1)]
                .SetChecked(true, false);
            CheckLockWindowSize.Checked = Config.Preference.LockWindowSize;
            CheckShowLaunchingHint.Checked = Config.Preference.ShowLaunchingHint;

            CheckBlur.Checked = Config.Preference.Blur.IsEnabled;

            ComboUiFont.SelectedFontTag = Config.Preference.Font;
            ComboUiMotdFont.SelectedFontTag = Config.Preference.MotdFont;

            CheckBackgroundPlainOnly.Checked = Config.Preference.Background.PlainOnly;
            ApplyPlainOnlyVisibility();
            CheckBackgroundColorful.Checked = Config.Preference.Background.BackgroundColorful;

            CheckLogoLeft.Checked = Config.Preference.TopBarLeftAlign;
            _RefreshLogoTypeLock();

            CheckMusicRandom.Checked = Config.Preference.Music.ShufflePlayback;
            CheckMusicAuto.Checked = Config.Preference.Music.StartOnStartup;
            CheckMusicStart.Checked = Config.Preference.Music.StartInGame;
            CheckMusicStop.Checked = Config.Preference.Music.StopInGame;
            CheckMusicSMTC.Checked = Config.Preference.Music.EnableSMTC;

            var type = Config.Preference.Homepage.Type;
            _homepageRadios[type is >= 0 and <= 3 ? type : 0].SetChecked(true, false);
            TextCustomNet.Text = Config.Preference.Homepage.CustomUrl;
            RefreshHomepagePanels();

            RefreshFeatureHideState();
            ReloadHideChecks();
        }
        finally
        {
            _reloading = false;
        }

        _ = RefreshBackgroundStateAsync();
        RefreshMusicState();
    }

    private void ApplyPlainOnlyVisibility()
    {
        var plainOnly = Config.Preference.Background.PlainOnly;
        PanelBlur.IsVisible = !plainOnly;
        PanBlurValue.IsVisible = !plainOnly && CheckBlur.Checked == true;
        LabBackgroundDisabled.IsVisible = plainOnly;
        PanBackgroundContent.IsVisible = !plainOnly;
    }

    private void WriteIfReady(Action action)
    {
        if (_reloading) return;
        try
        {
            action();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, Lang.Text("Setup.Ui.Error.LoadFailed"));
        }
    }

    #region 主题色

    private void BuildThemeColorItems()
    {
        var supportsCustomThemes = ThemeService.SupportsCustomThemes;
        _themeColorOptions.Clear();
        var count = Basics.IsAprilFool ? ThemeColorKeys.Length : ThemeColorKeys.Length - 1;
        for (var i = 0; i < count; i++)
            _themeColorOptions.Add(Enum.Parse<ColorTheme>(ThemeColorKeys[i].Tag));
        if (supportsCustomThemes)
            _themeColorOptions.Add(ColorTheme.Custom);

        foreach (var combo in new[]
                 {
                     ComboLightColor,
                     ComboDarkColor
                 })
        {
            combo.Items.Clear();
            for (var i = 0; i < count; i++)
            {
                var item = new MyComboBoxItem();
                item.SetLocalizedValue(
                    ContentControl.ContentProperty,
                    ThemeColorKeys[i].Key);
                combo.Items.Add(item);
            }

            if (supportsCustomThemes)
            {
                var item = new MyComboBoxItem();
                item.SetLocalizedValue(
                    ContentControl.ContentProperty,
                    "Setup.Ui.Theme.Color.Custom");
                combo.Items.Add(item);
            }
        }
    }

    #endregion

    #region 标题栏与主页

    private void RefreshLogoPanels()
    {
        var type = _IsLogoTypeLocked() ? LauncherTitleType.None : Config.Preference.WindowTitleType;
        CheckLogoLeft.IsVisible = type == LauncherTitleType.None;
        PanLogoText.IsVisible = type == LauncherTitleType.Text;
        PanLogoChange.IsVisible = type == LauncherTitleType.Image;
    }

    private static bool _IsLogoTypeLocked()
    {
        return ApplicationRuntime.Current.Platform.Capabilities.SupportsTitleBarStyleSelection
            && Config.Preference.MacTitleBarStyle >= 1;
    }

    private void _RefreshLogoTypeLock()
    {
        var locked = _IsLogoTypeLocked();
        var type = locked ? 0 : (int)Config.Preference.WindowTitleType;
        var reloading = _reloading;
        _reloading = true;
        try
        {
            if (type >= 0 && type < _logoTypeRadios.Length)
                _logoTypeRadios[type].SetChecked(true, false);
        }
        finally
        {
            _reloading = reloading;
        }

        foreach (var radio in _logoTypeRadios)
            radio.IsEnabled = !locked;
        RefreshLogoPanels();
    }

    private void RefreshHomepagePanels()
    {
        var type = Config.Preference.Homepage.Type;
        PanCustomLocal.IsVisible = type == 1;
        PanCustomNet.IsVisible = type == 2;
        PanCustomPreset.IsVisible = type == 3;

        HintCustomMigrationWarn.IsVisible = type != 0;
        var showHint = type is 1 or 2;
        HintCustom.IsVisible = showHint;
        HintCustomWarn.IsVisible = showHint && !States.Hint.UntrustedHomepage;
        if (showHint)
        {
            HintCustom.SetLocalizedValue(
                MyHint.TextProperty,
                type == 1
                    ? "Setup.Ui.Homepage.LocalFile.Hint"
                    : "Setup.Ui.Homepage.NetUpdate.Hint");
            CustomEventService.SetEventType(
                HintCustom,
                type == 2 ? EventType.OpenUrl : EventType.None);
            CustomEventService.SetEventData(
                HintCustom,
                type == 2
                    ? "https://github.com/PCL-Community/PCL-CE/discussions"
                    : "");
        }

        CardCustom.TriggerForceResize();
    }

    private static void RefreshTitleBar()
    {
        var window = Application.Current?.ApplicationLifetime is
            IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;
        var titleBar = window?.GetVisualDescendants().OfType<TitleBar>().FirstOrDefault();
        if (titleBar is null) return;
        titleBar.RefreshTitleAppearance();
        if (Config.Preference.WindowTitleType == LauncherTitleType.Image
            && titleBar.FindControl<MyImage>("ImageTitleLogo") is { } image)
        {
            image.Source = null;
            image.Source = LogoPath;
        }
    }

    #endregion

    #region 背景

    private static string BackgroundFolder => Path.Combine(Paths.Data, "Pictures");

    private async Task RefreshBackgroundStateAsync()
    {
        var generation = Interlocked.Increment(ref _backgroundStateGeneration);
        try
        {
            var count = await Task.Run(() =>
                BackgroundContent.Count(BackgroundFolder));
            if (generation != Volatile.Read(ref _backgroundStateGeneration)) return;

            var plainOnly = Config.Preference.Background.PlainOnly;
            ViewModel.ApplyBackgroundState(count > 0 && !plainOnly, count);
            ApplyPlainOnlyVisibility();

            var paused = BackgroundHost.Current?.IsGaming == true
                && Config.Preference.Background.AutoPauseVideo;
            BtnBackgroundRefresh.IsEnabled = !paused && !_clearingBackground;
            BtnBackgroundRefresh.SetLocalizedValue(
                ToolTip.TipProperty,
                paused
                    ? "Setup.Ui.Background.PauseVideo.ToolTip"
                    : "Setup.Ui.Background.Refresh.ToolTip");
            ToolTip.SetShowOnDisabled(BtnBackgroundRefresh, true);
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _backgroundStateGeneration)) return;
            LauncherCommon.Log(ex, "刷新背景状态失败");
        }
    }

    private async Task RefreshBackgroundAsync()
    {
        try
        {
            var result = await BackgroundHost.RequestRefreshAsync();
            await RefreshBackgroundStateAsync();

            switch (result.Status)
            {
                case BackgroundRefreshStatus.Success:
                    HintService.Show(
                        Hints.Success(
                            Lang.Text(
                                "Setup.Ui.Background.Refresh.Success",
                                result.Path is null
                                    ? string.Empty
                                    : Path.GetFileName(result.Path)),
                            false));
                    break;

                case BackgroundRefreshStatus.NoContent:
                    HintService.Show(
                        Hints.Error(Lang.Text("Setup.Ui.Background.NoAvailableContent")));
                    break;

                case BackgroundRefreshStatus.FfmpegMissing:
                {
                    var probe = BackgroundHost.Current?.LastFfmpegProbe;
                    HintService.Show(
                        probe is { Availability: FfmpegAvailability.Invalid }
                            ? Hints.Error(
                                Lang.Text(
                                    "Setup.Ui.Background.Ffmpeg.Invalid",
                                    probe.Error ?? probe.ExecutablePath ?? string.Empty))
                            : Hints.Warning(Lang.Text("Setup.Ui.Background.Ffmpeg.NotFound")));
                    break;
                }

                case BackgroundRefreshStatus.Canceled:
                    break;

                default:
                    if (!string.IsNullOrWhiteSpace(result.Detail))
                        LauncherCommon.Log(
                            $"刷新背景内容失败：{result.Detail}",
                            LauncherLogLevel.Debug);
                    HintService.Show(
                        Hints.Error(Lang.Text("Setup.Ui.Background.Refresh.Failed")));
                    break;
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "刷新背景内容失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Ui.Background.Refresh.Failed"));
        }
    }

    private static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Basics.OpenPath(folder);
    }

    private static void OpenBackgroundFolder()
    {
        OpenFolder(BackgroundFolder);
    }

    private async Task ClearBackgroundAsync()
    {
        ViewModel.BackgroundClearEnabled = false;
        _clearingBackground = true;
        BtnBackgroundRefresh.IsEnabled = false;
        try
        {
            if (!await ViewModel.ConfirmBackgroundClearAsync()) return;
            if (BackgroundHost.Current is { } background) await background.ClearAsync();
            await Task.Run(() =>
            {
                if (Directory.Exists(BackgroundFolder))
                    Directory.Delete(BackgroundFolder, true);
                Directory.CreateDirectory(BackgroundFolder);
            });
            await BackgroundHost.RequestRefreshAsync();
            await RefreshBackgroundStateAsync();
            HintService.Show(Hints.Success(Lang.Text("Setup.Ui.Background.Clear.Success")));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "清空背景内容失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Ui.Error.OperationFailed"));
        }
        finally
        {
            ViewModel.BackgroundClearEnabled = true;
            _clearingBackground = false;
            BtnBackgroundRefresh.IsEnabled = true;
            await RefreshBackgroundStateAsync();
        }
    }

    #endregion

    #region 背景音乐

    private static string MusicFolder => Path.Combine(Paths.Data, "Musics");

    private void RefreshMusicState()
    {
        try
        {
            var service = MediaService.Current;
            var count = service?.MusicCount
                ?? PageSetupUIViewModel.CountContentFiles(MusicFolder);
            var hasMusic = count > 0;
            var musicAvailable = !hasMusic || service?.IsMusicAvailable == true;
            ViewModel.ApplyMusicState(hasMusic, count);
            BtnMusicRefresh.IsEnabled = musicAvailable;
            BtnMusicRefresh.SetLocalizedValue(
                ToolTip.TipProperty,
                musicAvailable
                    ? "Setup.Ui.Music.Refresh.ToolTip"
                    : "Tools.GameLink.Finish.Unavailable");
            ToolTip.SetShowOnDisabled(BtnMusicRefresh, true);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "刷新背景音乐状态失败");
        }
    }

    private async Task ClearMusicAsync()
    {
        ViewModel.MusicClearEnabled = false;
        try
        {
            if (!await ViewModel.ConfirmMusicClearAsync()) return;
            HintService.Show(Hints.Info(Lang.Text("Setup.Ui.Music.Deleting")));

            MediaService.Current?.ClearMusic();
            await Task.Run(() =>
            {
                if (Directory.Exists(MusicFolder))
                    Directory.Delete(MusicFolder, true);
                Directory.CreateDirectory(MusicFolder);
            });
            MediaService.Current?.RefreshMusic(false);
            RefreshMusicState();
            HintService.Show(Hints.Success(Lang.Text("Setup.Ui.Music.Delete.Success")));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "清空背景音乐失败",
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Ui.Error.OperationFailed"));
        }
        finally
        {
            ViewModel.MusicClearEnabled = true;
        }
    }

    #endregion

    #region 标题栏图片

    private static string LogoPath => Path.Combine(Paths.Data, "Logo.png");

    private static async void OnChangeLogo()
    {
        try
        {
            var fileName = await SystemDialogs.SelectFileAsync(
                Lang.Text("Setup.Ui.ImageFile.Filter"),
                Lang.Text("Setup.Ui.ImageFile.SelectTitle"));
            if (string.IsNullOrEmpty(fileName)) return;
            File.Copy(fileName, LogoPath, true);
            RefreshTitleBar();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "设置标题栏图片失败",
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Ui.Error.OperationFailed"));
        }
    }

    private async void RadioLogoType3_PreviewCheck(object? sender, RouteEventArgs e)
    {
        if (_selectingLogo || !e.raiseByMouse || AnimationService.IsSuspended) return;
        if (File.Exists(LogoPath))
        {
            RefreshTitleBar();
            return;
        }

        _selectingLogo = true;
        try
        {
            var fileName = await SystemDialogs.SelectFileAsync(
                Lang.Text("Setup.Ui.ImageFile.Filter"),
                Lang.Text("Setup.Ui.ImageFile.SelectTitle"));
            if (string.IsNullOrEmpty(fileName))
            {
                e.handled = true;
                return;
            }

            try
            {
                File.Copy(fileName, LogoPath, true);
                RefreshTitleBar();
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    "复制标题栏图片失败",
                    LauncherLogLevel.Msgbox,
                    userSummary: Lang.Text("Setup.Ui.Error.OperationFailed"));
                e.handled = true;
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "显示标题栏图片选择失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Ui.Error.OperationFailed"));
        }
        finally
        {
            _selectingLogo = false;
        }
    }

    private void OnDeleteLogo()
    {
        try
        {
            if (File.Exists(LogoPath)) File.Delete(LogoPath);
            Config.Preference.WindowTitleType = LauncherTitleType.Default;
            RadioLogoType1.SetChecked(true, true);
            RefreshTitleBar();
            HintService.Show(Hints.Success(Lang.Text("Setup.Ui.Logo.Clear.Success")));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "清空标题栏图片失败",
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Ui.Error.OperationFailed"));
        }
    }

    #endregion

    #region 功能隐藏

    private void OnHiddenFeatureStateChanged()
    {
        RefreshFeatureHideState();
    }

    private void RefreshFeatureHideState()
    {
        try
        {
            ViewModel.ApplyFeatureHideState(
                HiddenFeatureState.ForceShow,
                Config.Preference.Hide.FunctionHidden);
        }
        catch (Exception)
        {
            ViewModel.FeatureHideVisible = true;
        }
    }

    private void ReloadHideChecks()
    {
        foreach (var check in _hideChecks)
        {
            if (check.Tag is not string tag) continue;
            if (ConfigService.TryGetConfigItemNoType(tag, out var item)
                && item.GetValueNoType() is bool value)
                check.Checked = value;
        }
    }

    private void BuildHideGrid()
    {
        PanHidePanel.Children.Clear();
        _hideChecks.Clear();

        AddHideGroup(
            "Setup.Ui.FeatureHide.MainPage",
            true,
            [
                new HideCheckDefinition(
                    "UiHiddenPageDownload",
                    "Setup.Ui.FeatureHide.Item.Download"),
                new HideCheckDefinition("UiHiddenPageSetup", "Setup.Ui.FeatureHide.Item.Settings"),
                new HideCheckDefinition("UiHiddenPageTools", "Setup.Ui.FeatureHide.Item.Tools")
            ]);

        AddHideGroup(
            "Setup.Ui.FeatureHide.SubSetup",
            false,
            [
                new HideCheckDefinition("UiHiddenSetupLaunch", "Setup.Ui.FeatureHide.Item.Launch"),
                new HideCheckDefinition("UiHiddenSetupJava", "Setup.Ui.FeatureHide.Item.Java"),
                new HideCheckDefinition(
                    "UiHiddenSetupGameManage",
                    "Setup.Ui.FeatureHide.Item.GameManage"),
                new HideCheckDefinition(
                    "UiHiddenSetupGameLink",
                    "Setup.Ui.FeatureHide.Item.GameLink"),
                new HideCheckDefinition("UiHiddenSetupUi", "Setup.Ui.FeatureHide.Item.Ui"),
                new HideCheckDefinition(
                    "UiHiddenSetupLauncherLanguage",
                    "Setup.Ui.FeatureHide.Item.Language"),
                new HideCheckDefinition("UiHiddenLauncherMisc", "Setup.Ui.FeatureHide.Item.Misc"),
                new HideCheckDefinition("UiHiddenSetupUpdate", "Setup.Ui.FeatureHide.Item.Update"),
                new HideCheckDefinition("UiHiddenSetupAbout", "Setup.Ui.FeatureHide.Item.About"),
                new HideCheckDefinition(
                    "UiHiddenSetupFeedback",
                    "Setup.Ui.FeatureHide.Item.Feedback"),
                new HideCheckDefinition("UiHiddenSetupLog", "Setup.Ui.FeatureHide.Item.Log")
            ]);

        AddHideGroup(
            "Setup.Ui.FeatureHide.SubTools",
            false,
            [
                new HideCheckDefinition("UiHiddenToolsGameLink", "Setup.Ui.FeatureHide.Item.Lobby"),
                new HideCheckDefinition("UiHiddenToolsTest", "Setup.Ui.FeatureHide.Item.Toolbox")
            ]);

        AddHideGroup(
            "Setup.Ui.FeatureHide.SubInstance",
            false,
            [
                new HideCheckDefinition("UiHiddenVersionEdit", "Setup.Ui.FeatureHide.Item.Edit"),
                new HideCheckDefinition(
                    "UiHiddenVersionExport",
                    "Setup.Ui.FeatureHide.Item.Export"),
                new HideCheckDefinition("UiHiddenVersionSave", "Setup.Ui.FeatureHide.Item.Save"),
                new HideCheckDefinition(
                    "UiHiddenVersionScreenshot",
                    "Setup.Ui.FeatureHide.Item.Screenshot"),
                new HideCheckDefinition("UiHiddenVersionMod", null, "Mod"),
                new HideCheckDefinition(
                    "UiHiddenVersionResourcePack",
                    "Setup.Ui.FeatureHide.Item.ResourcePack"),
                new HideCheckDefinition(
                    "UiHiddenVersionShader",
                    "Setup.Ui.FeatureHide.Item.Shader"),
                new HideCheckDefinition(
                    "UiHiddenVersionSchematic",
                    "Setup.Ui.FeatureHide.Item.Schematic"),
                new HideCheckDefinition("UiHiddenVersionServer", "Setup.Ui.FeatureHide.Item.Server")
            ]);

        AddHideGroup(
            "Setup.Ui.FeatureHide.SubDownload", false,
            [new HideCheckDefinition("UiHiddenDownloadInstall", "Setup.Ui.FeatureHide.Item.Installation")]);

        AddHideGroup(
            "Setup.Ui.FeatureHide.SpecificFeature",
            false,
            [
                new HideCheckDefinition(
                    "UiHiddenFunctionSelect",
                    "Setup.Ui.FeatureHide.Item.InstanceSelect",
                    TooltipKey: "Setup.Ui.FeatureHide.Item.InstanceSelect.ToolTip"),
                new HideCheckDefinition(
                    "UiHiddenFunctionModUpdate",
                    "Setup.Ui.FeatureHide.Item.ModUpdate",
                    TooltipKey: "Setup.Ui.FeatureHide.Item.ModUpdate.ToolTip"),
                new HideCheckDefinition(
                    "UiHiddenFunctionHidden",
                    "Setup.Ui.FeatureHide.Item.FeatureHide",
                    TooltipKey: "Setup.Ui.FeatureHide.Item.FeatureHide.ToolTip")
            ]);

        var previous = _reloading;
        _reloading = true;
        try
        {
            ReloadHideChecks();
        }
        finally
        {
            _reloading = previous;
        }
    }

    private void AddHideGroup(
        string titleKey,
        bool isFirst,
        IReadOnlyList<HideCheckDefinition> items)
    {
        var title = new TextBlock
        {
            Margin = new Thickness(0d, isFirst ? 4d : 12d, 0d, 4d),
            FontSize = 12d,
            Opacity = 0.6d
        };
        title.SetLocalizedValue(TextBlock.TextProperty, titleKey);
        PanHidePanel.Children.Add(title);

        var wrap = new WrapPanel();
        foreach (var item in items)
            wrap.Children.Add(CreateHideCheck(item));
        PanHidePanel.Children.Add(wrap);
    }

    private MyCheckBox CreateHideCheck(HideCheckDefinition definition)
    {
        var check = new MyCheckBox
        {
            Height = 22d,
            Margin = new Thickness(0d, 0d, 12d, 4d),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = definition.ConfigKey
        };
        if (definition.Literal is not null)
            check.Text = definition.Literal;
        else
            check.SetLocalizedValue(MyCheckBox.TextProperty, definition.LangKey!);
        if (definition.TooltipKey is not null)
            check.SetLocalizedValue(ToolTip.TipProperty, definition.TooltipKey);
        check.Change += (_, _) =>
        {
            if (_reloading || check.Tag is not string tag) return;
            ConfigService.TrySetValue(tag, check.Checked == true);
            PageSetupLeft.NotifyHiddenSettingChanged();
            if (tag == "UiHiddenFunctionHidden")
                RefreshFeatureHideState();
            else
                HiddenFeatureState.Notify();
        };
        _hideChecks.Add(check);
        return check;
    }

    private readonly record struct HideCheckDefinition(
        string ConfigKey,
        string? LangKey,
        string? Literal = null,
        string? TooltipKey = null);

    #endregion
}