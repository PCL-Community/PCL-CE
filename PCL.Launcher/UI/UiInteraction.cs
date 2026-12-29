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
using PCL.Core.UI;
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

    internal static void RunWithShell(Action<ExtraButtonsPanel> action)
    {
        RunOnUi(() =>
        {
            if (ExtraButtonsPanel.Current is { } panel)
                action(panel);
            else
                Lifecycle.When(LifecycleState.WindowCreated, () => RunWithShell(action));
        });
    }

    internal static void RefreshDownloadButton()
    {
        RunWithShell(panel => panel.RefreshDownloadButton());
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

    public Task<bool> ShowAnnouncementDialogAsync(ApiV3AnnouncementItem announcement)
    {
        return ShowAnnouncementDialogAsync(
            announcement,
            DialogService.Instance,
            UiInteraction.OpenWebsite);
    }

    public Task<string?> ShowStartupAnnouncementsAsync(IReadOnlyList<ApiV3AnnouncementItem> unread)
    {
        return ShowStartupAnnouncementsAsync(
            unread,
            DialogService.Instance,
            UiInteraction.OpenWebsite);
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
        UiInteraction.RunWithShell(shell => shell.ShowUpdateRestartButton(tooltipKey, args));
    }

    public void RefreshDownloadButton()
    {
        UiInteraction.RefreshDownloadButton();
    }

    public void UpdateSetupButton(string textKey, bool enabled, params object?[] args)
    {
        UiInteraction.RunOnUi(() =>
        {
            var route = new PageRoute(PageIds.Setup, SubPageIds.SetupUpdate);
            if (PageRegistry.GetHost(route.Page)?.GetRight(route) is PageSetupUpdate page)
                page.SetUpdateButton(textKey, enabled, args);
        });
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

    internal static async Task<string?> ShowStartupAnnouncementsAsync(
        IReadOnlyList<ApiV3AnnouncementItem> unread,
        IDialogService dialogs,
        Action<string> openWebsite)
    {
        if (unread.Count == 0) return null;
        var selected = unread[0];
        if (unread.Count > 1)
        {
            var list = new SelectDialogRequest
            {
                Title = Lang.Text("Setup.Update.Announcement.UnreadTitle"),
                Options = unread
                    .Select(item =>
                    {
                        var date = Lang.Date(item.PublishedAt.ToLocalTime(), "g");
                        return new DialogOption
                        {
                            Text = AnnouncementTitle(item),
                            Description = item.Pinned
                                ? $"{Lang.Text("Setup.Update.Announcement.Pinned")}  {date}"
                                : date
                        };
                    })
                    .ToList(),
                Buttons = DialogButtons.Create(
                    "Setup.Update.Announcement.ReadNow",
                    "Setup.Update.Announcement.ReadLater")
            };
            var choice = await dialogs.ShowAsync(list).ConfigureAwait(false);
            if (!choice.IsConfirmed
                || choice.SelectedIndex is not { } index
                || (uint)index >= unread.Count)
                return null;
            selected = unread[index];
        }

        var shown = await ShowAnnouncementDialogAsync(selected, dialogs, openWebsite)
            .ConfigureAwait(false);
        return shown ? selected.Id : null;
    }

    private static string AnnouncementTitle(ApiV3AnnouncementItem announcement)
    {
        return string.IsNullOrWhiteSpace(announcement.Title)
            ? Lang.Text("Setup.Update.Announcement.Title")
            : announcement.Title.Trim();
    }

    internal static async Task<bool> ShowAnnouncementDialogAsync(
        ApiV3AnnouncementItem announcement,
        IDialogService dialogs,
        Action<string> openWebsite)
    {
        ArgumentNullException.ThrowIfNull(announcement);

        var links = (
            from action in announcement.Actions
            where !string.IsNullOrWhiteSpace(action.Label)
                && AnnouncementManager.IsSafeActionUrl(action.Url)
            let url = new Uri(action.Url.Trim(), UriKind.Absolute)
            select new DialogOption
            {
                Text = action.Label.Trim(),
                Description = url.IdnHost,
                SvgIcon = "lucide/external-link",
                Tag = url.AbsoluteUri
            }).ToList();

        var title = AnnouncementTitle(announcement);
        var buttons = links.Count switch
        {
            0 => DialogButtons.Close,
            1 => DialogButtons.Create("Setup.Update.Announcement.Link", "Common.Action.Close"),
            _ => DialogButtons.Create("Setup.Update.Announcement.Links", "Common.Action.Close")
        };
        DialogRequest notice = string.IsNullOrWhiteSpace(announcement.BodyMarkdown)
            ? new TextDialogRequest
            {
                Title = Lang.Text("Setup.Update.Announcement.Title"),
                Content = title,
                Buttons = buttons
            }
            : new MarkdownDialogRequest
            {
                Title = title,
                Content = announcement.BodyMarkdown,
                Buttons = buttons
            };
        var result = await dialogs.ShowAsync(notice).ConfigureAwait(false);
        if (!result.IsConfirmed || links.Count == 0)
            return result.Button != 0;

        if (links.Count == 1 && links[0].Tag is string singleUrl)
        {
            var confirm = await dialogs
                .ShowAsync(
                    new TextDialogRequest
                    {
                        Title = Lang.Text("Setup.Update.Announcement.ConfirmLink"),
                        Content = $"{links[0].Text}\n{singleUrl}",
                        Buttons = DialogButtons.Create("Common.Action.Open", "Common.Action.Cancel")
                    })
                .ConfigureAwait(false);
            if (confirm.IsConfirmed) openWebsite(singleUrl);
            return true;
        }

        var choice = await dialogs
            .ShowAsync(
                new SelectDialogRequest
                {
                    Title = Lang.Text("Setup.Update.Announcement.ChooseLink"),
                    Options = links,
                    Buttons = DialogButtons.Create("Common.Action.Open", "Common.Action.Cancel")
                })
            .ConfigureAwait(false);
        if (choice is { IsConfirmed: true, SelectedIndex: { } index }
            && (uint)index < links.Count
            && links[index].Tag is string urlToOpen)
            openWebsite(urlToOpen);

        return true;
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
        WithLaunchPage(host => host.Left.RefreshLaunchButtons());
    }

    public void RefreshLaunchPage(bool show)
    {
        WithLaunchPage(host => host.Left.RefreshLaunchPage(show));
    }

    public void AppendLaunchLog(string text)
    {
        LogWrapper.Info("Launch", text);
        WithLaunchPage(host => host.Right.AppendLaunchLog(text));
    }

    public void ClearLaunchLog()
    {
        WithLaunchPage(host => host.Right.ClearLaunchLog());
    }

    public void ShowLoginPage()
    {
        WithLaunchPage(host => host.Left.ShowLogin());
    }

    public void ShowLaunchingPage()
    {
        WithLaunchPage(host => host.Left.ShowLaunching());
    }

    public void RefreshLaunching()
    {
        WithLaunchPage(host => host.Left.RefreshLaunching());
    }

    public void AttachLogPage(GameSession session)
    {
        UiInteraction.RunOnUi(() =>
        {
            var route = new PageRoute(PageIds.GameLog);
            if (PageRegistry.GetHost(route.Page)?.GetLeft(route) is PageLogLeft page)
                page.AttachSession(session);
            PageRouter.Navigate(route);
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

    private static void WithLaunchPage(Action<PageLaunchHost> action)
    {
        UiInteraction.RunOnUi(() =>
        {
            if (PageRegistry.GetHost(PageIds.Launch) is PageLaunchHost host)
                action(host);
        });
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
        UiInteraction.RefreshDownloadButton();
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