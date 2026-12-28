using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.Platform;
using PCL.Core.UI.Hints;
using PCL.Core.Utils.Validate;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Setup;

/// <summary>
/// 启动设置页：实例隔离、窗口标题/大小/优先级、内存分配与 JVM/游戏参数。 状态与配置写入由
/// <see cref="PageSetupLaunchViewModel" /> 负责，页面仅处理视图生命周期、 用户选择确认、内存占用条动画与动态文本排布。
/// </summary>
public partial class PageSetupLaunch : MyPageRight, ISetupResetPage
{
    private static readonly string[] InvalidInfoCharacters = ["\"", "\u201c", "\u201d"];

    private readonly DispatcherTimer _ramTimer = new()
    {
        Interval = TimeSpan.FromSeconds(1)
    };

    private MyComboBox? _comboRenderer;
    private MyCheckBox? _disableJlwCheckBox;
    private bool _hasEntered;
    private bool _isActive;
    private MyHint? _javaWarning;
    private MyHint? _memoryWarning;
    private bool _syncing;

    public PageSetupLaunch()
    {
        InitializeComponent();
        PanScroll = PanBack;
        InitializeOptions();
        DataContext = ViewModel;

        SliderRamCustom.getHintText = new Func<object, object>(value =>
            $"{Lang.Number(PageSetupLaunchViewModel.GetRamFromTick(Convert.ToInt32(value)), "N1")} GiB");
        SliderRamInitialCustom.getHintText = new Func<object, object>(value =>
            $"{Lang.Number(PageSetupLaunchViewModel.GetRamFromTick(Convert.ToInt32(value)), "N1")} GiB");

        TextArgumentInfo.TextValidator = static text =>
            BlacklistValidator.GetFirstError(text, InvalidInfoCharacters);
        TextArgumentInfo.ValidatedTextChanged += (_, _) =>
        {
            if (!_syncing)
                ViewModel.TypeInfoText = TextArgumentInfo.Text ?? string.Empty;
        };
        TextArgumentWindowWidth.TextValidator = TextArgumentWindowHeight.TextValidator =
            static text => IntValidator.GetFirstError(text, 9999, 1);
        RadioRamType0.Check += (_, _) => WriteRamType(0);
        RadioRamType1.Check += (_, _) => WriteRamType(1);
        SliderRamCustom.Change += (_, _) => RefreshRamVisual(false);
        SliderRamInitialCustom.Change += (_, _) => RefreshRamVisual(false);

        BtnSwitch.Click += (_, _) => SwitchToInstanceSetup();

        _ramTimer.Tick += (_, _) => RefreshRamVisual(true);

        Loaded += (_, _) => _ramTimer.Start();
        Unloaded += (_, _) =>
        {
            _ramTimer.Stop();
            ViewModel.CancelRamPreview();
            _isActive = false;
        };
    }

    public PageSetupLaunchViewModel ViewModel { get; } = new();

    public void Reset()
    {
        try
        {
            Config.Launch.Reset();
            HintService.Show(Hints.Success(Lang.Text("Setup.Launch.Initialized"), false));
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Launch.Error.InitFailed"),
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Launch.Error.InitFailed"));
        }

        Reload();
    }

