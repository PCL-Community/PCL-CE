using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Platform;
using PCL.Core.UI.Hints;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Instance;

/// <summary>
/// 实例存档列表页：扫描实例 <c>saves</c> 目录下的存档文件夹并显示名称、创建/修改时间与图标；
/// 支持搜索、按文件名/创建时间/修改时间排序、空态三按钮（打开文件夹/下载新存档/粘贴剪贴板文件）， 点击进入存档详情；删除优先移入系统回收站，不支持回收站时明确告知永久删除。
/// </summary>
public partial class PageInstanceSaves : MyPageRight, IRefreshable
{
    private readonly DispatcherTimer _fileSystemRefreshTimer;
    private readonly DispatcherTimer _searchTimer;
    private bool _isActive;
    private Control? _statusCard;
    private string? _statusTemplate;

    public PageInstanceSaves()
    {
        InitializeComponent();
        DataContext = ViewModel;
        PanScroll = PanBack;
        PanList.CreateRow = CreateSaveItem;

        _fileSystemRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100d)
        };
        _fileSystemRefreshTimer.Tick += (_, _) =>
        {
            _fileSystemRefreshTimer.Stop();
            _ = ReloadAsync();
        };
        _searchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100d)
        };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ViewModel.ApplySearchAndSort();
        };

        SearchBox.TextChanged += (_, _) =>
        {
            ViewModel.SearchText = SearchBox.Text ?? string.Empty;
            _searchTimer.Stop();
            _searchTimer.Start();
        };
        BtnSort.Click += (_, _) => ShowSortMenu();
        BtnQuickOpen.Click += (_, _) => ViewModel.OpenFolderCommand.Execute(null);
        BtnQuickDownload.Click += (_, _) => ViewModel.DownloadNewCommand.Execute(null);
        BtnQuickPaste.Click += Paste_Click;

        ViewModel.FileClipboardWriter = WriteFolderToClipboardAsync;
        ViewModel.Updated += BuildList;
    }

    public PageInstanceSavesViewModel ViewModel { get; } = new();

    public void Refresh()
    {
        PanBack.ScrollToHome();
        ViewModel.CheckQuickPlay();
        _ = ReloadAsync();
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        _isActive = true;
        ViewModel.StopWatcher();
        _fileSystemRefreshTimer?.Stop();
        PanBack.ScrollToHome();
        var instance = InstancePageHelper.ResolveInstance(parameter);
        ViewModel.SetInstance(instance);
        PageEnterTask = ReloadAsync();
    }

    public override void OnNavigatedFrom()
    {
        _isActive = false;
        _searchTimer.Stop();
        ViewModel.StopWatcher();
        _fileSystemRefreshTimer?.Stop();
    }

    public async Task ReloadAsync()
    {
        ViewModel.HasError = false;
        try
        {
            await ViewModel.LoadAsync();
            if (!_isActive)
                return;
            ViewModel.StartWatcher(() =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_isActive) return;
                    _fileSystemRefreshTimer.Stop();
                    _fileSystemRefreshTimer.Start();
                }));
        }
        catch (Exception ex)
        {
            ViewModel.HasError = true;
            ViewModel.Error = ex.Message;
            InstancePageHelper.ReportError("Instance.Saves.LoadListFailed", ex);
        }
        finally
        {
            UpdateStatePanels();
        }
    }

    private void UpdateStatePanels()
    {
        if (!_isActive)
            return;

        PanContent.IsVisible = !ViewModel.HasError && ViewModel.ShowContent;
        var key = ViewModel.HasError ? "ErrorTemplate" :
            ViewModel.ShowNoWorld ? "EmptyTemplate" : null;
        if (_statusTemplate == key)
            return;

        if (_statusCard is not null)
            PanRoot.Children.Remove(_statusCard);
        _statusCard = key is null ? null : ((IDataTemplate)Resources[key]!).Build(ViewModel);
        _statusTemplate = key;
        if (_statusCard is not null)
            PanRoot.Children.Add(_statusCard);
    }

    private void BuildList()
    {
        if (!_isActive)
            return;
        PanList.SetEntries(ViewModel.Saves, ViewModel.QuickPlayEnabled);
        UpdateStatePanels();
    }

    private void Paste_Click(object? sender, PointerReleasedEventArgs? e)
    {
        _ = PasteWithLoaderAsync();
    }

    private void Retry_Click(object? sender, PointerReleasedEventArgs? e)
    {
        _ = ReloadAsync();
    }

    private void ShowSortMenu()
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            PlacementTarget = BtnSort
        };
        foreach (var method in Enum.GetValues<SaveSortMethod>())
        {
            var item = new MyMenuItem
            {
                Header = PageInstanceSavesViewModel.GetSortName(method)
            };
            var target = method;
            item.Click += async (_, _) =>
            {
                await ViewModel.SetSortMethodAsync(target);
                UpdateStatePanels();
            };
            menu.Items.Add(item);
        }

        menu.Open(BtnSort);
    }

    private SaveRow CreateSaveItem()
    {
        var item = new SaveRow
        {
            Type = MyListItem.CheckType.Clickable,
            LogoCornerRadius = new CornerRadius(6)
        };
        item.QuickPlayChanged = () => item.Buttons = CreateSaveButtons(item);
        item.DetachedFromVisualTree += (_, _) => (item.pathLogo as MyImage)?.Unload();
        item.Click += (_, _) => ViewModel.OpenDetailsCommand.Execute(item.Entry?.FolderPath);
        item.SetDeferredButtons(() => CreateSaveButtons(item));
        return item;
    }

    private List<MyIconButton> CreateSaveButtons(SaveRow item)
    {
        string? CurrentFolder()
        {
            return item.Entry?.FolderPath;
        }

        var open = new MyIconButton
        {
            SvgIcon = "lucide/folder-open",
            LogoScale = 0.9d
        };
        open.SetLocalizedValue(ToolTip.TipProperty, "Instance.Saves.OpenFolder");
        open.Click += (_, _) => ViewModel.OpenSaveFolderCommand.Execute(CurrentFolder());

        var detail = new MyIconButton
        {
            SvgIcon = "lucide/info",
            LogoScale = 0.9d
        };
        detail.SetLocalizedValue(ToolTip.TipProperty, "Instance.Saves.Details");
        detail.Click += (_, _) => ViewModel.OpenDetailsCommand.Execute(CurrentFolder());

        var copy = new MyIconButton
        {
            SvgIcon = "lucide/copy",
            LogoScale = 0.9d
        };
        copy.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Copy");
        copy.Click += (_, _) => _ = ViewModel.CopySaveAsync(CurrentFolder());

        var delete = new MyIconButton
        {
            SvgIcon = "lucide/trash-2",
            LogoScale = 0.9d
        };
        delete.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Delete");
        delete.Click += async (_, _) =>
        {
            if (item.Entry is not { } entry) return;
            item.IsEnabled = false;
            try
            {
                await ViewModel.DeleteSaveAsync(entry.FolderPath);
            }
            finally
            {
                if (ReferenceEquals(item.Entry, entry))
                    item.IsEnabled = true;
            }
        };

        var buttons = new List<MyIconButton>
        {
            open,
            delete,
            copy,
            detail
        };
        if (ViewModel.QuickPlayEnabled)
        {
            var launch = new MyIconButton
            {
                SvgIcon = "lucide/play",
                LogoScale = 0.9d
            };
            launch.SetLocalizedValue(ToolTip.TipProperty, "Instance.Saves.QuickPlay");
            launch.Click += (_, _) => ViewModel.LaunchSaveCommand.Execute(CurrentFolder());
            buttons.Add(launch);
        }

        return buttons;
    }

    private async Task PasteWithLoaderAsync()
    {
        var clipboard = ApplicationRuntime.GetService<IClipboardService>();
        var paths = clipboard is null ? null : await clipboard.GetFileDropListAsync();
        if (paths is null || paths.Length == 0)
        {
            HintService.Show(Hints.Warning(Lang.Text("Instance.Saves.Empty.Message")));
            return;
        }

        var destination = ViewModel.WorldPath;
        if (string.IsNullOrEmpty(destination))
            return;
        InstancePageHelper.EnsureDirectory(destination);
        foreach (var path in paths)
        {
            if (!Directory.Exists(path)) continue;
            var folderName = new DirectoryInfo(path).Name;
            if (Directory.Exists(Path.Combine(destination, folderName)))
                HintService.Show(
                    Hints.Info(Lang.Text("Instance.Saves.DuplicateFolder", folderName)));
        }

        var copied = 0;
        var task = new Loading.LoaderTask<int, int>(
            Lang.Text("Instance.Saves.CopySave"),
            _ => copied = Files
                .PastePathsAsync(paths, destination, false, true, true)
                .GetAwaiter()
                .GetResult());
        var loader = new Loading.LoaderCombo<int>(
            Lang.Text("Instance.Saves.CopySave"),
            [task])
        {
            OnStateChanged = state =>
            {
                switch (state.State)
                {
                    case LoadState.Finished when copied > 0:
                        HintService.Show(
                            Hints.Success(Lang.Text("Instance.Saves.PastedCount", copied)));
                        _ = ReloadAsync();
                        break;

                    case LoadState.Failed:
                        HintService.Show(Hints.Error(Lang.Text("Instance.Saves.CopyFailed")));
                        break;

                    case LoadState.Waiting:
                    case LoadState.Loading:
                    case LoadState.Aborted:
                        break;

                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }
        };
        loader.Start();
        Loading.LoaderTaskbarAdd(loader);
        await Task.CompletedTask;
    }

    private async Task WriteFolderToClipboardAsync(string folder)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel?.Clipboard is null)
            return;
        var item = await topLevel.StorageProvider.TryGetFolderFromPathAsync(new Uri(folder));
        if (item is null)
            return;
        await topLevel.Clipboard.SetFilesAsync([item]);
    }
}

