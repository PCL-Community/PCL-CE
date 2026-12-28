using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.Utils.OS;
using PCL.Core.ViewModel;

namespace PCL;

/// <summary>设置页面中「启动」页的视图模型。</summary>
public partial class PageSetupLaunchViewModel : ViewModelBase, IRamDisplay
{
    [ObservableProperty] private bool _checkAdvanceRunWaitVisible;

    [ObservableProperty]
    private int _customInitialMemorySize = Config.Launch.CustomInitialMemorySize;

    [ObservableProperty] private int _customMemorySize = Config.Launch.CustomMemorySize;

    [ObservableProperty] private bool _disableCrashAnalysis = Config.Launch.DisableCrashAnalysis;

    [ObservableProperty]
    private bool _disableJlwEnabled = SupportsJlw;

    [ObservableProperty]
    private bool _disableJlw = !SupportsJlw || Config.Launch.DisableJlw;

    [ObservableProperty] private bool _disableLF = Config.Launch.DisableLF;

    [ObservableProperty]
    private bool _disableLwjglUnsafeAgent = Config.Launch.DisableLwjglUnsafeAgent;

    [ObservableProperty] private string _gameArgsText = Config.Launch.GameArgs;

    [ObservableProperty]
    private int _indieSolutionIndex = Math.Clamp(Config.Launch.IndieSolutionV2, 0, 4);

    [ObservableProperty] private string _jvmArgsText = Config.Launch.JvmArgs;

    [ObservableProperty] private bool _jvmResetVisible;

    [ObservableProperty] private bool _lockMemory = Config.Launch.LockMemory;

    [ObservableProperty] private int _memoryAllocationMode = Math.Clamp(
        Config.Launch.MemoryAllocationMode,
        0,
        1);

    [ObservableProperty] private int _msAuthTypeIndex = Math.Clamp(
        (int)Config.Launch.MsLoginMethod,
        0,
        1);

    [ObservableProperty] private bool _noJavaw = Config.Launch.NoJavaw;

    [ObservableProperty] private bool _preLaunchCommandWait = Config.Launch.PreLaunchCommandWait;

    [ObservableProperty] private string _preLaunchText = Config.Launch.PreLaunchCommand;

    [ObservableProperty] private int _preferredIpStackIndex = Math.Clamp(
        (int)Config.Launch.PreferredIpStack,
        0,
        2);

    [ObservableProperty]
    private int _priorityIndex = PriorityToIndex((int)Config.Launch.ProcessPriority);

    [ObservableProperty] private bool _ramCustomEnabled;

    private double _ramGame = 2.5d;
    private double _ramGameActual = 2.5d;
    private double? _ramInitial;

    [ObservableProperty] private bool _ramInitialCustomEnabled;
    private bool _ramLimited;

    [ObservableProperty] private bool _ramTooHighVisible;
    private double _ramTotal = 7.9d;
    private double _ramUsed = 4.7d;

    [ObservableProperty] private bool _ramWarnVisible;

    private bool _reloading;

    private static bool SupportsJlw =>
        ApplicationRuntime.Current.Platform.Java.SupportsJavaLaunchWrapper;

    public bool SupportsGpuPreference =>
        ApplicationRuntime.Current.Platform.Capabilities.SupportsGpuPreference;

    public bool SupportsRenderer =>
        ApplicationRuntime.Current.Platform.Capabilities.SupportedRenderers.Count > 0;

    [ObservableProperty] private int _rendererIndex = Math.Clamp(Config.Launch.Renderer, 0, 3);

    [ObservableProperty] private bool _setGpuPreference = GpuPreferenceSettings.IsEnabled;

    [ObservableProperty] private bool _showSwitchButton;

    [ObservableProperty] private bool _showWindowSize;

    [ObservableProperty] private string _typeInfoText = Config.Launch.TypeInfo;

    [ObservableProperty] private int _visibilityIndex = Math.Clamp(
        (int)Config.Launch.LauncherVisibility,
        0,
        5);

