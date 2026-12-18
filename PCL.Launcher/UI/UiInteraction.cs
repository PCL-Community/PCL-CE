using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using PCL.Core.ApiV3;
using PCL.Core.App;
using PCL.Core.App.IoC;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Watcher;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.Updates;
using PCL.Navigation;
using PCL.Views.Pages.Launch;
using PCL.Views.Pages.Log;
using PCL.Views.Pages.Setup;
using PCL.Views.Shell;

namespace PCL.UI;

/// <summary>把业务层 UI 交互落到界面的弹窗、提示与导航服务。</summary>
internal static class UiInteraction
{
    internal static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
        ?.MainWindow;

    internal static void Hint(string text, NotificationType type)
    {
        HintService.Show(
            type switch
            {
                NotificationType.Success => Hints.Success(text),
                NotificationType.Warning => Hints.Warning(text),
                NotificationType.Error => Hints.Error(text),
                _ => Hints.Info(text)
            });
    }

    internal static async Task<int> MessageAsync(
        string text,
        string? title,
        string? button1,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        Action? button1Action = null,
        Action? button2Action = null,
        Action? button3Action = null)
    {
        var request = CreateMessageRequest(
            text,
            title,
            button1,
            button2,
            button3,
            isWarn,
            button1Action,
            button2Action,
            button3Action);
        return (await DialogService.Instance.ShowAsync(request)).Button;
    }

    internal static int MessageBlockingOnWorkerThread(
        string text,
        string? title,
        string? button1,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        Action? button1Action = null,
        Action? button2Action = null,
        Action? button3Action = null)
    {
        var request = CreateMessageRequest(
            text,
            title,
            button1,
            button2,
            button3,
            isWarn,
            button1Action,
            button2Action,
            button3Action);
        return DialogService.Instance.ShowBlockingOnWorkerThread(request).Button;
    }

    internal static void MessageNotification(
        string text,
        string? title,
        string? button1,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        Action? button1Action = null,
        Action? button2Action = null,
        Action? button3Action = null)
    {
        var request = CreateMessageRequest(
            text,
            title,
            button1,
            button2,
            button3,
            isWarn,
            button1Action,
            button2Action,
            button3Action);
        DialogService.Instance.ShowNotification(request);
    }

    private static TextDialogRequest CreateMessageRequest(
        string text,
        string? title,
        string? button1,
        string? button2,
        string? button3,
        bool isWarn,
        Action? button1Action,
        Action? button2Action,
        Action? button3Action)
    {
        var buttons = new List<DialogButton>();
        Add(button1, button1Action);
        Add(button2, button2Action);
        Add(button3, button3Action);

        return new TextDialogRequest
        {
            Title = title ?? "",
            Content = text,
            Buttons = buttons.Count == 0 ? DialogButtons.Ok : DialogButtons.From(buttons.ToArray()),
            IsWarn = isWarn
        };

        void Add(string? buttonText, Action? action)
        {
            if (!string.IsNullOrEmpty(buttonText))
                buttons.Add(DialogButton.Create(buttonText, action));
        }
    }

    internal static async Task<string?> InputAsync(
        string title,
        string content = "",
        string defaultValue = "")
    {
        return (await DialogService.Instance.ShowAsync(
            new InputDialogRequest
            {
                Title = title,
                Content = content,
                DefaultValue = defaultValue
            })).InputText;
    }

    internal static string? InputBlockingOnWorkerThread(
        string title,
        string content = "",
        string defaultValue = "")
    {
        return DialogService.Instance.ShowBlockingOnWorkerThread(
                new InputDialogRequest
                {
                    Title = title,
                    Content = content,
                    DefaultValue = defaultValue
                })
            .InputText;
    }

    internal static async Task<int?> SelectAsync(string title, IReadOnlyList<string> options)
    {
        return (await DialogService.Instance.ShowAsync(
            new SelectDialogRequest
            {
                Title = title,
                Options = CreateOptions(options)
            })).SelectedIndex;
    }

    internal static int? SelectBlockingOnWorkerThread(string title, IReadOnlyList<string> options)
    {
        return DialogService.Instance.ShowBlockingOnWorkerThread(
                new SelectDialogRequest
                {
                    Title = title,
                    Options = CreateOptions(options)
                })
            .SelectedIndex;
    }

    internal static async Task<IReadOnlyList<int>?> MultiSelectAsync(
        string title,
        IReadOnlyList<string> options)
    {
        var result = await DialogService.Instance.ShowAsync(
            new SelectDialogRequest
            {
                Title = title,
                Options = CreateOptions(options),
                MultiSelect = true
            });
        return result.SelectedIndices;
    }