internal sealed class SaveRow : MyListItem
{
    private bool _quickPlay;

    internal SaveEntry? Entry { get; private set; }
    internal Action? QuickPlayChanged { get; set; }

    protected override Type StyleKeyOverride => typeof(MyListItem);

    internal void Prepare(SaveEntry entry, bool quickPlay)
    {
        if (!ReferenceEquals(Entry, entry))
        {
            if (Entry is not null)
                Entry.PropertyChanged -= OnEntryChanged;
            Entry = entry;
            entry.PropertyChanged += OnEntryChanged;
            Title = entry.Title;
            Info = entry.Info;
            IsEnabled = !entry.IsDeleting;
            if (Logo != entry.Logo)
            {
                Logo = entry.Logo;
            }
            else if (pathLogo is MyImage image
                     && (image.ActualSource is null || Path.IsPathFullyQualified(entry.Logo)))
            {
                image.Unload();
                image.ActualSource = entry.Logo;
            }
        }

        if (_quickPlay == quickPlay) return;
        _quickPlay = quickPlay;
        if (Buttons is not null)
            QuickPlayChanged?.Invoke();
    }

    internal void ClearEntry()
    {
        if (Entry is null) return;
        Entry.PropertyChanged -= OnEntryChanged;
        Entry = null;
        (pathLogo as MyImage)?.Unload();
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (Entry is not null
            && (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(SaveEntry.Info)))
            Info = Entry.Info;
    }
}