    [ObservableProperty]
    private string _windowHeightText = Config.Launch.GameWindowHeight.ToString();

    [ObservableProperty] private string _windowTitleText = Config.Launch.Title;

    [ObservableProperty] private int _windowTypeIndex = Math.Clamp(
        (int)Config.Launch.GameWindowMode,
        0,
        4);

    [ObservableProperty] private string _windowWidthText = Config.Launch.GameWindowWidth.ToString();

    public string RamGameText
    {
        get
        {
            var suffix = RamSuffixText;
            return $"{Lang.Number(_ramGame, "N1")} GiB"
                + (suffix.Length > 0 ? $" ({suffix})" : string.Empty);
        }
    }

    public string RamTotalText => $" / {Lang.Number(_ramTotal, "N1")} GiB";

    public string RamUsedText => $"{Lang.Number(_ramUsed, "N1")} GiB";

    private string RamSuffixText
    {
        get
        {
            if (_ramInitial is { } initial)
                return _ramLimited
                    ? Lang.Text(
                        "Setup.Launch.Memory.SuffixBoth",
                        Lang.Number(initial, "N1"),
                        Lang.Number(_ramGameActual, "N1"))
                    : Lang.Text(
                        "Setup.Launch.Memory.SuffixInitial",
                        Lang.Number(initial, "N1"));
            return _ramLimited
                ? Lang.Text(
                    "Setup.Launch.Memory.SuffixAvailable",
                    Lang.Number(_ramGameActual, "N1"))
                : string.Empty;
        }
    }

    public void Reload()
    {
        _reloading = true;
        try
        {
            TypeInfoText = Config.Launch.TypeInfo;
            WindowTitleText = Config.Launch.Title;
            IndieSolutionIndex = Math.Clamp(Config.Launch.IndieSolutionV2, 0, 4);
            VisibilityIndex = Math.Clamp((int)Config.Launch.LauncherVisibility, 0, 5);
            PriorityIndex = PriorityToIndex((int)Config.Launch.ProcessPriority);
            WindowTypeIndex = Math.Clamp((int)Config.Launch.GameWindowMode, 0, 4);
            WindowWidthText = Config.Launch.GameWindowWidth.ToString();
            WindowHeightText = Config.Launch.GameWindowHeight.ToString();
            MsAuthTypeIndex = Math.Clamp((int)Config.Launch.MsLoginMethod, 0, 1);
            PreferredIpStackIndex = Math.Clamp((int)Config.Launch.PreferredIpStack, 0, 2);
            RendererIndex = Math.Clamp(Config.Launch.Renderer, 0, 3);
            JvmArgsText = Config.Launch.JvmArgs;
            GameArgsText = Config.Launch.GameArgs;
            PreLaunchText = Config.Launch.PreLaunchCommand;
            PreLaunchCommandWait = Config.Launch.PreLaunchCommandWait;
            MemoryAllocationMode = Math.Clamp(Config.Launch.MemoryAllocationMode, 0, 1);
            CustomMemorySize = Config.Launch.CustomMemorySize;
            CustomInitialMemorySize = Config.Launch.CustomInitialMemorySize;
            LockMemory = Config.Launch.LockMemory;
            DisableJlwEnabled = SupportsJlw;
            DisableJlw = !DisableJlwEnabled || Config.Launch.DisableJlw;
            DisableLF = Config.Launch.DisableLF;
            SetGpuPreference = GpuPreferenceSettings.IsEnabled;
            NoJavaw = Config.Launch.NoJavaw;
            DisableLwjglUnsafeAgent = Config.Launch.DisableLwjglUnsafeAgent;
            DisableCrashAnalysis = Config.Launch.DisableCrashAnalysis;
            RefreshDisplayState();
            // 强制重发索引属性变更，确保下拉在重新进入页面时按配置重新选中
            OnPropertyChanged(nameof(IndieSolutionIndex));
            OnPropertyChanged(nameof(VisibilityIndex));
            OnPropertyChanged(nameof(WindowTypeIndex));
            OnPropertyChanged(nameof(MsAuthTypeIndex));
            OnPropertyChanged(nameof(PreferredIpStackIndex));
            OnPropertyChanged(nameof(PriorityIndex));
        }
        finally
        {
            _reloading = false;
        }
    }

