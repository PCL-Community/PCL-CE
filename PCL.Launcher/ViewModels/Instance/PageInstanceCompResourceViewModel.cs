using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Minecraft.ModParser;
using PCL.Core.Platform;
using PCL.Core.UI;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Core.ViewModel;
using PCL.Network;
using PCL.Network.Loaders;
using PCL.Views.Pages.Instance;
using PCL.Views.Shell;

namespace PCL;

/// <summary>实例资源管理页（模组、资源包、光影、结构文件）的视图模型。</summary>
public partial class PageInstanceCompResourceViewModel : ViewModelBase
{
    public enum SortMethod
    {
        FileName,
        CompName,
        TagNums,
        CreateTime,
        ModFileSize
    }

    private readonly Dictionary<string, (DateTime CreationTime, long Length)> _fileInfoCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly LocalCompSelectionState _selection = new();

    private int _filterAllCount;
    private int _filterDisabledCount;
    private int _filterDuplicateCount;
    private int _filterEnabledCount;
    private int _filterErrorCount;
    private int _filterUpdatableCount;
    private int _listRevision;
    private bool _reloadPending;
    private IReadOnlyList<LocalComp.LocalCompFile> _searchScope = [];

    internal bool RequiresReload =>
        _reloadPending || CompLocalUpdateRegistry.IsUpdating(RootFolderPath);

    [ObservableProperty] public partial bool IsChangingFiles { get; private set; }

    [ObservableProperty] public partial Comp.CompType CompType { get; set; } = Comp.CompType.Mod;

    [ObservableProperty] public partial string CurrentFolderPath { get; set; } = string.Empty;

    [ObservableProperty] public partial string RootFolderPath { get; set; } = string.Empty;