internal sealed class SaveList : Panel
{
    private SaveEntry[] _entries = [];
    private int _first;
    private bool _quickPlay;
    private double _rowHeight;
    private Rect _viewport;

    public SaveList()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            UpdateRows(false);
        };
    }

    internal Func<SaveRow> CreateRow { private get; set; } = null!;

    internal void SetEntries(IReadOnlyCollection<SaveEntry> entries, bool quickPlay)
    {
        if (_quickPlay == quickPlay && _entries.SequenceEqual(entries)) return;
        _quickPlay = quickPlay;
        _entries = entries.ToArray();
        if (Children.Count > entries.Count)
        {
            for (var i = entries.Count; i < Children.Count; i++)
                ((SaveRow)Children[i]).ClearEntry();
            Children.RemoveRange(entries.Count, Children.Count - entries.Count);
        }

        if (entries.Count > 0 && Children.Count == 0)
        {
            var row = CreateRow();
            _rowHeight = row.Height;
            Children.Add(row);
        }

        UpdateRows(true);
        InvalidateMeasure();
    }

    private void UpdateRows(bool changed)
    {
        if (_entries.Length == 0) return;

        var visible = (int)Math.Ceiling(_viewport.Height / _rowHeight) + 2;
        var count = Math.Min(_entries.Length, Math.Max(Children.Count, visible));
        var first = Math.Clamp((int)(_viewport.Top / _rowHeight) - 1, 0, _entries.Length - count);
        if (!changed && first == _first && count == Children.Count) return;

        var delta = first - _first;
        if (Math.Abs(delta) < Children.Count)
        {
            if (delta > 0)
                Children.MoveRange(0, delta, Children.Count - 1);
            else if (delta < 0)
                Children.MoveRange(Children.Count + delta, -delta, 0);
        }

        _first = first;
        while (Children.Count < count)
            Children.Add(CreateRow());
        for (var i = 0; i < count; i++)
        {
            var row = (SaveRow)Children[i];
            var entry = _entries[first + i];
            if (!changed && ReferenceEquals(row.Entry, entry)) continue;
            if (row.IsKeyboardFocusWithin && !ReferenceEquals(row.Entry, entry))
            {
                row.ClearEntry();
                row = CreateRow();
                Children[i] = row;
            }

            row.Prepare(entry, _quickPlay);
        }

        InvalidateArrange();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = base.MeasureOverride(availableSize);
        return new Size(size.Width, _rowHeight * _entries.Length);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < Children.Count; i++)
            Children[i]
                .Arrange(new Rect(0, (_first + i) * _rowHeight, finalSize.Width, _rowHeight));
        return finalSize;
    }
}