using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.App.Media;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Watcher;
using PCL.Core.Updates;
using PCL.Navigation;
using PCL.Network;
using PCL.UI;
using PCL.UI.Controls;

namespace PCL.Views.Shell;

/// <summary>主窗口右下角的快捷按钮组：更新重启、返回顶部、任务管理、愚人节、关闭游戏、游戏日志、背景音乐。</summary>
public sealed class ExtraButtonsPanel : StackPanel
{
    private static readonly TimeSpan StateRefreshInterval = TimeSpan.FromSeconds(1d);
    private readonly Lazy<MyExtraButton> _april;
    private readonly Lazy<MyExtraButton> _backToTop;

    private readonly List<Lazy<MyExtraButton>> _buttons = [];
    private readonly Lazy<MyExtraButton> _download;
    private readonly Lazy<MyExtraButton> _log;
    private readonly Lazy<MyExtraButton> _music;
    private readonly Lazy<MyExtraButton> _shutdown;
    private readonly DispatcherTimer _stateTimer;
    private readonly Lazy<MyExtraButton> _updateRestart;

    private ScrollViewer? _hookedScroll;

    public ExtraButtonsPanel()
    {
        Current = this;
        Orientation = Orientation.Vertical;
        Spacing = 0d;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(15d);

        _updateRestart = CreateButton(
            "lucide/refresh-cw",
            "Main.Extra.UpdateRestart.ToolTip",
            UpdateRestart);
        _backToTop = CreateButton(
            "lucide/arrow-up-to-line",
            "Main.Extra.BackToTop.ToolTip",
            BackToTop);
        _download = CreateButton(
            "lucide/download",
            "Main.Extra.TaskManager.ToolTip",
            ShowTaskManager);
        _april = CreateButton("lucide/flag", "Main.Extra.GiveUp.ToolTip", AprilGiveUp);
        _shutdown = CreateButton(
            "lucide/power",
            "Main.Extra.ShutdownMinecraft.ToolTip",
            ShutdownMinecraft);
        _log = CreateButton("lucide/scroll-text", "Main.Extra.GameLog.ToolTip", ShowGameLog);
        _music = CreateButton(
            string.Empty,
            string.Empty,
            ToggleMusic,
            () => MusicNextAction?.Invoke());

        _stateTimer = new DispatcherTimer
        {
            Interval = StateRefreshInterval
        };
        _stateTimer.Tick += (_, _) => RefreshAllStates();
        Loaded += (_, _) =>
        {
            RefreshAllStates();
            _stateTimer.Start();
        };
        Unloaded += (_, _) =>
        {
            _stateTimer.Stop();
            if (_hookedScroll is not null) _hookedScroll.ScrollChanged -= OnScrollChanged;
            _hookedScroll = null;
        };
    }

    public static ExtraButtonsPanel? Current { get; private set; }

    public static bool IsAprilGiveup { get; private set; }

    public static Func<MusicButtonState?>? MusicStateProvider { get; set; }

    public static Action? MusicToggleAction { get; set; }

    public static Action? MusicNextAction { get; set; }

    public static Func<bool>? GameLogProvider { get; set; }

    public static Action? AprilGiveupResetAction { get; set; }

    private static MyScrollViewer? CurrentScroll =>
        (PageRouter.CurrentPage as MyPageRight)?.PanScroll;