    [ObservableProperty] public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty] public partial int FilterIndex { get; set; }

    [ObservableProperty] public partial int SortIndex { get; set; } = 1;

    [ObservableProperty] public partial bool IsLoading { get; set; }

    [ObservableProperty] public partial bool HasError { get; set; }

    /// <summary>资源筛选按钮文本，随筛选计数与语言变化。</summary>
    public string FilterAllText =>
        string.IsNullOrWhiteSpace(SearchText)
            ? Lang.Text("Instance.Resource.Filter.AllWithCount", _filterAllCount)
            : Lang.Text("Instance.Resource.Filter.SearchResult");

    public string FilterEnabledText =>
        Lang.Text("Instance.Resource.Filter.EnabledWithCount", _filterEnabledCount);

    public string FilterDisabledText =>
        Lang.Text("Instance.Resource.Filter.DisabledWithCount", _filterDisabledCount);

    public string FilterUpdatableText =>
        Lang.Text("Instance.Resource.Filter.UpdatableWithCount", _filterUpdatableCount);

    public string FilterErrorText =>
        Lang.Text("Instance.Resource.Filter.ErrorWithCount", _filterErrorCount);

    public string FilterDuplicateText =>
        Lang.Text("Instance.Resource.Filter.DuplicateWithCount", _filterDuplicateCount);

    [ObservableProperty] public partial bool ShowFilterEnabled { get; set; }

    [ObservableProperty] public partial bool ShowFilterDisabled { get; set; }

    [ObservableProperty] public partial bool ShowFilterUpdatable { get; set; }

    [ObservableProperty] public partial bool ShowFilterError { get; set; }

    [ObservableProperty] public partial bool ShowFilterDuplicate { get; set; }

    public string SortText
    {
        get
        {
            var key = (SortMethod)SortIndex switch
            {
                SortMethod.CompName => "Instance.Resource.Sort.ResourceName",
                SortMethod.TagNums => "Instance.Resource.Sort.TagCount",
                SortMethod.CreateTime => "Instance.Resource.Sort.AddTime",
                SortMethod.ModFileSize => "Instance.Resource.Sort.FileSize",
                _ => "Instance.Resource.Sort.FileName"
            };
            return Lang.Text("Instance.Resource.Sort.Text", Lang.Text(key));
        }
    }

    /// <summary>多选状态文本，随选中数量与语言变化。</summary>
    public string SelectedText => Lang.Text("Instance.Resource.SelectedCount", _selection.Count);

    [ObservableProperty] public partial bool IsSelectionVisible { get; set; }

    [ObservableProperty] public partial bool CanEnableSelected { get; set; }

    [ObservableProperty] public partial bool CanDisableSelected { get; set; }

    [ObservableProperty] public partial bool CanUpdateSelected { get; set; }

    [ObservableProperty] public partial bool CanFavoriteAndShare { get; set; }

    [ObservableProperty] public partial bool ShowManageBack { get; set; }

    [ObservableProperty] public partial bool ShowManageDownload { get; set; } = true;

    [ObservableProperty] public partial bool ShowList { get; set; }

    [ObservableProperty] public partial bool ShowEmpty { get; set; }

    [ObservableProperty] public partial bool ShowSchematicEmpty { get; set; }

    /// <summary>空状态标题，随当前目录与语言变化。</summary>
    public string EmptyTitle =>
        Lang.Text(
            IsFolderView
                ? "Instance.Resource.EmptyFolder.Title"
                : "Instance.Resource.Empty.Title");

    /// <summary>空状态说明，随当前目录与语言变化。</summary>
    public string EmptyDescription =>
        Lang.Text(
            IsFolderView
                ? "Instance.Resource.EmptyFolder.Description"
                : "Instance.Resource.Empty.DescriptionWithDownload");

    [ObservableProperty] public partial bool ShowHintBack { get; set; }

    [ObservableProperty] public partial bool ShowHintDownload { get; set; } = true;

    public List<LocalComp.LocalCompFile> Entries { get; } = [];

    public List<LocalComp.LocalCompFile> VisibleEntries { get; } = [];

    public IReadOnlyCollection<string> SelectedPaths => _selection.Keys;

    public string CompNameKey =>
        CompType switch
        {
            Comp.CompType.ResourcePack => "Instance.Left.ResourcePacks",
            Comp.CompType.Shader => "Instance.Left.Shaders",
            Comp.CompType.Schematic => "Instance.Left.Schematics",
            _ => "Instance.Left.Mod"
        };

    public bool IsFolderView => !string.IsNullOrEmpty(CurrentFolderPath);

    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    public bool HasEntriesInCurrentFolder =>
        IsSearching ? VisibleEntries.Count > 0 : GetFolderEntries().Any();

    public event Action? ReloadRequested;

    public void Configure(Comp.CompType compType, string rootFolder)
    {
        CompType = compType;
        RootFolderPath = rootFolder;
        ShowManageDownload = compType != Comp.CompType.Schematic
            && (HiddenFeatureState.ForceShow
                || !Config.Preference.Hide.PageDownload);
        ShowHintDownload = compType != Comp.CompType.Schematic;
        UpdateFilterState();
        OnPropertyChanged(nameof(SortText));
    }

    public void SetCurrentFolder(string path)
    {
        if (!string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(RootFolderPath))
        {
            var relative = Path.GetRelativePath(RootFolderPath, path);
            if (relative is "." or ".."
                || relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || Path.IsPathRooted(relative))
                path = string.Empty;
        }

        CurrentFolderPath = path;
        ShowManageBack = IsFolderView;
    }

    /// <summary>开始新一轮加载前收起旧列表与空状态，避免旧内容在加载期间闪现。</summary>
    public void BeginLoading()
    {
        _reloadPending = false;
        ShowList = false;
        ShowEmpty = false;
        ShowSchematicEmpty = false;
    }

    /// <summary>显示资源列表，隐藏两种空状态。</summary>
    public void ShowListPanel()
    {
        ShowList = true;
        ShowEmpty = false;
        ShowSchematicEmpty = false;
    }

    /// <summary>显示“尚未安装资源”空状态。</summary>
    public void ShowEmptyPanel()
    {
        ShowList = false;
        ShowEmpty = true;
        ShowSchematicEmpty = false;
    }

    /// <summary>显示原理图目录不可用空状态。</summary>
    public void ShowSchematicEmptyPanel()
    {
        ShowList = false;
        ShowEmpty = false;
        ShowSchematicEmpty = true;
    }

    public void ApplyEmptyState()
    {
        ShowEmptyPanel();
        var inSubFolder = !string.IsNullOrEmpty(CurrentFolderPath);
        ShowHintBack = inSubFolder;
        ShowManageBack = inSubFolder;
        ShowHintDownload = CompType != Comp.CompType.Schematic;
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
    }

    public void ApplySchematicEmptyState()
    {
        ShowSchematicEmptyPanel();
    }

    partial void OnFilterIndexChanged(int value)
    {
        RebuildVisibleEntries();
    }

    partial void OnSortIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SortText));
        RebuildVisibleEntries();
    }

    public void ApplyFilter(int index)
    {
        FilterIndex = index;
    }

    public void ApplySort(int index)
    {
        SortIndex = index;
    }

    public void SetSearch(string text)
    {
        SearchText = text;
    }

    /// <summary>重置搜索、筛选、选择与滚动相关状态；用于重新进入页面或强制刷新。</summary>
    public void ResetListViewState()
    {
        _listRevision++;
        SearchText = string.Empty;
        FilterIndex = 0;
        _selection.Clear();
        _searchScope = [];
        OnPropertyChanged(nameof(SortText));
        UpdateSelectionState();
    }

    public void SetEntries(IEnumerable<LocalComp.LocalCompFile> entries)
    {
        Entries.Clear();
        Entries.AddRange(entries);
        _fileInfoCache.Clear();
        RebuildVisibleEntries();
    }

    public void RebuildVisibleEntries()
    {
        var scope = FilterBySearch(GetListSource());
        _searchScope = scope;
        var duplicates = FindDuplicates(scope);
        var filtered = FilterIndex == 5
            ? scope.Where(duplicates.Contains).ToList()
            : scope.Where(MatchFilter).ToList();
        SortEntries(filtered);
        if (_selection.Count > 0)
        {
            var visiblePaths = filtered
                .Select(entry => entry.RawPath)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            _selection.RemoveWhere(path => !visiblePaths.Contains(path));
        }

        VisibleEntries.Clear();
        VisibleEntries.AddRange(filtered);
        UpdateFilterState(scope, duplicates);
        OnPropertyChanged(nameof(SortText));
        UpdateSelectionState();
    }

    public IReadOnlyList<LocalComp.LocalCompFile> GetListSource()
    {
        return IsSearching ? [.. Entries] : [.. GetFolderEntries()];
    }

    public IReadOnlyList<LocalComp.LocalCompFile> FilterBySearch(
        IReadOnlyList<LocalComp.LocalCompFile> entries)
    {
        var keyword = SearchText.Trim();
        if (keyword.Length == 0)
            return entries;

        var query = new List<SearchService.SearchEntry<LocalComp.LocalCompFile>>(entries.Count);
        foreach (var entry in entries)
        {
            var sources = new List<SearchService.SearchSource>
            {
                new(entry.Name ?? entry.FileName ?? string.Empty),
                new(entry.FileName ?? string.Empty)
            };
            if (!string.IsNullOrWhiteSpace(entry.Version))
                sources.Add(new SearchService.SearchSource(entry.Version, 0.2d));
            if (!string.IsNullOrWhiteSpace(entry.ModId))
                sources.Add(new SearchService.SearchSource(entry.ModId, 0.3d));
            if (!string.IsNullOrWhiteSpace(entry.Description))
                sources.Add(new SearchService.SearchSource(entry.Description, 0.4d));
            if (entry.JarTree is { NestedJars.Count: > 0 } jarTree)
                foreach (var nested in jarTree.Descendants())
                {
                    foreach (var nestedMod in nested.Mods)
                    {
                        if (!string.IsNullOrWhiteSpace(nestedMod.Name))
                            sources.Add(new SearchService.SearchSource(nestedMod.Name, 0.25d));
                        if (!string.IsNullOrWhiteSpace(nestedMod.Id))
                            sources.Add(new SearchService.SearchSource(nestedMod.Id, 0.25d));
                    }

                    if (nested.Artifact is { } artifact)
                        sources.Add(new SearchService.SearchSource(artifact.Name, 0.2d));
                }

            if (entry.Comp is not null)
            {
                if (!string.Equals(entry.Comp.RawName, entry.Name, StringComparison.Ordinal))
                    sources.Add(new SearchService.SearchSource(entry.Comp.RawName ?? string.Empty));
                if (!string.Equals(
                        entry.Comp.TranslatedName,
                        entry.Comp.RawName,
                        StringComparison.Ordinal))
                    sources.Add(
                        new SearchService.SearchSource(entry.Comp.TranslatedName ?? string.Empty));
                if (!string.Equals(
                        entry.Comp.Description,
                        entry.Description,
                        StringComparison.Ordinal))
                    sources.Add(
                        new SearchService.SearchSource(
                            entry.Comp.Description ?? string.Empty,
                            0.4d));
                if (entry.Comp.Tags is { Count: > 0 } tags)
                    sources.Add(
                        new SearchService.SearchSource(string.Join("", tags), 0.2d));
            }

            query.Add(
                new SearchService.SearchEntry<LocalComp.LocalCompFile>
                {
                    item = entry,
                    searchSource = sources
                });
        }

        return
        [
            .. SearchService
                .Search(query, keyword, SearchService.MaxLocalSearchDepth, 0.35d)
                .Select(result => result.item)
                .OfType<LocalComp.LocalCompFile>()
        ];
    }

    private IEnumerable<LocalComp.LocalCompFile> GetFolderEntries()
    {
        if (string.IsNullOrEmpty(RootFolderPath))
            return [];
        var folder = string.IsNullOrEmpty(CurrentFolderPath)
            ? Path.GetFullPath(RootFolderPath.TrimEnd(Path.DirectorySeparatorChar))
            : CurrentFolderPath;
        return Entries.Where(entry =>
        {
            var path = Path.GetFullPath(LocalCompFileOperations.GetEntryPath(entry));
            return Path
                .GetDirectoryName(Path.TrimEndingDirectorySeparator(path.AsSpan()))
                .Equals(folder.AsSpan(), StringComparison.OrdinalIgnoreCase);
        });
    }

    private bool MatchFilter(LocalComp.LocalCompFile entry)
    {
        return FilterIndex switch
        {
            1 => entry.State == LocalComp.LocalCompFile.LocalFileStatus.Fine,
            2 => entry.State == LocalComp.LocalCompFile.LocalFileStatus.Disabled,
            3 => entry.CanUpdate,
            4 => entry.State == LocalComp.LocalCompFile.LocalFileStatus.Unavailable,
            _ => true
        };
    }

    private static HashSet<LocalComp.LocalCompFile> FindDuplicates(
        IReadOnlyList<LocalComp.LocalCompFile> scope)
    {
        var firstById =
            new Dictionary<string, LocalComp.LocalCompFile>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new HashSet<LocalComp.LocalCompFile>(ReferenceEqualityComparer.Instance);
        foreach (var entry in scope)
        {
            if (entry.Comp is not { } project)
                continue;
            if (firstById.TryAdd(project.Id, entry))
                continue;

            var first = firstById[project.Id];
            if (ReferenceEquals(first, entry))
                continue;

            duplicates.Add(first);
            duplicates.Add(entry);
        }

        return duplicates;
    }

    private void SortEntries(List<LocalComp.LocalCompFile> list)
    {
        list.Sort((a, b) =>
        {
            if (a.IsFolder != b.IsFolder)
                return a.IsFolder ? -1 : 1;

            var nameCompare = string.Compare(
                a.Name ?? a.FileName,
                b.Name ?? b.FileName,
                StringComparison.OrdinalIgnoreCase);
            switch ((SortMethod)SortIndex)
            {
                case SortMethod.FileName:
                {
                    return string.Compare(
                        a.FileName,
                        b.FileName,
                        StringComparison.OrdinalIgnoreCase);
                }

                case SortMethod.TagNums:
                {
                    return a.IsFolder && b.IsFolder
                        ? nameCompare
                        : b.Tags.Count.CompareTo(a.Tags.Count);
                }

                case SortMethod.CreateTime:
                {
                    var aTime = GetFileInfo(a).CreationTime;
                    var bTime = GetFileInfo(b).CreationTime;
                    return aTime == bTime ? nameCompare : bTime.CompareTo(aTime);
                }

                case SortMethod.ModFileSize:
                {
                    if (a.IsFolder && b.IsFolder)
                        return nameCompare;

                    var aSize = GetFileInfo(a).Length;
                    var bSize = GetFileInfo(b).Length;
                    return aSize == bSize ? nameCompare : bSize.CompareTo(aSize);
                }

                case SortMethod.CompName:
                default:
                    return nameCompare;
            }
        });
    }

    private void UpdateFilterState(
        IReadOnlyList<LocalComp.LocalCompFile>? source = null,
        HashSet<LocalComp.LocalCompFile>? duplicates = null)
    {
        var scope = source ?? _searchScope;
        if (scope.Count == 0 && source is null)
            scope = [.. GetFolderEntries()];

        duplicates ??= FindDuplicates(scope);
        var all = scope.Count;
        var enabled = 0;
        var disabled = 0;
        var updatable = 0;
        var error = 0;
        var duplicate = 0;
        foreach (var entry in scope)
        {
            switch (entry.State)
            {
                case LocalComp.LocalCompFile.LocalFileStatus.Fine:
                    enabled++;
                    break;
                case LocalComp.LocalCompFile.LocalFileStatus.Disabled:
                    disabled++;
                    break;
                case LocalComp.LocalCompFile.LocalFileStatus.Unavailable:
                    error++;
                    break;
            }

            if (entry.CanUpdate)
                updatable++;
            if (duplicates.Contains(entry))
                duplicate++;
        }

        _filterAllCount = all;
        _filterEnabledCount = enabled;
        _filterDisabledCount = disabled;
        _filterUpdatableCount = updatable;
        _filterErrorCount = error;
        _filterDuplicateCount = duplicate;
        OnPropertyChanged(nameof(FilterAllText));
        OnPropertyChanged(nameof(FilterEnabledText));
        OnPropertyChanged(nameof(FilterDisabledText));
        OnPropertyChanged(nameof(FilterUpdatableText));
        OnPropertyChanged(nameof(FilterErrorText));
        OnPropertyChanged(nameof(FilterDuplicateText));
        ShowFilterEnabled = FilterIndex == 1 || (enabled > 0 && enabled < all);
        ShowFilterDisabled = FilterIndex == 2 || disabled > 0;
        ShowFilterUpdatable = FilterIndex == 3 || updatable > 0;
        ShowFilterError = FilterIndex == 4 || error > 0;
        ShowFilterDuplicate = FilterIndex == 5 || duplicate > 0;
    }

    public static IReadOnlyList<string> GetSortNames()
    {
        return
        [
            Lang.Text("Instance.Resource.Sort.FileName"),
            Lang.Text("Instance.Resource.Sort.ResourceName"),
            Lang.Text("Instance.Resource.Sort.TagCount"),
            Lang.Text("Instance.Resource.Sort.AddTime"),
            Lang.Text("Instance.Resource.Sort.FileSize")
        ];
    }

    public void SetSelected(LocalComp.LocalCompFile entry, bool selected)
    {
        if (selected)
            _selection.Add(entry.RawPath);
        else
            _selection.Remove(entry.RawPath);
        UpdateSelectionState();
    }

    public bool IsSelected(LocalComp.LocalCompFile entry)
    {
        return _selection.Contains(entry.RawPath);
    }

    public void InvalidateList()
    {
        _listRevision++;
        ClearSelection();
    }

    public void ClearSelection()
    {
        _selection.Clear();
        UpdateSelectionState();
    }

    [RelayCommand]
    public void ToggleSelectAll()
    {
        SetAllSelected(null);
    }

    public void SetAllSelected(bool? select)
    {
        if (VisibleEntries.Count == 0)
            return;
        var target = select ?? !VisibleEntries.All(IsSelected);
        foreach (var entry in VisibleEntries)
            if (target)
                _selection.Add(entry.RawPath);
            else
                _selection.Remove(entry.RawPath);
        UpdateSelectionState();
    }

    private bool IsFolderUpdating()
    {
        if (!CompLocalUpdateRegistry.IsUpdating(RootFolderPath)) return false;
        HintService.Show(Hints.Info(Lang.Text("Instance.Resource.Update.WaitingForUpdate")));
        return true;
    }

    public async Task SetSelectedEnabledAsync(bool enabled)
    {
        if (IsChangingFiles || IsFolderUpdating()) return;
        var targets = Entries
            .Where(entry => !entry.IsFolder && _selection.Contains(entry.RawPath))
            .Where(entry => enabled
                ? entry.State == LocalComp.LocalCompFile.LocalFileStatus.Disabled
                : entry.State == LocalComp.LocalCompFile.LocalFileStatus.Fine)
            .ToList();
        if (targets.Count == 0)
            return;
        var revision = _listRevision;
        var folder = RootFolderPath;
        IsChangingFiles = true;
        try
        {
            _reloadPending = true;
            await CompLocalUpdateRegistry.RunBatchAsync(
                folder,
                () =>
                {
                    foreach (var entry in targets)
                        ToggleFile(entry, folder);
                });
            if (revision != _listRevision || folder != RootFolderPath) return;
            _selection.Clear();
            ReloadRequested?.Invoke();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }
        finally
        {
            IsChangingFiles = false;
        }
    }

    [RelayCommand]
    public void ToggleEntry(LocalComp.LocalCompFile entry)
    {
        ToggleEntry(entry, true);
    }

    public void ToggleEntry(LocalComp.LocalCompFile entry, bool requestReload)
    {
        if (IsChangingFiles || IsFolderUpdating()) return;
        var toggled = ToggleFile(entry, RootFolderPath);
        if (!requestReload)
            return;
        if (toggled
            && entry.State is LocalComp.LocalCompFile.LocalFileStatus.Fine
                or LocalComp.LocalCompFile.LocalFileStatus.Disabled)
            _selection.Remove(entry.RawPath);
        ReloadRequested?.Invoke();
    }

    private static bool ToggleFile(LocalComp.LocalCompFile entry, string folder)
    {
        try
        {
            var path = entry.path;
            switch (entry.State)
            {
                case LocalComp.LocalCompFile.LocalFileStatus.Fine:
                {
                    var disabledPath = File.Exists($"{path}.old")
                        ? $"{path}.old"
                        : $"{path}.disabled";
                    return TryMoveWithConflict(path, disabledPath, folder);
                }

                case LocalComp.LocalCompFile.LocalFileStatus.Disabled:
                {
                    var enabledPath = path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                        ? path[..^".disabled".Length]
                        : path[..^".old".Length];
                    return TryMoveWithConflict(path, enabledPath, folder);
                }

                case LocalComp.LocalCompFile.LocalFileStatus.Unavailable:
                    return false;

                default:
                    throw new ArgumentOutOfRangeException();
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }

        return false;
    }

    /// <summary>移动资源文件；若目标已存在则按 WPF 规则处理同名文件冲突。</summary>
    private static bool TryMoveWithConflict(string source, string target, string folder)
    {
        if (!PathExists(target))
        {
            MoveWithRegistry(source, target, folder);
            return true;
        }

        if (!PathExists(source))
            return true;

        if (File.Exists(source)
            && File.Exists(target)
            && !string.Equals(
                Files.GetFileMd5(source),
                Files.GetFileMd5(target),
                StringComparison.OrdinalIgnoreCase))
        {
            DialogService.Instance.ShowNotification(
                new TextDialogRequest
                {
                    Title = Lang.Text("Instance.Resource.Ed.FileConflict"),
                    Content =
                        Lang.Text("Instance.Resource.Ed.FileConflict.Message", target, source),
                    Buttons = DialogButtons.Ok
                });
            return false;
        }

        if (Directory.Exists(target))
            Directories.DeleteDirectory(target);
        else
            File.Delete(target);
        MoveWithRegistry(source, target, folder);
        return true;
    }

    private static bool PathExists(string path)
    {
        return File.Exists(path) || Directory.Exists(path);
    }

    private static void MoveWithRegistry(string source, string target, string root)
    {
        var folder = Path.GetDirectoryName(source) ?? root;
        CompLocalUpdateRegistry.Begin(folder);
        try
        {
            if (Directory.Exists(source))
                Directory.Move(source, target);
            else
                File.Move(source, target);
        }
        finally
        {
            CompLocalUpdateRegistry.End(folder);
        }
    }

    internal List<LocalComp.LocalCompFile> GetSelectedEntries()
    {
        return _selection.GetSelectedEntries(Entries, static entry => entry.RawPath);
    }

    [RelayCommand]
    public async Task DeleteSelectedAsync()
    {
        var targets = Entries.Where(entry => _selection.Contains(entry.RawPath)).ToList();
        if (targets.Count > 0)
            await DeleteEntriesAsync(targets);
    }

    public async Task DeleteEntriesAsync(
        IReadOnlyList<LocalComp.LocalCompFile> targets,
        bool permanentDelete = false)
    {
        if (IsChangingFiles || targets.Count == 0 || IsFolderUpdating()) return;
        var folder = RootFolderPath;
        var revision = _listRevision;
        IsChangingFiles = true;
        try
        {
            var entries = targets.ToArray();
            var paths = entries.Select(LocalCompFileOperations.GetEntryPath).ToArray();
            var canRecycle = !permanentDelete
                && await Task.Run(() =>
                    ApplicationRuntime.Current.Platform.RecycleBin.AreSupported(paths));
            if (revision != _listRevision || folder != RootFolderPath) return;
            var description = entries.Length == 1
                ? GetEntryDisplayName(entries[0])
                : entries.Length.ToString();
            var content = Lang.Text(
                "Event.Safety.ConfirmMessage",
                $"{Lang.Text("Common.Action.Delete")} {description}");
            if (!canRecycle)
                content += Environment.NewLine
                    + Lang.Text("Select.Instance.Delete.RecycleBinUnavailable");
            var dialog = await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Common.Dialog.Warning"),
                    Content = content,
                    Buttons = DialogButtons.OkCancel,
                    IsWarn = true
                });
            if (!dialog.IsConfirmed
                || revision != _listRevision
                || folder != RootFolderPath
                || IsFolderUpdating())
                return;

            var failureMessage = Lang.Text("Instance.Resource.Delete.Failed");
            var moved = 0;
            var permanent = 0;
            _reloadPending = true;
            await CompLocalUpdateRegistry.RunBatchAsync(
                folder,
                () =>
                {
                    foreach (var entry in entries)
                        try
                        {
                            if (DeleteEntryCore(entry, permanentDelete, canRecycle, failureMessage))
                                moved++;
                            else
                                permanent++;
                        }
                        catch (Exception ex)
                        {
                            LauncherCommon.Log(
                                ex,
                                $"删除资源失败：{entry.path}",
                                LauncherLogLevel.Feedback);
                        }
                });

            ShowDeleteResult(entries, moved, permanent);
            if (revision != _listRevision || folder != RootFolderPath) return;
            _selection.Clear();
            ReloadRequested?.Invoke();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }
        finally
        {
            IsChangingFiles = false;
        }
    }

    public Task DeleteEntryAsync(
        LocalComp.LocalCompFile entry,
        bool permanentDelete = false)
    {
        return DeleteEntriesAsync([entry], permanentDelete);
    }

    private static bool DeleteEntryCore(
        LocalComp.LocalCompFile entry,
        bool permanentDelete,
        bool requireRecycle,
        string failureMessage)
    {
        var targetPath = LocalCompFileOperations.GetEntryPath(entry);
        var folder = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(folder))
            CompLocalUpdateRegistry.Begin(folder);
        try
        {
            var isDirectory = entry.IsFolder || Directory.Exists(targetPath);
            if (!permanentDelete)
            {
                var recycleBin = ApplicationRuntime.Current.Platform.RecycleBin;
                string? error = null;
                var outcome = requireRecycle || recycleBin.IsSupported(targetPath)
                    ? recycleBin.Move(targetPath, out error)
                    : RecycleBinOutcome.Unsupported;
                if (outcome == RecycleBinOutcome.Moved)
                    return true;
                if (requireRecycle || outcome != RecycleBinOutcome.Unsupported)
                    throw new IOException(error ?? failureMessage);
            }

            if (isDirectory)
                Directories.DeleteDirectory(targetPath);
            else
                File.Delete(targetPath);
            return false;
        }
        finally
        {
            if (!string.IsNullOrEmpty(folder))
                CompLocalUpdateRegistry.End(folder);
        }
    }

    private static string GetEntryDisplayName(LocalComp.LocalCompFile entry)
    {
        return string.IsNullOrWhiteSpace(entry.FileName)
            ? entry.Name ?? string.Empty
            : entry.FileName;
    }

    private static void ShowDeleteResult(
        IReadOnlyList<LocalComp.LocalCompFile> targets,
        int moved,
        int permanent)
    {
        if (moved > 0)
            HintService.Show(
                Hints.Success(
                    targets.Count == 1
                        ? Lang.Text(
                            "Instance.Resource.Delete.RecycleSingle",
                            GetEntryDisplayName(targets[0]))
                        : Lang.Text("Instance.Resource.Delete.RecycleMultiple", moved)));
        if (permanent > 0)
            HintService.Show(
                Hints.Success(
                    targets.Count == 1
                        ? Lang.Text(
                            "Instance.Resource.Delete.PermanentSingle",
                            GetEntryDisplayName(targets[0]))
                        : Lang.Text("Instance.Resource.Delete.PermanentMultiple", permanent)));
    }

    [RelayCommand]
    public Task UpdateSelectedAsync()
    {
        var targets = Entries
            .Where(entry => _selection.Contains(entry.RawPath)
                && entry is { CanUpdate: true, UpdateFile: not null })
            .ToList();
        return UpdateEntriesAsync(targets);
    }

    public async Task UpdateEntriesAsync(IReadOnlyList<LocalComp.LocalCompFile> entries)
    {
        if (IsChangingFiles || IsFolderUpdating()) return;
        var revision = _listRevision;
        var root = RootFolderPath;
        var targets = entries
            .Where(entry => entry is { CanUpdate: true, UpdateFile: not null })
            .ToList();
        if (targets.Count == 0)
            return;

        var registeredFolders = targets
            .Select(entry => Path.GetDirectoryName(entry.path) ?? RootFolderPath)
            .Append(root)
            .Where(folder => !string.IsNullOrEmpty(folder))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var folder in registeredFolders)
            CompLocalUpdateRegistry.Begin(folder);
        var released = false;

        try
        {
            if (CompType == Comp.CompType.Mod
                && (!States.Hint.UpdateMod || targets.Count >= 15))
            {
                var warn = await DialogService.Instance.ShowAsync(
                    new TextDialogRequest
                    {
                        Title = Lang.Text("Instance.Resource.Update.Warning.Title"),
                        Content = Lang.Text("Instance.Resource.Update.Warning.Message"),
                        Buttons = DialogButtons.Create(
                            "Instance.Resource.Update.Warning.Confirm",
                            "Common.Action.Cancel"),
                        IsWarn = true
                    });
                if (!warn.IsConfirmed || revision != _listRevision || root != RootFolderPath)
                {
                    Release();
                    return;
                }

                States.Hint.UpdateMod = true;
            }

            var downloads = new List<DownloadFile>();
            var replacements =
                new List<(LocalComp.LocalCompFile Entry, string DownloadPath, string TargetPath)>();
            foreach (var entry in targets)
            {
                var updateFile = entry.UpdateFile!;
                if (!updateFile.Available)
                    continue;
                var fileName = Path.GetFileName(updateFile.FileName);
                if (string.IsNullOrWhiteSpace(fileName)
                    || !string.Equals(fileName, updateFile.FileName, StringComparison.Ordinal))
                    continue;

                var folder = Path.GetFullPath(
                    Path.GetDirectoryName(entry.path) ?? RootFolderPath);
                var suffix = entry.path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                    ? ".disabled"
                    : entry.path.EndsWith(".old", StringComparison.OrdinalIgnoreCase)
                        ? ".old"
                        : string.Empty;
                var targetPath = Path.GetFullPath(Path.Combine(folder, fileName + suffix));
                if (!targetPath.StartsWith(
                        folder + Path.DirectorySeparatorChar,
                        StringComparison.Ordinal))
                    continue;

                var downloadPath = Path.Combine(
                    LauncherPaths.Temp,
                    "DownloadedComp",
                    Guid.NewGuid().ToString("N"));
                var checker = string.IsNullOrEmpty(updateFile.Hash)
                    ? new FileChecker(1024L)
                    : new FileChecker(hash: updateFile.Hash);
                downloads.Add(new DownloadFile(updateFile.DownloadUrls, downloadPath, checker));
                replacements.Add((entry, downloadPath, targetPath));
            }

            if (downloads.Count == 0)
            {
                HintService.Show(
                    Hints.Error(Lang.Text("Instance.Resource.Update.Failed", string.Empty)));
                Release();
                return;
            }

            var batch = new LocalCompFileOperations.ReplacementBatch(replacements);
            var finishing = false;
            var instanceName = PageInstanceLeft.ResolveInstance()?.Name ?? string.Empty;
            var loader = new Loading.LoaderCombo<string>(
                Lang.Text("Instance.Resource.Update.Task.Title", instanceName),
                [
                    new LoaderDownload(
                        Lang.Text("Instance.Resource.Update.Task.DownloadFiles"),
                        downloads)
                    {
                        ProgressWeight = targets.Count * 1.5d
                    },
                    new Loading.LoaderTask<string, int>(
                        Lang.Text("Instance.Resource.Update.Task.ReplaceFiles"),
                        task => batch.Apply(task.AbortedToken))
                ])
            {
                OnStateChanged = async changed =>
                {
                    var state = changed.State;
                    if (released || finishing || state is LoadState.Waiting or LoadState.Loading)
                        return;
                    finishing = true;
                    if (state is LoadState.Failed or LoadState.Aborted)
                        await batch.DiscardAsync();
                    var replaced = batch.ReplacedCount;
                    if (batch.RollbackError is not null)
                        state = LoadState.Failed;
                    else if (state == LoadState.Aborted && replaced > 0)
                        state = LoadState.Finished;
                    switch (state)
                    {
                        case LoadState.Finished:
                            HintService.Show(
                                Hints.Success(
                                    Lang.Text(
                                        "Instance.Resource.Update.SuccessMultiple",
                                        replaced)));
                            break;

                        case LoadState.Failed:
                            HintService.Show(
                                Hints.Error(
                                    Lang.Text(
                                        "Instance.Resource.Update.Failed",
                                        batch.RollbackError
                                        ?? changed.Error?.Message ?? string.Empty)));
                            break;

                        case LoadState.Aborted:
                            HintService.Show(
                                Hints.Info(Lang.Text("Instance.Resource.Update.Aborted")));
                            break;

                        default:
                            throw new ArgumentOutOfRangeException();
                    }

                    Release();
                    if (revision == _listRevision && root == RootFolderPath)
                    {
                        _selection.Clear();
                        ReloadRequested?.Invoke();
                    }
                }
            };
            _reloadPending = true;
            loader.Start();
            Loading.LoaderTaskbarAdd(loader);
            LoadingUi.Current?.RefreshDownloadButton();
        }
        catch (Exception ex)
        {
            Release();
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }

        return;

        void Release()
        {
            if (released)
                return;
            released = true;
            foreach (var folder in registeredFolders)
                CompLocalUpdateRegistry.End(folder);
        }
    }

    public static void ShowUpdateLog(LocalComp.LocalCompFile entry)
    {
        try
        {
            if (entry.Comp is not null)
            {
                var isNumeric = long.TryParse(entry.Comp.Id, out _);
                var url = isNumeric
                    ? entry.ChangelogUrls.FirstOrDefault(item => item.Contains(
                        "curseforge.com",
                        StringComparison.OrdinalIgnoreCase))
                    : entry.ChangelogUrls.FirstOrDefault(item => item.Contains(
                        "modrinth.com",
                        StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(url))
                {
                    Basics.OpenPath(url);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "打开更新日志失败", LauncherLogLevel.Developer);
        }

        HintService.Show(Hints.Info(Lang.Text("Instance.Resource.Item.OpenChangelogFailed")));
    }

    public Comp.CompProject? GetFavoriteProject()
    {
        return LocalCompFileOperations
            .GetSelectedProjects(
                Entries,
                _selection.Keys,
                entry => entry.RawPath)
            .FirstOrDefault();
    }

    public List<Comp.CompProject> GetFavoriteProjects()
    {
        return LocalCompFileOperations.GetSelectedProjects(
            Entries,
            _selection.Keys,
            entry => entry.RawPath);
    }

    public string GetShareCode()
    {
        var ids = Entries
            .Where(entry => _selection.Contains(entry.RawPath) && entry.Comp is not null)
            .Select(entry => entry.Comp!.Id)
            .ToHashSet();
        return Comp.CompFavorites.GetShareCode(ids);
    }

    public IReadOnlyList<string> GetShareIds()
    {
        return LocalCompFileOperations.GetSelectedShareIds(
            Entries,
            _selection.Keys,
            entry => entry.RawPath);
    }

    public static IReadOnlyList<string> BuildInfoLines(LocalComp.LocalCompFile entry)
    {
        var lines = new List<string>();
        if (entry.IsFolder)
        {
            lines.Add(Lang.Text("Instance.Resource.Item.Info.Path", entry.ActualPath));
            return lines;
        }

        if (!string.IsNullOrWhiteSpace(entry.Authors))
            lines.Add(Lang.Text("Instance.Resource.Item.Info.Author", entry.Authors));
        if (entry.DetectedLoaders.Count > 0)
            lines.Add(
                Lang.Text(
                    "Instance.Resource.Item.Info.Loader",
                    string.Join(
                        " / ",
                        entry.DetectedLoaders.Select(LocalModParser.ToDisplayName))));
        lines.Add(
            Lang.Text(
                "Instance.Resource.Item.Info.File",
                entry.FileName,
                InstancePageHelper.FormatSize(LocalCompFileOperations.GetSafeSize(entry))));
        if (!string.IsNullOrWhiteSpace(entry.Version))
            lines.Add(Lang.Text("Instance.Resource.Item.Info.Version", entry.Version));
        if (!string.IsNullOrWhiteSpace(entry.Description))
            lines.Add(entry.Description);

        var rootModIds = entry
            .Mods.Select(static m => m.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (rootModIds.Count > 1)
            lines.Add(
                Lang.Text("Instance.Resource.Item.Info.ModId", string.Join(", ", rootModIds)));
        else if (!string.IsNullOrWhiteSpace(entry.ModId))
            lines.Add(Lang.Text("Instance.Resource.Item.Info.ModId", entry.ModId));

        var dependencies = entry
            .Dependencies
            .Where(pair => !DependencyIds.IsPlatform(pair.Key))
            .ToList();
        if (dependencies.Count > 0)
        {
            lines.Add(Lang.Text("Instance.Resource.Item.Info.Dependency"));
            lines.AddRange(
                dependencies.Select(dependency => $" - {(dependency.Value is null
                    ? dependency.Key
                    : Lang.Text(
                        "Instance.Resource.Item.Info.DependencyVersion",
                        dependency.Key,
                        dependency.Value))}"));
        }

        if (entry.JarTree is { NestedJars.Count: > 0 } jarTree)
        {
            const int maxDisplayNested = 40;
            lines.Add(
                Lang.Text("Instance.Resource.Item.Info.EmbeddedJars", jarTree.DescendantCount));

            foreach (var nested in jarTree.Descendants().Take(maxDisplayNested))
                lines.Add(FormatNestedJarLine(nested));

            if (jarTree.DescendantCount > maxDisplayNested)
                lines.Add(
                    $" {Lang.Text("Instance.Resource.Item.Info.EmbeddedJarsMore", jarTree.DescendantCount - maxDisplayNested)}");
        }

        if (entry.JarProblems.Count > 0)
            lines.Add(Lang.Text("Instance.Resource.Item.Info.Problems", entry.JarProblems.Count));

        if (lines.Count == 0)
            lines.Add(entry.Name);
        return lines;
    }

    private static string FormatNestedJarLine(JarNode nested)
    {
        var indent = new string(' ', Math.Max(0, nested.Depth - 1) * 2);
        string label;
        if (nested.Mods.Count > 0)
            label = string.Join(
                ", ",
                nested.Mods.Select(static mod =>
                {
                    var title = string.IsNullOrWhiteSpace(mod.Name)
                        ? mod.Id
                        : $"{mod.Name} ({mod.Id})";
                    return string.IsNullOrWhiteSpace(mod.Version)
                        ? title
                        : $"{title} {mod.Version}";
                }));
        else if (nested.Artifact is { } artifact)
            label = artifact.ToString();
        else
            label = Path.GetFileName(nested.Path);

        var source = LocalModParser.FormatJarInJarSource(nested.Source);
        var suffix = string.IsNullOrEmpty(source) ? string.Empty : $" [{source}]";
        if (nested.Problems.Count > 0)
            suffix += $" [! {nested.Problems[0].Kind}]";

        return $" {indent}- {label}{suffix}";
    }

    [RelayCommand]
    public void EnterFolder(LocalComp.LocalCompFile entry)
    {
        if (!entry.IsFolder)
            return;
        SetCurrentFolder(entry.ActualPath);
        ReloadRequested?.Invoke();
    }

    [RelayCommand]
    public void GoBackToParentFolder()
    {
        if (string.IsNullOrEmpty(CurrentFolderPath))
            return;
        var parent = Directory.GetParent(CurrentFolderPath)?.FullName;
        SetCurrentFolder(parent ?? string.Empty);
        ReloadRequested?.Invoke();
    }

    public async Task InstallFilesAsync(IReadOnlyList<string> files)
    {
        if (files.Count == 0 || IsChangingFiles || IsFolderUpdating())
            return;

        if (files.Any(file => file.Contains("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase)))
        {
            HintService.Show(
                Hints.Error(Lang.Text("Instance.Resource.Install.RestoreFromRecycleBin")));
            return;
        }

        if (CompType == Comp.CompType.Mod)
        {
            var instance = PageInstanceLeft.ResolveInstance();
            if (instance is not { Modable: true })
            {
                HintService.Show(
                    Hints.Info(Lang.Text("Instance.Resource.Install.SelectModableInstance")));
                return;
            }
        }

        var targetFolder = string.IsNullOrEmpty(CurrentFolderPath)
            ? RootFolderPath
            : CurrentFolderPath;
        CompLocalUpdateRegistry.Begin(targetFolder);
        try
        {
            Directory.CreateDirectory(targetFolder);
            var installed = 0;
            foreach (var file in files)
            {
                if (CompType == Comp.CompType.Mod && !IsInstallableMod(file))
                    continue;

                var name = Path.GetFileName(file);
                if (CompType == Comp.CompType.Mod)
                {
                    name = name
                        .Replace(".disabled", "", StringComparison.OrdinalIgnoreCase)
                        .Replace(".old", "", StringComparison.OrdinalIgnoreCase);
                    if (!name.Contains('.'))
                        name += ".jar";
                }

                var target = Path.Combine(targetFolder, name);
                if (File.Exists(target))
                {
                    var overwrite = await DialogService.Instance.ShowAsync(
                        new TextDialogRequest
                        {
                            Title = Lang.Text("Instance.Resource.Install.OverwriteConfirm.Title"),
                            Content = Lang.Text(
                                "Instance.Resource.Install.OverwriteConfirm.Message",
                                name),
                            Buttons = DialogButtons.Create(
                                "Common.Action.Overwrite",
                                "Common.Action.Cancel")
                        });
                    if (!overwrite.IsConfirmed)
                        continue;
                }

                await Task.Run(() => File.Copy(file, target, true));
                installed++;
            }

            if (installed == 0)
                return;

            var successText = installed > 1
                ? Lang.Text(
                    "Instance.Resource.Install.SuccessMultiple",
                    installed,
                    Lang.Text(CompNameKey))
                : Lang.Text(
                    "Instance.Resource.Install.SuccessSingle",
                    Path.GetFileName(files[0]));
            HintService.Show(Hints.Success(successText));
            LauncherCommon.RunInUi(() => ReloadRequested?.Invoke());
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }
        finally
        {
            CompLocalUpdateRegistry.End(targetFolder);
        }
    }

    private static bool IsInstallableMod(string path)
    {
        return path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".litemod", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".old", StringComparison.OrdinalIgnoreCase);
    }

    public bool AcceptDrop(IReadOnlyList<string> paths, out List<string> accepted)
    {
        accepted =
        [
            .. paths
                .Where(path => CompType switch
                {
                    Comp.CompType.Mod => IsInstallableMod(path),
                    Comp.CompType.ResourcePack or Comp.CompType.Shader =>
                        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase),
                    _ => LocalComp.LocalCompFile.IsCompFile(path, CompType)
                })
        ];
        return accepted.Count > 0;
    }

    [RelayCommand]
    public async Task ExportInfoAsync()
    {
        try
        {
            var mode = await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Instance.Resource.Export.Mode.Title"),
                    Content = Lang.Text("Instance.Resource.Export.Mode.Message"),
                    Buttons = DialogButtons.Create(
                        "Instance.Resource.Export.Mode.Txt",
                        "Instance.Resource.Export.Mode.Csv",
                        "Common.Action.Cancel")
                });
            if (mode.Button is not (1 or 2))
                return;

            var isCsv = mode.Button == 2;
            var savePath = await SystemDialogs.SelectSaveFileAsync(
                Lang.Text("Instance.Resource.Export.SelectSaveLocation"),
                isCsv ? "resource.csv" : "resource.txt",
                Lang.Text("Instance.Resource.Export.FilesFilter"));
            if (string.IsNullOrWhiteSpace(savePath))
                return;

            var builder = new StringBuilder();
            if (isCsv)
                builder.AppendLine(
                    "文件名,资源名称,资源版本,此版本更新时间,Mod ID,对应平台工程 ID,文件大小（字节）,文件路径");
            foreach (var entry in Entries)
                if (isCsv)
                {
                    var fields = new[]
                    {
                        entry.FileName,
                        entry.Comp?.TranslatedName ?? entry.Name ?? string.Empty,
                        entry.Version ?? string.Empty,
                        entry.CompFile?.ReleaseDate.ToString("yyyy-MM-dd HH:mm:ss") ?? string.Empty,
                        entry.ModId ?? string.Empty,
                        entry.Comp?.Id ?? string.Empty,
                        LocalCompFileOperations.GetSafeSize(entry).ToString(),
                        entry.path
                    };
                    builder.AppendLine(
                        string.Join(',', fields.Select(LocalCompFileOperations.CsvEscape)));
                }
                else
                {
                    builder.AppendLine(entry.FileName);
                }

            await File.WriteAllTextAsync(savePath, builder.ToString(), Encoding.UTF8);
            InstancePageHelper.OpenFolder(savePath);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Instance.Resource.Error.OperationFailed"),
                LauncherLogLevel.Feedback,
                userSummary: Lang.Text("Instance.Resource.Error.OperationFailed"));
        }
    }

    private (DateTime CreationTime, long Length) GetFileInfo(LocalComp.LocalCompFile entry)
    {
        var path = LocalCompFileOperations.GetEntryPath(entry);
        if (_fileInfoCache.TryGetValue(path, out var cached))
            return cached;

        DateTime creationTime;
        long length;
        try
        {
            creationTime = entry.IsFolder
                ? Directory.GetCreationTime(path)
                : File.GetCreationTime(path);
            length = entry.IsFolder ? 0L : new FileInfo(path).Length;
        }
        catch
        {
            creationTime = DateTime.MinValue;
            length = 0L;
        }

        var info = (creationTime, length);
        _fileInfoCache[path] = info;
        return info;
    }

    private void UpdateSelectionState()
    {
        var count = _selection.Count;
        IsSelectionVisible = count > 0;
        if (count == 0)
        {
            CanUpdateSelected = false;
            CanEnableSelected = false;
            CanDisableSelected = false;
            CanFavoriteAndShare = false;
            return;
        }

        OnPropertyChanged(nameof(SelectedText));
        var files = 0;
        var canUpdate = false;
        var canEnable = false;
        var canDisable = false;
        var canShare = true;
        foreach (var entry in Entries)
        {
            if (entry.IsFolder || !_selection.Contains(entry.RawPath))
                continue;

            files++;
            canUpdate = canUpdate || entry.CanUpdate;
            if (!canEnable || !canDisable)
            {
                var state = entry.State;
                canEnable |= state == LocalComp.LocalCompFile.LocalFileStatus.Disabled;
                canDisable |= state == LocalComp.LocalCompFile.LocalFileStatus.Fine;
            }

            canShare = canShare && entry.Comp is not null;
        }

        CanUpdateSelected = canUpdate;
        CanEnableSelected = canEnable;
        CanDisableSelected = canDisable;
        CanFavoriteAndShare = files == count && canShare;
    }
}