using PCL.Core.App.Localization;
using PCL.Core.UI;
using PCL.Core.UI.Hints;
using PCL.Download.Loaders;
using PCL.Network;
using PCL.Network.Loaders;

namespace PCL.Views.Pages.Download;

/// <summary>
/// 通用安装器另存服务：只依赖 <see cref="LoaderInstallerSpec" />，
/// 对静态地址列表与动态链接解析（如 OptiFine）提供统一的选路径、排队下载与状态提示流程。
/// </summary>
internal sealed class LoaderInstallerSaver : ILoaderInstallerSaver
{
    public void Save(LoaderInstallerSpec? spec)
    {
        if (spec is null)
            return;

        _ = SaveAsync(spec);
    }

    private static async Task SaveAsync(LoaderInstallerSpec spec)
    {
        try
        {
            if (spec.UsesDynamicResolution)
            {
                await SaveDynamicAsync(spec);
                return;
            }

            var urlList = (spec.StaticUrls ?? [])
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Distinct()
                .ToList();
            if (urlList.Count == 0)
            {
                HintService.Show(Hints.Error(Lang.Text("Download.Error.OperationFailed")));
                return;
            }

            var target = await SelectSaveTargetAsync(spec.FileName, spec.FilterKey);
            if (string.IsNullOrEmpty(target))
                return;

            StartSaveTask(
            [
                new LoaderDownload(
                    Lang.Text("Minecraft.Download.Stage.DownloadMainFile"),
                    [new DownloadFile(urlList, target, new FileChecker(1024 * 64))])
                {
                    ProgressWeight = 1d
                }
            ]);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "开始加载器安装器下载失败");
            HintService.Show(Hints.Error(Lang.Text("Download.Error.OperationFailed")));
        }
    }

    private static async Task SaveDynamicAsync(LoaderInstallerSpec spec)
    {
        var target = await SelectSaveTargetAsync(spec.FileName, spec.FilterKey);
        if (string.IsNullOrEmpty(target))
            return;

        var resolveStage = Lang.Text(
            spec.ResolveStageKey ?? "Minecraft.Download.Stage.DownloadMainFile");
        StartSaveTask(
        [
            new Loading.LoaderTask<int, List<DownloadFile>>(
                resolveStage,
                task =>
                {
                    var urls = spec.ResolveUrls!(progress => task.Progress = progress);
                    task.output = [new DownloadFile(urls, target, new FileChecker(1024 * 64))];
                })
            {
                ProgressWeight = 2d
            },
            new LoaderDownload(
                Lang.Text("Minecraft.Download.Stage.DownloadMainFile"),
                [])
            {
                ProgressWeight = 8d
            }
        ]);
    }

    private static Task<string> SelectSaveTargetAsync(string fileName, string? filterKey)
    {
        return SystemDialogs.SelectSaveFileAsync(
            Lang.Text("Download.Version.SelectSaveLocation"),
            fileName,
            filterKey is null ? "*.jar|*.jar" : Lang.Text(filterKey));
    }

    private static void StartSaveTask(List<Loading.LoaderBase> loaders)
    {
        var loader = new Loading.LoaderCombo<string>(
            Lang.Text("Minecraft.Download.Stage.DownloadMainFile"),
            loaders)
        {
            OnStateChanged = OnSaveStateChanged
        };
        loader.Start();
        Loading.LoaderTaskbarAdd(loader);
    }

    private static void OnSaveStateChanged(Loading.LoaderBase loader)
    {
        switch (loader.State)
        {
            case LoadState.Finished:
                HintService.Show(
                    Hints.Success($"{loader.name}{Lang.Text("Common.Status.Success")}"));
                break;
            case LoadState.Failed:
                HintService.Show(
                    Hints.Error(
                        $"{loader.name}{Lang.Text("Common.Status.Failure")}{loader.Error?.Message}"));
                break;
            case LoadState.Aborted:
                HintService.Show(
                    Hints.Info($"{loader.name}{Lang.Text("Common.Status.Cancelled")}"));
                break;
        }
    }
}