    private void InitializeOptions()
    {
        SetupOption.SetItems(
            ComboArgumentIndieV2,
            new SetupOption(
                "Common.Action.Close",
                "Setup.Launch.Options.InstanceIsolation.None.ToolTip"),
            new SetupOption(
                "Setup.Launch.Options.InstanceIsolation.ModdedOnly",
                "Setup.Launch.Options.InstanceIsolation.ModdedOnly.ToolTip"),
            new SetupOption(
                "Setup.Launch.Options.InstanceIsolation.NonRelease",
                "Setup.Launch.Options.InstanceIsolation.NonRelease.ToolTip"),
            new SetupOption("Setup.Launch.Options.InstanceIsolation.ModdedAndNonRelease"),
            new SetupOption(
                "Setup.Launch.Options.InstanceIsolation.All",
                "Setup.Launch.Options.InstanceIsolation.All.ToolTip"));
        SetupOption.SetItems(
            ComboArgumentTitle,
            new SetupOption("Setup.Launch.Options.WindowTitle.SampleFormat"));
        SetupOption.SetItems(
            ComboArgumentVisibie,
            new SetupOption("Setup.Launch.Options.Visibility.CloseImmediately"),
            new SetupOption(null),
            new SetupOption("Setup.Launch.Options.Visibility.HideAndCloseOnExit"),
            new SetupOption("Setup.Launch.Options.Visibility.HideAndReopenOnExit"),
            new SetupOption("Setup.Launch.Options.Visibility.Minimize"),
            new SetupOption("Setup.Launch.Options.Visibility.KeepUnchanged"));
        SetupOption.SetItems(
            ComboArgumentPriority,
            new SetupOption("Setup.Launch.Options.Priority.RealTime", Tag: "4"),
            new SetupOption("Setup.Launch.Options.Priority.High", Tag: "3"),
            new SetupOption("Setup.Launch.Options.Priority.AboveNormal", Tag: "0"),
            new SetupOption("Setup.Launch.Options.Priority.Normal", Tag: "1"),
            new SetupOption("Setup.Launch.Options.Priority.BelowNormal", Tag: "2"));
        SetupOption.SetItems(
            ComboArgumentWindowType,
            new SetupOption("Setup.Launch.Options.WindowSize.Fullscreen"),
            new SetupOption("Common.Option.Default"),
            new SetupOption("Setup.Launch.Options.WindowSize.SameAsLauncher"),
            new SetupOption(
                "Setup.Launch.Options.WindowSize.Custom",
                "Setup.Launch.Options.WindowSize.CustomHeightBug.ToolTip"),
            new SetupOption("Setup.Launch.Options.WindowSize.Maximized"));
        SetupOption.SetItems(
            ComboMsAuthType,
            new SetupOption("Setup.Launch.Options.MsAuth.AuthorizationCode"),
            new SetupOption("Setup.Launch.Options.MsAuth.DeviceCode"));
        SetupOption.SetItems(
            ComboPreferredIpStack,
            new SetupOption("Setup.Launch.Options.IpStack.Ipv4"),
            new SetupOption("Setup.Launch.Options.IpStack.JavaDefault"),
            new SetupOption("Setup.Launch.Options.IpStack.Ipv6"));
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        PanBack.ScrollToHome();
        _isActive = true;
        Reload(_hasEntered);
        _hasEntered = true;
    }

    public override void OnNavigatedFrom()
    {
        _isActive = false;
        ViewModel.CancelRamPreview();
    }

    public void Reload()
    {
        Reload(true);
    }

    private void Reload(bool readConfig)
    {
        using var controlScope = AnimationService.SuspendControl();
        _syncing = true;
        try
        {
            if (readConfig)
                ViewModel.Reload();
            else
                ViewModel.RefreshDisplayState();
            RefreshRendererCombo();
            var ramType = Math.Clamp(ViewModel.MemoryAllocationMode, 0, 1);
            (ramType == 0 ? RadioRamType0 : RadioRamType1).SetChecked(true, false);
            RefreshRamVisual(false);
        }
        catch (NullReferenceException ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Launch.Error.ConfigReset"),
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Launch.Error.ConfigReset"));
            Config.Launch.Reset();
            ViewModel.Reload();
            RefreshRendererCombo();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Setup.Launch.Error.LoadFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Launch.Error.LoadFailed"));
        }
        finally
        {
            _syncing = false;
        }

        RefreshDisableJlwToolTip();
    }

    private void WriteRamType(int type)
    {
        if (_syncing) return;
        ViewModel.MemoryAllocationMode = type;
        RefreshRamVisual(true);
    }

    #region 确认框