    internal void RefreshDisplayState()
    {
        ShowWindowSize = WindowTypeIndex == 3;
        CheckAdvanceRunWaitVisible = !string.IsNullOrEmpty(PreLaunchText);
        RamType(MemoryAllocationMode);
        RefreshJvmResetVisibility();
        RefreshInstanceState();
    }

    /// <summary>按内存分配模式刷新内存滑块与初始内存滑块的可用状态。</summary>
    public void RamType(int type)
    {
        RamCustomEnabled = type == 1;
        RamInitialCustomEnabled = type == 1 && !LockMemory;
    }

    public void RefreshInstanceState()
    {
        ShowSwitchButton = InstanceList.McMcInstanceSelected is not null;
    }

    public void RefreshJvmResetVisibility()
    {
        try
        {
            var defaultArgs = ConfigService.GetConfigItem<string>("LaunchAdvanceJvm").DefaultValue;
            JvmResetVisible = !string.Equals(JvmArgsText, defaultArgs, StringComparison.Ordinal);
        }
        catch (Exception)
        {
            JvmResetVisible = false;
        }
    }

    private int _ramRequest;
    private readonly SemaphoreSlim _ramPreviewLock = new(1, 1);

    internal void CancelRamPreview()
    {
        _ramRequest++;
    }

    public async Task<RamVisualState?> BuildRamVisualAsync()
    {
        try
        {
            var instance = InstanceList.McMcInstanceSelected;
            var request = ++_ramRequest;
            var settings = MemorySettings.Current;
            bool is32BitJava;
            SystemMemoryInfo phyRam;
            (double Maximum, double? Initial)? preview;
            await _ramPreviewLock.WaitAsync();
            try
            {
                if (request != _ramRequest) return null;
                (is32BitJava, preview, phyRam) = await Task.Run(() =>
                {
                    var is32Bit = !(JavaRuntime.Javas.IsKnownJava64Bit(Config.Launch.SelectedJava)
                        ?? JavaRuntime.IsGameSet64BitJava());
                    return (is32Bit, settings?.GetGlobalPreview(instance, is32Bit),
                        LauncherCommon.GetMemoryInfo());
                });
                if (request != _ramRequest || instance != InstanceList.McMcInstanceSelected)
                    return null;
            }
            finally
            {
                _ramPreviewLock.Release();
            }

            var ramGame = Math.Round(preview?.Maximum ?? 0d, 5);
            var ramTotal = Math.Round(phyRam.TotalBytes / 1024d / 1024d / 1024d, 1);
            var ramAvailable = Math.Round(phyRam.AvailableBytes / 1024d / 1024d / 1024d, 1);
            var ramGameActual = Math.Round(Math.Min(ramGame, ramAvailable), 5);
            var ramUsed = Math.Round(ramTotal - ramAvailable, 5);
            var ramEmpty = Math.Round(Math.Clamp(ramTotal - ramUsed - ramGame, 0d, 1000d), 1);

            var maxTick = ramTotal switch
            {
                <= 1.5d => (int)Math.Round(Math.Max(Math.Floor((ramTotal - 0.3d) / 0.1d), 1d)),
                <= 8d => (int)Math.Round(Math.Floor((ramTotal - 1.5d) / 0.5d) + 12d),
                <= 16d => (int)Math.Round(Math.Floor((ramTotal - 8d) / 1d) + 25d),
                _ => (int)Math.Round(Math.Floor((ramTotal - 16d) / 2d) + 33d)
            };

            var gameChanged = _ramGame != ramGame
                || _ramInitial != preview?.Initial
                || _ramGameActual != ramGameActual;
            var totalChanged = _ramTotal != ramTotal;
            var usedChanged = _ramUsed != ramUsed;
            _ramGame = ramGame;
            _ramGameActual = ramGameActual;
            _ramInitial = preview?.Initial;
            _ramLimited = ramGame != ramGameActual;
            _ramTotal = ramTotal;
            _ramUsed = ramUsed;
            if (gameChanged) OnPropertyChanged(nameof(RamGameText));
            if (usedChanged) OnPropertyChanged(nameof(RamUsedText));
            if (totalChanged) OnPropertyChanged(nameof(RamTotalText));
            RamWarnVisible = ramGame == 1d
                && is32BitJava
                && !SystemInfo.Is32BitSystem
                && JavaRuntime.Javas.ExistAnyJava();
            RamTooHighVisible = ramGame / ramTotal > 0.75d;

            return new RamVisualState(ramUsed, ramGameActual, ramEmpty, maxTick);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static double GetRamFromTick(int value)
    {
        return value switch
        {
            <= 12 => value * 0.1d + 0.3d,
            <= 25 => (value - 12) * 0.5d + 1.5d,
            <= 33 => value - 25 + 8d,
            _ => (value - 33) * 2d + 16d
        };
    }

    public static int PriorityToIndex(int priority)
    {
        return priority switch
        {
            4 => 0,
            3 => 1,
            0 => 2,
            1 => 3,
            2 => 4,
            _ => 3
        };
    }

    public static int IndexToPriority(int index)
    {
        return index switch
        {
            0 => 4,
            1 => 3,
            2 => 0,
            3 => 1,
            4 => 2,
            _ => 1
        };
    }

    #region 确认框

    public async Task<bool> ConfirmInstanceIsolationAsync()
    {
        var result = await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Common.Dialog.Title"),
                Content = Lang.Text("Setup.Launch.Options.InstanceIsolation.DefaultPolicyHint"),
                Buttons = DialogButtons.Ok
            });
        return result.IsConfirmed;
    }