    internal static IReadOnlyList<int>? MultiSelectBlockingOnWorkerThread(
        string title,
        IReadOnlyList<string> options)
    {
        return DialogService.Instance.ShowBlockingOnWorkerThread(
                new SelectDialogRequest
                {
                    Title = title,
                    Options = CreateOptions(options),
                    MultiSelect = true
                })
            .SelectedIndices;
    }

    private static DialogOption[] CreateOptions(IReadOnlyList<string> options)
    {
        return
        [
            .. options.Select(option => new DialogOption
            {
                Text = option
            })
        ];
    }

    internal static void OpenWebsite(string url)
    {
        try
        {
            Process.Start(
                new ProcessStartInfo(url)
                {
                    UseShellExecute = true
                });
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", $"打开网页失败：{url}");
        }
    }

    internal static void Shutdown()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
            desktop)
            desktop.Shutdown();
    }

    /// <summary>更新完成后重启：交给生命周期在服务停止（含单实例锁释放）后以相同参数重新拉起当前可执行文件。</summary>
    internal static void Restart()
    {
        try
        {
            Lifecycle.RequestRestartOnExit(_GetRestartArguments());
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "更新后重启请求失败，无法自动重启，请手动重新启动启动器");
            throw;
        }

        Shutdown();
    }

    private static string? _GetRestartArguments()
    {
        var arguments = Environment.GetCommandLineArgs();
        if (arguments.Length <= 1) return null;
        return string.Join(
            ' ',
            arguments
                .Skip(1)
                .Select(static argument =>
                    argument.Length == 0
                    || argument.Any(char.IsWhiteSpace)
                    || argument.Contains('"')
                        ? "\"" + argument.Replace("\"", "\\\"") + "\""
                        : argument));
    }

    /// <summary>把动作调度到 UI 线程；界面尚未就绪时直接执行，由动作自身处理空窗口。</summary>
    internal static void RunOnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    internal static void WarnMissing(string feature, string todoId)
    {
        LogWrapper.Warn(
            "UI",
            $"UI {feature} 的界面宿主尚未接入（{todoId}），本次调用已跳过；需要页面/壳登记对应 页面/壳契约 接口");
    }

    internal static void NotImplemented(string feature, string todoId)
    {
        LogWrapper.Warn(
            "UI",
            $"UI {feature} 尚未实现（TODO({todoId})），本次调用已忽略");
    }

    internal static bool TryShellAction(
        string feature,
        string todoId,
        Action<ExtraButtonsPanel> action)
    {
        var shell = ExtraButtonsPanel.Current;
        if (shell is not null)
        {
            RunOnUi(() => action(shell));
            return true;
        }

        WarnMissing(feature, todoId);
        return false;
    }

    internal static void RefreshDownloadButton(string feature)
    {
        var panel = ExtraButtonsPanel.Current;
        if (panel is not null)
        {
            RunOnUi(panel.RefreshDownloadButton);
            return;
        }

        WarnMissing(feature, "SHELL");
    }
}

/// <summary>业务层与用户的交互：提示、消息框、确认与打开网页。</summary>
public sealed class UserInteractionBridge : IUserInteraction
{
    public void ShowHint(string text, NotificationType type = NotificationType.Info)
    {
        UiInteraction.Hint(text, type);
    }

    public void ShowMessageBox(
        string text,
        string? title = null,
        string? button1 = null,
        bool isWarn = false)
    {
        UiInteraction.MessageNotification(text, title, button1, isWarn: isWarn);
    }

    public void OpenWebsite(string url)
    {
        UiInteraction.OpenWebsite(url);
    }

    public bool ShowConfirm(
        string text,
        string? title = null,
        string? confirmText = null,
        string? cancelText = null)
    {
        return UiInteraction.MessageBlockingOnWorkerThread(
                text,
                title,
                confirmText ?? Lang.Text("Common.Action.Confirm"),
                cancelText ?? Lang.Text("Common.Action.Cancel"))
            == 1;
    }
}

/// <summary>更新流程的通知桥接：更新页导航、重启按钮、下载按钮、公告弹窗与设置页按钮都接到真实界面。</summary>
public sealed class UpdateUiBridge : IUpdateUi
{
    public int ShowMessageBox(
        string caption,
        string? title = null,
        string? button1 = null,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        Action? button1Action = null,
        Action? button2Action = null,
        Action? button3Action = null)
    {
        return UiInteraction.MessageBlockingOnWorkerThread(
            caption,
            title,
            button1,
            button2,
            button3,
            isWarn,
            button1Action,
            button2Action,
            button3Action);
    }