    private async void ComboArgumentIndie_OnSelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (_syncing || ComboArgumentIndieV2.SelectedIndex < 0) return;
        var previousValue = Config.Launch.IndieSolutionV2;
        var selected = ComboArgumentIndieV2.SelectedIndex;
        if (selected == previousValue || !IsUserSelecting(ComboArgumentIndieV2)) return;
        ViewModel.IndieSolutionIndex = selected;
        try
        {
            await ViewModel.ConfirmInstanceIsolationAsync();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "实例隔离提示显示失败",
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }
    }

    private async void ComboArgumentVisibie_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (_syncing || ComboArgumentVisibie.SelectedIndex < 0) return;
        var previousValue = (int)Config.Launch.LauncherVisibility;
        var selected = ComboArgumentVisibie.SelectedIndex;
        if (selected == previousValue || !IsUserSelecting(ComboArgumentVisibie)) return;
        if (selected == 1)
        {
            ComboArgumentVisibie.SetCurrentValue(ComboBox.SelectedIndexProperty, previousValue);
            return;
        }

        if (selected != 0)
        {
            ViewModel.VisibilityIndex = selected;
            return;
        }

        try
        {
            if (await ViewModel.ConfirmCloseImmediatelyAsync())
            {
                ViewModel.VisibilityIndex = selected;
                return;
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "关闭窗口可见性确认失败",
                LauncherLogLevel.Msgbox,
                userSummary: Lang.Text("Setup.Error.OperationFailed"));
        }

        _syncing = true;
        try
        {
            ComboArgumentVisibie.SelectedIndex = previousValue;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void RefreshRendererCombo()
    {
        if (_comboRenderer is null) return;
        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            RendererComboBoxHelper.Populate(_comboRenderer, false);
            RendererComboBoxHelper.SelectValue(
                _comboRenderer,
                ViewModel.RendererIndex,
                false);
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    private async void ComboAdvanceRenderer_OnSelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (_syncing || sender is not MyComboBox { SelectedIndex: >= 0 } combo) return;
        var previousValue = Config.Launch.Renderer;
        var selected = RendererComboBoxHelper.GetValue(combo);
        if (selected == previousValue || !IsUserSelecting(combo)) return;

        if (!States.Hint.Renderer && selected != 0)
        {
            try
            {
                if (await ViewModel.ConfirmRendererAsync())
                {
                    States.Hint.Renderer = true;
                    ViewModel.RendererIndex = selected;
                    return;
                }
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(
                    ex,
                    "渲染器可用性提示显示失败",
                    LauncherLogLevel.Feedback,
                    userSummary: Lang.Text("Setup.Error.OperationFailed"));
            }

            _syncing = true;
            try
            {
                RendererComboBoxHelper.SelectValue(combo, previousValue, false);
            }
            finally
            {
                _syncing = false;
            }

            return;
        }

        ViewModel.RendererIndex = selected;
    }

    /// <summary>判断下拉框的选中变更是否来自用户操作，而非页面刷新时的绑定回写。</summary>
    private static bool IsUserSelecting(ComboBox combo)
    {
        return combo.IsDropDownOpen || combo.IsKeyboardFocusWithin;
    }

    #endregion

    #region 内存可视化

    private async void RefreshRamVisual(bool animate)
    {
        if (!_isActive) return;
        var state = await ViewModel.BuildRamVisualAsync();
        if (!_isActive || state is null) return;
        SliderRamCustom.MaxValue = state.MaxTick;
        PanRamDisplay.Update(state, animate);
        if (ViewModel.RamWarnVisible && _javaWarning is null)
            _javaWarning = AddWarning("Setup.Launch.Memory.Warning.Java32Bit", 0);
        if (ViewModel.RamTooHighVisible && _memoryWarning is null)
            _memoryWarning = AddWarning(
                "Setup.Launch.Memory.Warning.TooMuch",
                _javaWarning is null ? 0 : 1,
                30d);
        _javaWarning?.IsVisible = ViewModel.RamWarnVisible;
        _memoryWarning?.IsVisible = ViewModel.RamTooHighVisible;
    }

    private MyHint AddWarning(string key, int index, double height = double.NaN)
    {
        var hint = new MyHint
        {
            Theme = MyHint.Themes.Yellow,
            Margin = new Thickness(0, 0, 0, 12),
            Height = height
        };
        hint.SetLocalizedValue(MyHint.TextProperty, key);
        PanMemory.Children.Insert(index, hint);
        return hint;
    }

    #endregion

    #region 高级设置

    private void Advanced_OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control content) return;
        _comboRenderer = Find<MyComboBox>("ComboAdvanceRenderer");
        RefreshRendererCombo();
        var java = ApplicationRuntime.Current.Platform.Java;
        if (Find<MyCheckBox>("CheckAdvanceNoJavaw") is { } noJavaw)
        {
            noJavaw.IsEnabled = java.SupportsJavaw;
            if (!java.SupportsJavaw)
                noJavaw.SetLocalizedValue(
                    ToolTip.TipProperty,
                    "Setup.Launch.Advanced.UseJavaExe.Unsupported");
        }

        if (!OperatingSystem.IsWindows())
        {
            Find<MyTextBox>("TextAdvanceRun")
                ?.SetLocalizedValue(
                    ToolTip.TipProperty,
                    "Setup.Launch.Advanced.PreLaunchCommand.ToolTip.Posix");
            Find<MyCheckBox>("CheckAdvanceGraphicCard")
                ?.SetLocalizedValue(
                    ToolTip.TipProperty,
                    "Setup.Launch.Advanced.GpuPreference.ToolTip.Posix");
        }

        _disableJlwCheckBox = Find<MyCheckBox>("CheckAdvanceDisableJLW");
        RefreshDisableJlwToolTip();

        T? Find<T>(string name) where T : Control
        {
            return content
                .GetLogicalDescendants()
                .OfType<T>()
                .FirstOrDefault(control => control.Name == name);
        }
    }

    private void RefreshDisableJlwToolTip()
    {
        _disableJlwCheckBox?.SetLocalizedValue(
            ToolTip.TipProperty,
            ViewModel.DisableJlwEnabled
                ? "Setup.Launch.Advanced.DisableJlw.ToolTip"
                : "Setup.Launch.Advanced.DisableJlw.UnsupportedNoticeToolTip");
    }

    private void ResetJvmArgs(object? sender, EventArgs e)
    {
        try
        {
            ConfigService.GetConfigItem<string>("LaunchAdvanceJvm").Reset();
            Reload();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "恢复默认 JVM 参数失败");
        }
    }

    private static void SwitchToInstanceSetup()
    {
        var instance = InstanceList.McMcInstanceSelected;
        if (instance is null) return;
        PageRouter.Navigate(PageIds.InstanceSetup, SubPageIds.VersionSetup, instance);
    }

    #endregion
}

internal sealed record SetupOption(
    string? Key,
    string? ToolTipKey = null,
    string? Tag = null)
{
    private static readonly FuncDataTemplate<SetupOption> OptionTemplate = new((option, _) =>
    {
        if (option?.Key is not { } key) return null;
        var label = new TextBlock();
        label.SetLocalizedValue(TextBlock.TextProperty, key);
        return label;
    });

    public override string ToString()
    {
        return Key is null ? string.Empty : Lang.Text(Key);
    }

    internal static void SetItems(MyComboBox combo, params SetupOption[] options)
    {
        combo.ItemTemplate = OptionTemplate;
        combo.ContainerPrepared += static (_, args) =>
        {
            if (args.Container is not MyComboBoxItem { Content: SetupOption option } item) return;
            item.IsVisible = item.IsEnabled = option.Key is not null;
            item.Tag = option.Tag;
            if (option.ToolTipKey is not null)
                item.SetLocalizedValue(ToolTip.TipProperty, option.ToolTipKey);
            else
                item.ClearValue(ToolTip.TipProperty);
        };
        combo.ItemsSource = options;
    }
}