    public void RefreshDownloadButton()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshDownloadButton);
            return;
        }

        SetShown(
            _download,
            NetFacade.HasDownloadingTask() && PageRouter.Current.Page != PageIds.TaskManager);
        UpdateButtonProgress(Loading.loaderTaskbarProgress);
    }

    public void ShowUpdateRestartButton(string tooltipKey, params object?[] args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowUpdateRestartButton(tooltipKey, args));
            return;
        }

        _updateRestart.Value.Show = true;
        LocalizedText.Bind(
            _updateRestart.Value,
            ToolTip.TipProperty,
            () => Lang.Text(tooltipKey, args));
    }

    public void RefreshShutdownButton()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshShutdownButton);
            return;
        }

        SetShown(_shutdown, GameWatcherService.HasLiveSessions);
    }

    /// <summary>刷新右下角“游戏日志”快捷按钮的显示状态，供日志页进出时调用。</summary>
    public void RefreshGameLogButton()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshGameLogButton);
            return;
        }

        SetShown(_log, ShowLogButton());
    }

    public void RefreshAllStates()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshAllStates);
            return;
        }

        try
        {
            UpdateScrollHook();
            SetShown(_updateRestart, UpdateManager.IsUpdateWaitingRestart);
            SetShown(_backToTop, CanScrollToTop());
            RefreshDownloadButton();
            SetShown(
                _april,
                Basics.IsAprilFool && !IsAprilGiveup && PageRouter.Current.Page == PageIds.Launch);
            SetShown(_shutdown, GameWatcherService.HasLiveSessions);
            SetShown(_log, ShowLogButton());
            RefreshMusicButton();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn("UI", $"刷新快捷按钮失败：{ex.Message}");
        }
    }

    public void UpdateButtonProgress(double progress)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => UpdateButtonProgress(progress));
            return;
        }

        if (_download.IsValueCreated) _download.Value.Progress = Math.Clamp(progress, 0d, 1d);
    }

    public void RefreshBackButton()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshBackButton);
            return;
        }

        SetShown(_backToTop, CanScrollToTop());
    }

    private static void SetShown(Lazy<MyExtraButton> button, bool show)
    {
        if (show || button.IsValueCreated) button.Value.Show = show;
    }

    private Lazy<MyExtraButton> CreateButton(
        string icon,
        string tipKey,
        Action action,
        Action? rightClick = null)
    {
        var order = _buttons.Count;
        var entry = new Lazy<MyExtraButton>(() =>
        {
            if (Children.Count == 0) MyExtraButton.AttachStyles(this);
            var button = new MyExtraButton(true)
            {
                SvgIcon = icon,
                IsVisible = false,
                IsHitTestVisible = false
            };
            if (!string.IsNullOrEmpty(tipKey))
                button.SetLocalizedValue(ToolTip.TipProperty, tipKey);
            button.Click += (_, _) => action();
            if (rightClick is not null)
            {
                button.CanRightClick = true;
                button.RightClick += (_, _) => rightClick();
            }

            var index = 0;
            for (var i = 0; i < order; i++)
                if (_buttons[i].IsValueCreated)
                    index++;
            Children.Insert(index, button);
            return button;
        });
        _buttons.Add(entry);
        return entry;
    }

    private void RefreshMusicButton()
    {
        var state = MusicStateProvider?.Invoke();
        var show = state is { Visible: true } && MediaService.Current?.IsAvailable == true;
        if (!show && !_music.IsValueCreated) return;
        var music = _music.Value;
        music.Show = show;
        if (state is null) return;

        music.SvgIcon = state.Value.Playing ? "lucide/music" : "lucide/play";
        music.LogoScale = state.Value.Playing ? 1d : 0.8d;
        if (!string.IsNullOrEmpty(state.Value.TipText))
            ToolTip.SetTip(music, state.Value.TipText);
    }

    private void UpdateScrollHook()
    {
        var scroll = CurrentScroll;
        if (ReferenceEquals(scroll, _hookedScroll)) return;
        if (_hookedScroll is not null) _hookedScroll.ScrollChanged -= OnScrollChanged;
        _hookedScroll = scroll;
        if (_hookedScroll is not null) _hookedScroll.ScrollChanged += OnScrollChanged;
    }

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        SetShown(_backToTop, CanScrollToTop());
    }

    private static bool ShowLogButton()
    {
        if (GameLogProvider is null) return false;
        if (PageRouter.Current.Page == PageIds.GameLog) return false;
        return GameLogProvider?.Invoke() ?? GameWatcherService.Sessions.Count > 0;
    }

    private bool CanScrollToTop()
    {
        var scroll = CurrentScroll;
        if (scroll is not { IsVisible: true }) return false;
        var windowHeight = (TopLevel.GetTopLevel(this) as Window)?.Bounds.Height ?? 500d;
        var shown = _backToTop.IsValueCreated && _backToTop.Value.Show;
        return scroll.Offset.Y > windowHeight + (shown ? 0d : 700d);
    }

    private static void BackToTop()
    {
        var scroll = CurrentScroll;
        if (scroll is null)
        {
            LogWrapper.Warn("UI", "无法返回顶部：当前页面没有可滚动区域");
            return;
        }

        scroll.PerformVerticalOffsetDelta(-scroll.Offset.Y);
    }

    private static void ShowTaskManager()
    {
        PageRouter.Navigate(PageIds.TaskManager);
    }

    private static void ShowGameLog()
    {
        PageRouter.Navigate(PageIds.GameLog);
    }

    private static async void UpdateRestart()
    {
        await UpdateManager.ApplyPendingUpdateAndExitAsync(true);
    }

    private static void AprilGiveUp()
    {
        if (!Basics.IsAprilFool || IsAprilGiveup) return;
        IsAprilGiveup = true;
        UiInteraction.Hint("=D", NotificationType.Success);
        try
        {
            AprilGiveupResetAction?.Invoke();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn("UI", $"愚人节状态复位失败：{ex.Message}");
        }

        Current?.RefreshAllStates();
    }

    private static void ShutdownMinecraft()
    {
        try
        {
            GameWatcherService.KillAll();
            GameLaunch.mcLaunchLoaderReal?.Abort();
            UiInteraction.Hint(
                Lang.Text("Main.ShutdownMinecraft.Success"),
                NotificationType.Success);
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "强制关闭所有 Minecraft 失败");
        }
    }

    private static void ToggleMusic()
    {
        MusicToggleAction?.Invoke();
    }

    /// <summary>音乐按钮的展示状态。</summary>
    public readonly record struct MusicButtonState(
        bool Visible,
        bool Playing,
        string? TipText);
}