    public async Task ShowAnnouncementDialogAsync(ApiV3AnnouncementItem announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        var buttons = new List<DialogButton>
        {
            DialogButton.Create(Lang.Text("Common.Action.Confirm"))
        };

        if (announcement.Actions is { Count: > 0 })
            foreach (var action in announcement.Actions)
            {
                if (buttons.Count >= 3)
                    break;
                if (string.IsNullOrWhiteSpace(action.Label))
                    continue;
                if (!AnnouncementManager.IsSafeActionUrl(action.Url))
                    continue;

                var capturedUrl = action.Url.Trim();
                buttons.Add(
                    DialogButton.Create(
                        action.Label.Trim(),
                        () => UiInteraction.OpenWebsite(capturedUrl)));
            }

        var isWarn = announcement.Pinned;

        var markdown = string.IsNullOrWhiteSpace(announcement.BodyMarkdown)
            ? announcement.Title
            : announcement.BodyMarkdown;

        await DialogService
            .Instance.ShowAsync(
                new MarkdownDialogRequest
                {
                    Title = string.IsNullOrWhiteSpace(announcement.Title)
                        ? Lang.Text("Setup.Update.Announcement.Title")
                        : announcement.Title,
                    Content = markdown,
                    Buttons = DialogButtons.From(buttons.ToArray()),
                    IsWarn = isWarn
                })
            .ConfigureAwait(false);
    }

    public void ShowHint(string text, UpdateHintSeverity severity = UpdateHintSeverity.Info)
    {
        var type = severity switch
        {
            UpdateHintSeverity.Success => NotificationType.Success,
            UpdateHintSeverity.Error => NotificationType.Error,
            _ => NotificationType.Info
        };
        UiInteraction.Hint(text, type);
    }

    public void NavigateSetupUpdate()
    {
        UiInteraction.RunOnUi(() => PageRouter.Navigate(PageIds.Setup, SubPageIds.SetupUpdate));
    }

    public void ShowUpdateRestartButton(string tooltipKey, params object?[] args)
    {
        UiInteraction.TryShellAction(
            nameof(ShowUpdateRestartButton),
            "SHELL",
            shell => shell.ShowUpdateRestartButton(tooltipKey, args));
    }

    public void RefreshDownloadButton()
    {
        UiInteraction.RefreshDownloadButton(nameof(RefreshDownloadButton));
    }

    public void UpdateSetupButton(string textKey, bool enabled, params object?[] args)
    {
        var page = PageSetupUpdate.Current
            ?? PageRouter.CurrentPage as PageSetupUpdate;
        if (page is null)
        {
            UiInteraction.WarnMissing(nameof(UpdateSetupButton), "SETUP");
            return;
        }

        UiInteraction.RunOnUi(() => page.SetUpdateButton(textKey, enabled, args));
    }

    public void ExitApplication(bool restart)
    {
        UiInteraction.RunOnUi(() =>
        {
            if (restart)
            {
                UiInteraction.Restart();
                return;
            }

            UiInteraction.Shutdown();
        });
    }
}

/// <summary>启动流程通知桥接：导航、日志与页面状态都转发到启动页/日志页宿主。</summary>
public sealed class LaunchUiBridge : ILaunchUi
{
    public int ShowMessageBox(
        string text,
        string? title = null,
        string? button1 = null,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false,
        bool forceWait = false,
        Action? button1Action = null)
    {
        return UiInteraction.MessageBlockingOnWorkerThread(
            text,
            title,
            button1,
            button2,
            button3,
            isWarn,
            button1Action);
    }

    public void SetGpuPreference(string javaExePath, bool preference)
    {
        var service = ApplicationRuntime.Current.Platform.GpuPreference;
        if (!service.IsSupported)
        {
            LogWrapper.Debug("UI", "当前平台不提供 GPU 偏好服务");
            return;
        }

        service.Set(javaExePath, preference);
    }

    public int? ShowSelect(string caption, IReadOnlyList<string> options)
    {
        return UiInteraction.SelectBlockingOnWorkerThread(caption, options);
    }

    public Task<int?> ShowSelectAsync(string caption, IReadOnlyList<string> options)
    {
        return UiInteraction.SelectAsync(caption, options);
    }

    public void OpenExplorer(string path)
    {
        Basics.OpenPath(path);
    }

    public void PrepareLaunchNavigation()
    {
        PageRouter.Navigate(PageIds.Launch);
    }

    public void RefreshLaunchButtons()
    {
        if (PageLaunchLeft.Current is { } page)
        {
            UiInteraction.RunOnUi(page.RefreshLaunchButtons);
            return;
        }

        UiInteraction.WarnMissing(nameof(RefreshLaunchButtons), "LAUNCH");
    }

    public void RefreshLaunchPage(bool show)
    {
        if (PageLaunchLeft.Current is { } page)
        {
            UiInteraction.RunOnUi(() => page.RefreshLaunchPage(show));
            return;
        }

        UiInteraction.WarnMissing(nameof(RefreshLaunchPage), "LAUNCH");
    }

