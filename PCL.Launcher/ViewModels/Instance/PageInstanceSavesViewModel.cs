using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Platform;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.ViewModel;
using PCL.Navigation;
using PCL.Views.Pages.Download;
using PCL.Views.Pages.Instance;

namespace PCL;

/// <summary>存档列表页的视图模型。</summary>
public partial class PageInstanceSavesViewModel : ViewModelBase
{
    private readonly SaveCollection _saves = [];
    private List<SaveEntry> _allSaves = [];
    private Task? _pendingLoad;
    private bool _reloadRequested;

    private FileSystemWatcher? _watcher;

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty] public partial bool ShowContent { get; set; }

    [ObservableProperty] public partial bool ShowNoWorld { get; set; } = true;

    [ObservableProperty] public partial bool IsLoading { get; set; }

    [ObservableProperty] public partial bool HasError { get; set; }

    [ObservableProperty] public partial bool IsSearching { get; set; }

    [ObservableProperty] public partial bool QuickPlayEnabled { get; set; }

    [ObservableProperty] public partial string? DeletingFolder { get; set; }

    public McInstance? Instance { get; private set; }

    public ObservableCollection<SaveEntry> Saves => _saves;

    public IReadOnlyList<SaveEntry> VisibleSaves => Saves;

    public string WorldPath =>
        Instance?.PathIndie is { Length: > 0 } path
            ? Path.Combine(path, "saves")
            : string.Empty;

    public SaveSortMethod SortMethod { get; private set; } = SaveSortMethod.FileName;

    public string SortText => Lang.Text("Instance.Saves.SortBy", GetSortName(SortMethod));

    public string ListTitle =>
        IsSearching
            ? Lang.Text("Instance.Saves.SearchResultTitle", Saves.Count)
            : Lang.Text("Instance.Saves.SaveListTitle", _allSaves.Count);

    /// <summary>由页面注入的文件拖放剪贴板写入器，避免 ViewModel 引用具体窗口。</summary>
    public Func<string, Task>? FileClipboardWriter { get; set; }

    public event Action? Updated;

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var entry in _allSaves)
            entry.RefreshInfo();
    }

    public void SetInstance(McInstance? instance)
    {
        Instance = instance;
        CheckQuickPlay();
    }

    public void CheckQuickPlay()
    {
        try
        {
            QuickPlayEnabled = Instance is not null
                && Equals(
                    new GameLaunch.LaunchArgument(Instance).HasArguments(
                        "--quickPlaySingleplayer"),
                    true);
        }
        catch (Exception ex)
        {
            QuickPlayEnabled = false;
            LauncherCommon.Log(
                ex,
                "检查存档快捷启动失败",
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Instance.Saves.Error.OperationFailed"));
        }
    }

    [RelayCommand]
    public Task LoadAsync()
    {
        if (_pendingLoad is { IsCompleted: false })
        {
            _reloadRequested = true;
            return _pendingLoad;
        }

        return _pendingLoad = ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        do
        {
            _reloadRequested = false;
            await LoadCurrentAsync();
        }
        while (_reloadRequested);
    }

    private async Task LoadCurrentAsync()
    {
        var path = WorldPath;
        var instance = Instance;
        if (string.IsNullOrEmpty(path))
        {
            _allSaves.Clear();
            IsLoading = false;
            ApplySearchAndSort();
            return;
        }

        IsLoading = true;
        Error = null;
        OnPropertyChanged(nameof(HasError));
        try
        {
            var loaded = await RunAsync(ct => Task.Run(
                () =>
                {
                    InstancePageHelper.EnsureDirectory(path);
                    var fallback = $"{LauncherPaths.ImageRoot}Icons/NoIcon.png";
                    var entries = new List<SaveEntry>();
                    foreach (var folder in new DirectoryInfo(path).EnumerateDirectories())
                        entries.Add(BuildEntry(folder, fallback));
                    return entries;
                },
                ct));
            if (loaded is null || _reloadRequested || !ReferenceEquals(instance, Instance))
                return;

            _allSaves = loaded;
            ApplySearchAndSort();
        }
        finally
        {
            if (!_reloadRequested)
            {
                IsLoading = false;
                HasError = !string.IsNullOrEmpty(Error);
                OnPropertyChanged(nameof(HasError));
                UpdateEmptyState();
            }
        }
    }

    [RelayCommand]
    public Task RetryAsync()
    {
        return LoadAsync();
    }

    public async Task SetSortMethodAsync(SaveSortMethod method)
    {
        SortMethod = method;
        OnPropertyChanged(nameof(SortText));
        if (method == SaveSortMethod.FileName)
            ApplySearchAndSort();
        else
            await LoadAsync();
    }

    public static string GetSortName(SaveSortMethod method)
    {
        return Lang.Text(
            method switch
            {
                SaveSortMethod.CreateTime => "Instance.Saves.SortCreateTime",
                SaveSortMethod.ModifyTime => "Instance.Saves.SortModifyTime",
                _ => "Instance.Saves.SortFileName"
            });
    }

    public IReadOnlyList<string> GetSortNames()
    {
        return
        [
            GetSortName(SaveSortMethod.FileName),
            GetSortName(SaveSortMethod.CreateTime),
            GetSortName(SaveSortMethod.ModifyTime)
        ];
    }

    public void ApplySearchAndSort()
    {
        var keyword = SearchText.Trim();
        IsSearching = keyword.Length > 0;
        List<SaveEntry> filtered;
        if (IsSearching)
            filtered =
            [
                .. SearchService
                    .Search(
                        [
                            .. _allSaves.Select(entry =>
                                new SearchService.SearchEntry<SaveEntry>
                                {
                                    item = entry,
                                    searchSource = [new SearchService.SearchSource(entry.Title)]
                                })
                        ],
                        keyword,
                        SearchService.MaxLocalSearchDepth,
                        0.35d)
                    .Select(result => result.item)
                    .OfType<SaveEntry>()
            ];
        else
            filtered = [.. _allSaves];

        filtered.Sort(CompareEntries);

        _saves.Replace(filtered);

        OnPropertyChanged(nameof(ListTitle));
        UpdateEmptyState();
        Updated?.Invoke();
    }

    private int CompareEntries(SaveEntry left, SaveEntry right)
    {
        return SortMethod switch
        {
            SaveSortMethod.CreateTime => right.CreationTime.CompareTo(left.CreationTime),
            SaveSortMethod.ModifyTime => right.WriteTime.CompareTo(left.WriteTime),
            _ => string.Compare(
                left.Title,
                right.Title,
                StringComparison.OrdinalIgnoreCase)
        };
    }

    private void UpdateEmptyState()
    {
        ShowNoWorld = _allSaves.Count == 0;
        ShowContent = _allSaves.Count != 0;
    }

    private static SaveEntry BuildEntry(DirectoryInfo folder, string fallback)
    {
        var icon = Path.Combine(folder.FullName, "icon.png");
        return new SaveEntry(
            folder.FullName,
            folder.Name,
            SafeCreationTime(folder),
            SafeWriteTime(folder),
            File.Exists(icon) ? icon : fallback);
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (string.IsNullOrEmpty(WorldPath))
            return;
        InstancePageHelper.EnsureDirectory(WorldPath);
        Basics.OpenPath(WorldPath);
    }

    [RelayCommand]
    private static void OpenSaveFolder(string? folder)
    {
        if (!string.IsNullOrEmpty(folder))
            Basics.OpenPath(folder);
    }

    [RelayCommand]
    private static void OpenDetails(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return;
        PageInstanceSavesLeft.CurrentSave = folder;
        PageRouter.Navigate(
            new PageRoute(
                PageIds.VersionSaves,
                SubPageIds.VersionSavesInfo,
                folder));
    }

    [RelayCommand]
    private void DownloadNew()
    {
        if (Instance is not null)
            PageRouter.Navigate(
                PageIds.Download,
                SubPageIds.DownloadWorld,
                new CompSearchContext(Instance.Info.VanillaName, Comp.CompLoaderType.Any));
        else
            PageRouter.Navigate(PageIds.Download, SubPageIds.DownloadWorld);
    }

    [RelayCommand]
    private void LaunchSave(string? folder)
    {
        if (string.IsNullOrEmpty(folder) || Instance is null)
            return;
        try
        {
            if (!GameLaunch.McLaunchStart(
                    new GameLaunch.McLaunchOptions
                    {
                        WorldName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)),
                        instance = Instance
                    }))
                return;
            PageRouter.Navigate(PageIds.Launch);
        }
        catch (Exception ex)
        {
            ReportError("Instance.Saves.Error.OperationFailed", ex);
        }
    }

    [RelayCommand]
    public async Task CopySaveAsync(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return;
        if (!Directory.Exists(folder))
        {
            HintService.Show(Hints.Info(Lang.Text("Instance.Saves.FolderNotFound")));
            return;
        }

        try
        {
            if (FileClipboardWriter is not null)
                await FileClipboardWriter(folder);
            HintService.Show(Hints.Info(Lang.Text("Instance.Saves.CopiedToClipboard")));
            HintService.Show(Hints.Info(Lang.Text("Instance.Saves.CopyPasteWarning")));
        }
        catch (Exception ex)
        {
            ReportError("Instance.Saves.CopyFailed", ex);
        }
    }

    [RelayCommand]
    private async Task DeleteSave(string? folder)
    {
        await DeleteSaveAsync(folder);
    }

    public async Task<bool> DeleteSaveAsync(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return false;

        var entry = Saves.FirstOrDefault(save => save.FolderPath == folder);
        try
        {
            DeletingFolder = folder;
            var saveName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));
            var canRecycle = ApplicationRuntime.Current.Platform.RecycleBin.IsSupported(folder);
            var result = await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Instance.Saves.Delete.ConfirmTitle"),
                    Content = Lang.Text(
                        canRecycle
                            ? "Instance.Saves.Delete.ConfirmMessage"
                            : "Instance.Saves.Delete.ConfirmPermanent",
                        saveName),
                    Buttons = DialogButtons.OkCancel,
                    IsWarn = true
                });
            if (!result.IsConfirmed)
                return false;

            if (entry is not null)
                entry.IsDeleting = true;

            var (outcome, error) = await Task.Run(() =>
            {
                var moved =
                    ApplicationRuntime.Current.Platform.RecycleBin.Move(folder, out var reason);
                return (moved, reason);
            });
            switch (outcome)
            {
                case RecycleBinOutcome.Moved:
                    HintService.Show(
                        Hints.Success(Lang.Text("Instance.Saves.DeletedToRecycleBin")));
                    break;

                case RecycleBinOutcome.Unsupported:
                    await Task.Run(() => Directory.Delete(folder, true));
                    HintService.Show(
                        Hints.Success(Lang.Text("Instance.Saves.DeletedPermanent", saveName)));
                    break;

                case RecycleBinOutcome.Failed:
                default:
                    throw new IOException(error ?? Lang.Text("Instance.Saves.DeleteFailed"));
            }

            await LoadAsync();
            return true;
        }
        catch (Exception ex)
        {
            ReportError("Instance.Saves.DeleteFailed", ex);
            await LoadAsync();
            return false;
        }
        finally
        {
            DeletingFolder = null;
        }
    }

    public async Task DiscussPasteAsync()
    {
        var clipboard = ApplicationRuntime.GetService<IClipboardService>();
        var paths = clipboard is null ? null : await clipboard.GetFileDropListAsync();
        await PastePathsAsync(paths);
    }

    /// <summary>粘贴指定的路径；可在加载器后台线程调用，剪贴板读取必须由页面在 UI 线程完成。</summary>
    public async Task<int> PastePathsAsync(IReadOnlyList<string>? paths)
    {
        if (string.IsNullOrEmpty(WorldPath))
            return 0;

        if (paths is null || paths.Count == 0)
        {
            HintService.Show(Hints.Warning(Lang.Text("Instance.Saves.Empty.Message")));
            return 0;
        }

        InstancePageHelper.EnsureDirectory(WorldPath);
        foreach (var path in paths)
        {
            if (!Directory.Exists(path)) continue;
            var folderName = new DirectoryInfo(path).Name;
            if (Directory.Exists(Path.Combine(WorldPath, folderName)))
                HintService.Show(
                    Hints.Info(Lang.Text("Instance.Saves.DuplicateFolder", folderName)));
        }

        var copied = await Files.PastePathsAsync(paths, WorldPath, false, true, true);
        if (copied == 0)
        {
            HintService.Show(Hints.Warning(Lang.Text("Instance.Saves.Empty.Message")));
            return 0;
        }

        HintService.Show(Hints.Success(Lang.Text("Instance.Saves.PastedCount", copied)));
        await LoadAsync();
        return copied;
    }

    [RelayCommand]
    public async Task PasteAsync()
    {
        try
        {
            await DiscussPasteAsync();
        }
        catch (Exception ex)
        {
            ReportError("Instance.Saves.CopyFailed", ex);
        }
    }

    /// <summary>启动对存档目录的监听；回调由页面负责调度到 UI 线程并做防抖。</summary>
    public void StartWatcher(Action onChanged)
    {
        StopWatcher();
        var path = WorldPath;
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            return;
        _watcher = new FileSystemWatcher
        {
            Path = path,
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.LastWrite
        };
        _watcher.Created += (_, _) => onChanged();
        _watcher.Deleted += (_, _) => onChanged();
        _watcher.Renamed += (_, _) => onChanged();
        _watcher.EnableRaisingEvents = true;
    }

    public void StopWatcher()
    {
        if (_watcher is null)
            return;
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    private static DateTime SafeCreationTime(DirectoryInfo folder)
    {
        try
        {
            return folder.CreationTime;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static DateTime SafeWriteTime(DirectoryInfo folder)
    {
        try
        {
            return folder.LastWriteTime;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static void ReportError(string titleKey, Exception ex)
    {
        LauncherCommon.Log(
            ex,
            Lang.Text(titleKey),
            LauncherLogLevel.Hint,
            userSummary: Lang.Text(titleKey));
        HintService.Show(Hints.Error(Lang.Text(titleKey)));
    }

    private sealed class SaveCollection : ObservableCollection<SaveEntry>
    {
        internal void Replace(List<SaveEntry> entries)
        {
            CheckReentrancy();
            Items.Clear();
            foreach (var entry in entries)
                Items.Add(entry);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(
                new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}

/// <summary>存档列表中的一条存档。</summary>
public partial class SaveEntry(
    string folderPath,
    string title,
    DateTime creationTime,
    DateTime writeTime,
    string logo)
    : ObservableObject
{
    public string FolderPath { get; } = folderPath;

    public string Title { get; } = title;

    internal DateTime CreationTime { get; } = creationTime;

    internal DateTime WriteTime { get; } = writeTime;

    public string Info =>
        IsDeleting
            ? Lang.Text("Instance.Saves.Deleting")
            : Lang.Text(
                "Instance.Saves.CreationTime",
                Lang.Date(CreationTime, "d"),
                Lang.Date(WriteTime, "d"));

    public string Logo { get; } = logo;

    [ObservableProperty] public partial bool IsDeleting { get; set; }

    partial void OnIsDeletingChanged(bool value)
    {
        RefreshInfo();
    }

    internal void RefreshInfo()
    {
        OnPropertyChanged(nameof(Info));
    }
}

/// <summary>存档列表的排序方式。</summary>
public enum SaveSortMethod
{
    FileName,
    CreateTime,
    ModifyTime
}