    public async Task<bool> ConfirmCloseImmediatelyAsync()
    {
        var result = await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Setup.Launch.Options.Visibility.CloseImmediately.Warning.Title"),
                Content = Lang.Text(
                    "Setup.Launch.Options.Visibility.CloseImmediately.Warning.Message"),
                Buttons = DialogButtons.From(
                    DialogButton.Create(
                        Lang.Text(
                            "Setup.Launch.Options.Visibility.CloseImmediately.Warning.Continue")),
                    DialogButton.Create(Lang.Text("Common.Action.Cancel")))
            });
        return result.Button == 1;
    }

    public async Task<bool> ConfirmRendererAsync()
    {
        var result = await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Common.Dialog.Warning"),
                Content = Lang.Text("Setup.Launch.Advanced.Renderer.Warning.Message"),
                Buttons = DialogButtons.From(
                    DialogButton.Create(
                        Lang.Text("Setup.Launch.Advanced.Renderer.Warning.Confirm")),
                    DialogButton.Create(Lang.Text("Common.Action.Cancel"))),
                IsWarn = true
            });
        return result.Button == 1;
    }

    #endregion

    #region 配置写入

    partial void OnWindowTitleTextChanged(string value)
    {
        if (!_reloading) Config.Launch.Title = value ?? string.Empty;
    }

    partial void OnPreLaunchCommandWaitChanged(bool value)
    {
        if (!_reloading) Config.Launch.PreLaunchCommandWait = value;
    }

    partial void OnMemoryAllocationModeChanged(int value)
    {
        RamType(value);
        if (!_reloading && value >= 0) Config.Launch.MemoryAllocationMode = value;
    }

    partial void OnCustomMemorySizeChanged(int value)
    {
        if (!_reloading) Config.Launch.CustomMemorySize = value;
    }

    partial void OnCustomInitialMemorySizeChanged(int value)
    {
        if (!_reloading) Config.Launch.CustomInitialMemorySize = value;
    }

    partial void OnLockMemoryChanged(bool value)
    {
        RamType(MemoryAllocationMode);
        if (!_reloading) Config.Launch.LockMemory = value;
    }

    partial void OnDisableJlwChanged(bool value)
    {
        if (!_reloading) Config.Launch.DisableJlw = value;
    }

    partial void OnDisableLFChanged(bool value)
    {
        if (!_reloading) Config.Launch.DisableLF = value;
    }

    partial void OnSetGpuPreferenceChanged(bool value)
    {
        if (!_reloading) GpuPreferenceSettings.Set(value);
    }

    partial void OnNoJavawChanged(bool value)
    {
        if (!_reloading) Config.Launch.NoJavaw = value;
    }

    partial void OnDisableLwjglUnsafeAgentChanged(bool value)
    {
        if (!_reloading) Config.Launch.DisableLwjglUnsafeAgent = value;
    }

    partial void OnDisableCrashAnalysisChanged(bool value)
    {
        if (!_reloading) Config.Launch.DisableCrashAnalysis = value;
    }

    partial void OnGameArgsTextChanged(string value)
    {
        if (!_reloading) Config.Launch.GameArgs = value ?? string.Empty;
    }

    partial void OnJvmArgsTextChanged(string value)
    {
        if (_reloading) return;
        Config.Launch.JvmArgs = value ?? string.Empty;
        RefreshJvmResetVisibility();
    }

    partial void OnPreLaunchTextChanged(string value)
    {
        CheckAdvanceRunWaitVisible = !string.IsNullOrEmpty(value);
        if (!_reloading) Config.Launch.PreLaunchCommand = value ?? string.Empty;
    }

    partial void OnTypeInfoTextChanged(string value)
    {
        if (!_reloading) Config.Launch.TypeInfo = value ?? string.Empty;
    }

    partial void OnWindowTypeIndexChanged(int value)
    {
        ShowWindowSize = value == 3;
        if (!_reloading && value >= 0)
            Config.Launch.GameWindowMode = (GameWindowSizeMode)value;
    }

    partial void OnWindowWidthTextChanged(string value)
    {
        if (_reloading) return;
        if (int.TryParse(value, out var width) && width is > 0 and <= 9999)
            Config.Launch.GameWindowWidth = width;
    }

    partial void OnWindowHeightTextChanged(string value)
    {
        if (_reloading) return;
        if (int.TryParse(value, out var height) && height is > 0 and <= 9999)
            Config.Launch.GameWindowHeight = height;
    }

    partial void OnMsAuthTypeIndexChanged(int value)
    {
        if (!_reloading && value >= 0) Config.Launch.MsLoginMethod = (MicrosoftLoginMethod)value;
    }

    partial void OnPreferredIpStackIndexChanged(int value)
    {
        if (!_reloading && value >= 0)
            Config.Launch.PreferredIpStack = (JvmPreferredIpStack)value;
    }

    partial void OnPriorityIndexChanged(int value)
    {
        if (!_reloading && value >= 0)
            Config.Launch.ProcessPriority = (GameProcessPriority)IndexToPriority(value);
    }

    partial void OnVisibilityIndexChanged(int value)
    {
        if (!_reloading && value >= 0)
            Config.Launch.LauncherVisibility = (LauncherVisibility)value;
    }

    partial void OnIndieSolutionIndexChanged(int value)
    {
        if (!_reloading && value >= 0) Config.Launch.IndieSolutionV2 = value;
    }

    partial void OnRendererIndexChanged(int value)
    {
        if (!_reloading && value >= 0) Config.Launch.Renderer = value;
    }

    #endregion
}

/// <summary>内存占用条中三段宽度的计算结果。</summary>
public sealed record RamVisualState(
    double Used,
    double GameActual,
    double Empty,
    int MaxTick);