    public void AppendLaunchLog(string text)
    {
        LogWrapper.Info("Launch", text);
        if (PageLaunchRight.Current is { } sink)
        {
            UiInteraction.RunOnUi(() => sink.AppendLaunchLog(text));
            return;
        }

        UiInteraction.WarnMissing(nameof(AppendLaunchLog), "LAUNCH");
    }

    public void ClearLaunchLog()
    {
        if (PageLaunchRight.Current is { } sink)
        {
            UiInteraction.RunOnUi(sink.ClearLaunchLog);
            return;
        }

        UiInteraction.WarnMissing(nameof(ClearLaunchLog), "LAUNCH");
    }

    public void ShowLoginPage()
    {
        if (PageLaunchLeft.Current is { } page)
        {
            UiInteraction.RunOnUi(page.ShowLogin);
            return;
        }

        UiInteraction.WarnMissing(nameof(ShowLoginPage), "LAUNCH");
    }

    public void ShowLaunchingPage()
    {
        if (PageLaunchLeft.Current is { } page)
        {
            UiInteraction.RunOnUi(page.ShowLaunching);
            return;
        }

        UiInteraction.WarnMissing(nameof(ShowLaunchingPage), "LAUNCH");
    }

    public void RefreshLaunching()
    {
        if (PageLaunchLeft.Current is { } page)
        {
            UiInteraction.RunOnUi(page.RefreshLaunching);
            return;
        }

        UiInteraction.WarnMissing(nameof(RefreshLaunching), "LAUNCH");
    }

    public void AttachLogPage(GameSession session)
    {
        // 导航与页面创建必须同处 UI 线程；PageLogLeft.Current 在宿主创建左页时同步赋值。
        UiInteraction.RunOnUi(() =>
        {
            PageRouter.Navigate(PageIds.GameLog);
            if (PageLogLeft.Current is { } sink)
            {
                sink.AttachSession(session);
                return;
            }

            UiInteraction.WarnMissing(nameof(AttachLogPage), "LOG");
        });
    }

    public void SetMainWindowState(LaunchWindowState state)
    {
        if (state == LaunchWindowState.Exit)
        {
            UiInteraction.Shutdown();
            return;
        }

        var window = UiInteraction.MainWindow;
        if (window is null) return;
        if (state == LaunchWindowState.Hide) window.Hide();
        else window.WindowState = WindowState.Minimized;
    }

    public (double Width, double Height) GetMainPanSize()
    {
        var window = UiInteraction.MainWindow;
        return window is null ? (0, 0) : (window.Bounds.Width, window.Bounds.Height);
    }
}

/// <summary>Comp 业务的选择/输入弹窗与下载按钮桥接。</summary>
public sealed class CompUiBridge : ICompUi
{
    public int? ShowSelect(
        string caption,
        string? title,
        IReadOnlyList<string> options,
        string? confirmText = null,
        string? cancelText = null)
    {
        return UiInteraction.SelectBlockingOnWorkerThread(title ?? caption, options);
    }

    public List<int>? ShowMultiSelect(
        string caption,
        string? title,
        IReadOnlyList<string> options,
        string? confirmText = null,
        string? cancelText = null)
    {
        return UiInteraction.MultiSelectBlockingOnWorkerThread(title ?? caption, options)?.ToList();
    }

    public string? ShowInput(string title, string text = "", string defaultInput = "")
    {
        return UiInteraction.InputBlockingOnWorkerThread(title, text, defaultInput);
    }

    public void RefreshDownloadButton()
    {
        UiInteraction.RefreshDownloadButton(nameof(RefreshDownloadButton));
    }

    public void LoaderStateChangedHintOnly(Loading.LoaderBase loader)
    {
        switch (loader.State)
        {
            case LoadState.Finished:
                UiInteraction.Hint(
                    $"{loader.DisplayName}{Lang.Text("Common.Status.Success")}",
                    NotificationType.Success);
                break;
            case LoadState.Failed:
                UiInteraction.Hint(
                    $"{loader.DisplayName}{Lang.Text("Common.Status.Failure")}{loader.Error?.Message}",
                    NotificationType.Error);
                break;
            case LoadState.Aborted:
                UiInteraction.Hint(
                    $"{loader.DisplayName}{Lang.Text("Common.Status.Cancelled")}",
                    NotificationType.Info);
                break;
            case LoadState.Waiting:
            case LoadState.Loading:
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(loader));
        }
    }

    public int ShowDialog(
        string caption,
        string? title,
        string? button1,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false)
    {
        return UiInteraction.MessageBlockingOnWorkerThread(
            caption,
            title,
            button1,
            button2,
            button3,
            isWarn);
    }

    public Task<int> ShowDialogAsync(
        string caption,
        string? title,
        string? button1,
        string? button2 = "",
        string? button3 = "",
        bool isWarn = false)
    {
        return UiInteraction.MessageAsync(caption, title, button1, button2, button3, isWarn);
    }
}