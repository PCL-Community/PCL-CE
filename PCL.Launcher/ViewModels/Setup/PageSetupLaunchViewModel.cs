using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.Minecraft;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.Utils.OS;
using PCL.Core.ViewModel;

namespace PCL;

/// <summary>设置页面中「启动」页的视图模型。</summary>
public partial class PageSetupLaunchViewModel : ViewModelBase, IRamDisplay
{
    private double _ramGame = 2.5d;
    private double _ramGameActual = 2.5d;
    private double? _ramInitial;

    private bool _ramLimited;

    private double _ramTotal = 7.9d;
    private double _ramUsed = 4.7d;

    private bool _reloading;

    public bool SupportsGpuPreference =>
        ApplicationRuntime.Current.Platform.Capabilities.SupportsGpuPreference;

    public bool SupportsRenderer =>
        ApplicationRuntime.Current.Platform.Capabilities.SupportedRenderers.Count > 0;

    [ObservableProperty] private int _visibilityIndex = Math.Max(
        0,
        (int)Config.Launch.LauncherVisibility);

    [ObservableProperty]
    private string _windowHeightText = Config.Launch.GameWindowHeight.ToString();

    [ObservableProperty] private string _windowTitleText = Config.Launch.Title;

    [ObservableProperty] private int _windowTypeIndex = Math.Max(
        0,
        (int)Config.Launch.GameWindowMode);

    [ObservableProperty] private string _windowWidthText = Config.Launch.GameWindowWidth.ToString();

    [ObservableProperty] public partial bool CheckAdvanceRunWaitVisible { get; set; }

    [ObservableProperty]
    public partial int CustomInitialMemorySize { get; set; } =
        Config.Launch.CustomInitialMemorySize;

    [ObservableProperty]
    public partial int CustomMemorySize { get; set; } = Config.Launch.CustomMemorySize;

    [ObservableProperty]
    public partial bool DisableCrashAnalysis { get; set; } = Config.Launch.DisableCrashAnalysis;

    [ObservableProperty]
    public partial bool DisableJlw { get; set; } = !SupportsJlw || Config.Launch.DisableJlw;

    [ObservableProperty] public partial bool DisableJlwEnabled { get; set; } = SupportsJlw;

    [ObservableProperty] public partial bool DisableLF { get; set; } = Config.Launch.DisableLF;

    [ObservableProperty]
    public partial bool DisableLwjglUnsafeAgent { get; set; } =
        Config.Launch.DisableLwjglUnsafeAgent;

    [ObservableProperty] public partial string GameArgsText { get; set; } = Config.Launch.GameArgs;

    [ObservableProperty]
    public partial int IndieSolutionIndex { get; set; } = Math.Max(
        0,
        Config.Launch.IndieSolutionV2);

    [ObservableProperty] public partial string JvmArgsText { get; set; } = Config.Launch.JvmArgs;

    [ObservableProperty] public partial bool JvmResetVisible { get; set; }

    [ObservableProperty] public partial bool LockMemory { get; set; } = Config.Launch.LockMemory;

    [ObservableProperty]
    public partial int MemoryAllocationMode { get; set; } = Math.Clamp(
        Config.Launch.MemoryAllocationMode,
        0,
        1);

    [ObservableProperty]
    public partial int MsAuthTypeIndex { get; set; } = Math.Max(
        0,
        (int)Config.Launch.MsLoginMethod);

    [ObservableProperty] public partial bool NoJavaw { get; set; } = Config.Launch.NoJavaw;

    [ObservableProperty]
    public partial bool PreLaunchCommandWait { get; set; } = Config.Launch.PreLaunchCommandWait;

    [ObservableProperty]
    public partial string PreLaunchText { get; set; } = Config.Launch.PreLaunchCommand;

    [ObservableProperty]
    public partial int PreferredIpStackIndex { get; set; } = Math.Max(
        0,
        (int)Config.Launch.PreferredIpStack);

    [ObservableProperty]
    public partial int PriorityIndex { get; set; } =
        PriorityToIndex((int)Config.Launch.ProcessPriority);

    [ObservableProperty] public partial bool RamCustomEnabled { get; set; }

    [ObservableProperty] public partial bool RamInitialCustomEnabled { get; set; }

    [ObservableProperty] public partial bool RamTooHighVisible { get; set; }

    [ObservableProperty] public partial bool RamWarnVisible { get; set; }

    [ObservableProperty]
    public partial int RendererIndex { get; set; } = Math.Max(0, Config.Launch.Renderer);

    [ObservableProperty]
    public partial bool SetGpuPreference { get; set; } = GpuPreferenceSettings.IsEnabled;

    [ObservableProperty] public partial bool ShowSwitchButton { get; set; }

    [ObservableProperty] public partial bool ShowWindowSize { get; set; }

    [ObservableProperty] public partial string TypeInfoText { get; set; } = Config.Launch.TypeInfo;

    private static bool SupportsJlw =>
        ApplicationRuntime.Current.Platform.Java.SupportsJavaLaunchWrapper;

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
            ShowWindowSize = (int)Config.Launch.GameWindowMode == 3;
            CheckAdvanceRunWaitVisible = !string.IsNullOrEmpty(PreLaunchText);
            RamType(MemoryAllocationMode);
            RefreshJvmResetVisibility();
            RefreshInstanceState();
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

    /// <summary>按内存分配模式刷新内存滑块与初始内存滑块的可用状态。</summary>
    public void RamType(int type)
    {
        RamCustomEnabled = type == 1;
        RamInitialCustomEnabled = type == 1 && !Config.Launch.LockMemory;
    }

    public void RefreshInstanceState()
    {
        ShowSwitchButton = InstanceList.McMinecraftInstanceSelected is not null;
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
            var instance = InstanceList.McMinecraftInstanceSelected;
            var is32BitJava = !JavaPreferenceService.IsGameSet64BitJava(
                JavaService.JavaManager,
                instance);
            var request = ++_ramRequest;
            double ramGame;
            if (MemoryAllocationMode == 0 && instance is not null)
            {
                await _ramPreviewLock.WaitAsync();
                try
                {
                    if (request != _ramRequest) return null;
                    ramGame = await Task.Run(() => MemoryAllocator.GetAutoRamPreview(instance));
                    if (request != _ramRequest || instance != InstanceList.McMinecraftInstanceSelected)
                        return null;
                }
                finally
                {
                    _ramPreviewLock.Release();
                }
            }
            else
            {
                ramGame = MemoryAllocationMode == 0
                    ? MemoryAllocator.GetAutoRamPreview(null)
                    : GetRamFromTick(CustomMemorySize);
            }

            ramGame = Math.Round(is32BitJava ? Math.Min(ramGame, 1d) : ramGame, 5);
            var phyRam = LauncherCommon.GetMemoryInfo();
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

            _ramGame = ramGame;
            _ramGameActual = ramGameActual;
            _ramInitial = MemoryAllocationMode == 1 && CustomInitialMemorySize > 0
                && !LockMemory && !JvmArgsText.Contains("-Xms", StringComparison.OrdinalIgnoreCase)
                    ? Math.Min(GetRamFromTick(CustomInitialMemorySize), ramGame)
                    : null;
            _ramLimited = ramGame != ramGameActual;
            _ramTotal = ramTotal;
            _ramUsed = ramUsed;
            OnPropertyChanged(nameof(RamGameText));
            OnPropertyChanged(nameof(RamUsedText));
            OnPropertyChanged(nameof(RamTotalText));
            RamWarnVisible = ramGame == 1d
                && is32BitJava
                && !SystemInfo.Is32BitSystem
                && JavaService.JavaManager.ExistAnyJava();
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