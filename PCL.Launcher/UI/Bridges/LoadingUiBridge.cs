using Avalonia.Threading;
using PCL.UI.SystemIntegration;
using PCL.Views.Pages.Speed;

namespace PCL.UI.Bridges;

/// <summary>加载框架通知：下载按钮、任务栏进度与任务管理页事件。</summary>
public sealed class LoadingUiBridge : ILoadingUi
{
    public void TaskAdded(Loading.LoaderBase loader)
    {
        NotifyTaskPage(() => TaskManagerHost.OnTaskAdded(loader));
    }

    public void TaskRemoved(Loading.LoaderBase loader)
    {
        NotifyTaskPage(() => TaskManagerHost.OnTaskRemoved(loader));
    }

    public void TaskRefreshed(Loading.LoaderBase loader)
    {
        NotifyTaskPage(() => TaskManagerHost.OnTaskRefreshed(loader));
    }

    public void RefreshDownloadButton()
    {
        UiInteraction.RefreshDownloadButton();
    }

    public void UpdateButtonProgress(double progress)
    {
        UiInteraction.RunWithShell(panel => panel.UpdateButtonProgress(progress));
    }

    public void UpdateTaskbar(TaskbarProgressState state, double progress)
    {
        TaskbarProgress.Update(state, progress);
    }

    /// <summary>任务列表事件在业务线程触发，统一投递到 UI 线程，确保页面读到最新的任务栏列表。</summary>
    private static void NotifyTaskPage(Action update)
    {
        Dispatcher.UIThread.Post(() =>
        {
            update();
            UiInteraction.RefreshDownloadButton();
        });
    }
}