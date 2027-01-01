using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.Minecraft.Versioning;
using PCL.Views.Pages.Download;

namespace PCL.UI.Controls.Minecraft;

internal sealed class MinecraftVersionCatalog(
    StackPanel host,
    DownloadVersionListMode mode,
    Action<JsonObject>? onSelect = null)
{
    private readonly HashSet<MyListItem> _visibleItems = [];
    private HashSet<string> _installed = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _installedScan;
    private JsonArray? _source;
    private bool _active;

    public LoadState State => GameDownload.dlClientListLoader.State;

    public string? Error => GameDownload.dlClientListLoader.Error?.Message;

    public string? BuildError { get; private set; }

    public bool IsRebuildPending { get; private set; }

    public bool HasVersions => host.Children.Count > 0;

    public event Action? StateChanged;

    public event Action? Rebuilt;

    public void Activate()
    {
        if (_active)
            return;
        _active = true;
        GameDownload.dlClientListLoader.PreviewFinish += OnVersionListPreviewFinish;
        GameDownload.dlClientListLoader.OnStateChangedUi += OnVersionListStateChanged;
        GameFolders.McFolderListLoader.PreviewFinish += OnFolderListPreviewFinish;
        McVersionTimelineStore.Default.TimelineUpdated += OnTimelineUpdated;
        Rebuild();
    }

    public void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        _installedScan?.Cancel();
        GameDownload.dlClientListLoader.PreviewFinish -= OnVersionListPreviewFinish;
        GameDownload.dlClientListLoader.OnStateChangedUi -= OnVersionListStateChanged;
        GameFolders.McFolderListLoader.PreviewFinish -= OnFolderListPreviewFinish;
        McVersionTimelineStore.Default.TimelineUpdated -= OnTimelineUpdated;
    }

    public void Refresh()
    {
        try
        {
            GameDownload.dlClientListLoader.Start(null, true);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "加载 Minecraft 版本列表失败");
            BuildError = ex.Message;
            RaiseStateChanged();
        }
    }

    public void Rebuild()
    {
        RebuildCore(false);
    }

    private void RebuildCore(bool force)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => RebuildCore(force));
            return;
        }

        if (!force
            && State is LoadState.Waiting or LoadState.Loading
            && host.Children.Count > 0)
        {
            IsRebuildPending = false;
            RaiseStateChanged();
            return;
        }

        IsRebuildPending = false;
        BuildError = null;
        try
        {
            var versions = GameDownload.dlClientListLoader.output.Value?["versions"] as JsonArray;
            if (force
                || !HasVersions
                || !ReferenceEquals(_source, versions)
                || host.Children.Any(child => child is MyCard
                {
                    SwapControl: not null, IsSwapped: false
                }))
            {
                host.Children.Clear();
                _source = versions;
                if (versions is { Count: > 0 })
                    DownloadVersionList.Build(host, versions, onSelect, mode, TrackItem);
            }

            RefreshInstalledMarks();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "构建 Minecraft 版本列表失败");
            BuildError = ex.Message;
            _source = null;
            host.Children.Clear();
        }

        Rebuilt?.Invoke();
        RaiseStateChanged();
    }

    private void TrackItem(MyListItem item)
    {
        item.AttachedToVisualTree += OnItemAttached;
        item.DetachedFromVisualTree += OnItemDetached;
    }

    private void OnItemAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is MyListItem item && _visibleItems.Add(item))
            UpdateInstalledMark(item);
    }

    private void OnItemDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is MyListItem item) _visibleItems.Remove(item);
    }

    private void UpdateInstalledMark(MyListItem item)
    {
        if (item.Tag is JsonObject version && version["id"]?.ToString() is { } id)
            DownloadVersionList.ApplyVersionTags(item, version, _installed.Contains(id));
    }

    public void RefreshInstalledMarks()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshInstalledMarks);
            return;
        }

        if (!_active || !HasVersions) return;
        _installedScan?.Cancel();
        _ = ScanInstalledAsync(GameFolders.mcFolderSelected);
    }

    private async Task ScanInstalledAsync(string? folder)
    {
        using var scan = new CancellationTokenSource();
        _installedScan = scan;
        try
        {
            var installed = await Task.Run(
                () => DownloadVersionList.GetInstalledVersionNames(folder, scan.Token),
                scan.Token);
            if (scan.IsCancellationRequested
                || folder != GameFolders.mcFolderSelected
                || _installed.SetEquals(installed))
                return;
            _installed = installed;
            foreach (var item in _visibleItems)
                UpdateInstalledMark(item);
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "刷新版本已安装标记失败");
        }
        finally
        {
            if (ReferenceEquals(_installedScan, scan)) _installedScan = null;
        }
    }

    private void OnVersionListPreviewFinish(Loading.LoaderBase loader)
    {
        IsRebuildPending = true;
        Dispatcher.UIThread.Post(() => RebuildCore(true));
    }

    private void OnVersionListStateChanged(
        Loading.LoaderBase loader,
        LoadState newState,
        LoadState oldState)
    {
        RaiseStateChanged();
    }

    private void OnFolderListPreviewFinish(Loading.LoaderBase loader)
    {
        Dispatcher.UIThread.Post(RefreshInstalledMarks);
    }

    private void OnTimelineUpdated(McVersionTimeline _)
    {
        if (!_active)
            return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_active && HasVersions)
                RebuildCore(true);
        });
    }

    private void RaiseStateChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => StateChanged?.Invoke());
            return;
        }

        StateChanged?.Invoke();
    }
}