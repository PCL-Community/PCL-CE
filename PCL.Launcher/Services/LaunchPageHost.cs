using Avalonia.Threading;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.Minecraft.Watcher;
using PCL.Navigation;
using PCL.Views.Pages.Instance;
using PCL.Views.Pages.Launch;
using PCL.Views.Pages.Log;

namespace PCL.Services;

/// <summary>把启动页操作落到具体页面和导航。</summary>
public sealed class LaunchPageHost : ILaunchPageHost
{
    private static PageLaunchHost? LaunchPage =>
        PageRegistry.GetHost(PageIds.Launch) as PageLaunchHost;

    public void ShowLaunching()
    {
        OnUi(() =>
        {
            PageRouter.Navigate(PageIds.Launch);
            LaunchPage?.Left.ShowLaunching();
        });
    }

    public void ShowLogin()
    {
        OnUi(() =>
        {
            if (GameLaunchService.Resolve().IsLaunching || LaunchPage is not { } host)
                return;
            host.Left.ShowLogin();
            host.Left.RefreshLaunchButtons();
        });
    }

    public void ClearLaunchLog()
    {
        OnUi(() => LaunchPage?.Right.ClearLaunchLog());
    }

    public void AppendLaunchLog(string text)
    {
        OnUi(() => LaunchPage?.Right.AppendLaunchLog(text));
    }

    public void AttachLog(GameSession session)
    {
        OnUi(() =>
        {
            var route = new PageRoute(PageIds.GameLog);
            if (PageRegistry.GetHost(route.Page)?.GetLeft(route) is PageLogLeft page)
                page.AttachSession(session);
            PageRouter.Navigate(route);
        });
    }

    public void NavigateToDownloadInstall()
    {
        OnUi(() => PageRouter.Navigate(PageIds.Download, SubPageIds.DownloadInstall));
    }

    public void NavigateToInstanceSelect()
    {
        OnUi(() => PageRouter.Navigate(PageIds.InstanceSelect));
    }

    public void NavigateToInstanceSetup(MinecraftInstance instance)
    {
        OnUi(() => PageRouter.Navigate(PageIds.InstanceSetup, null, instance));
    }

    public void BeginAuthProfile(string authServerAddress, ProfileType profileType)
    {
        OnUi(() =>
        {
            PageLoginAuth.PendingAuthServer = authServerAddress;
            PageRouter.Navigate(PageIds.Launch);
            LaunchPage?.Left.RefreshPage(true, profileType);
        });
    }

    public void RefreshInstanceList()
    {
        OnUi(() => PageInstanceLeft.Current?.RefreshForInstanceChange());
    }

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}