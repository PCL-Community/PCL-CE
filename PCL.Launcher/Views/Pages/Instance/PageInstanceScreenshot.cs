using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Instance;

/// <summary>
/// 实例截图页：以 MyCard 图片墙展示 <c>screenshots</c> 目录中的截图缩略图，
/// 滚动到底部时按批追加；每张卡片提供打开、复制路径与删除。删除优先移入系统回收站。
/// </summary>
public partial class PageInstanceScreenshot : MyPageRight, IRefreshable
{
    private const int AppendCount = 20;
    private readonly Stack<ScreenshotCard> _availableCards = [];
    private CancellationTokenSource? _reload;

    public PageInstanceScreenshot()
    {
        InitializeComponent();
        DataContext = ViewModel;
        PanScroll = PanBack;

        BtnOpenFolder.Click += (_, _) => ViewModel.OpenFolder();
        BtnOpenFolderTop.Click += (_, _) => ViewModel.OpenFolder();
        BtnErrorRetry.Click += (_, _) => Refresh();
        PanBack.ScrollChanged += (_, _) => RequireAppend();
        Unloaded += (_, _) =>
        {
            _reload?.Cancel();
            ClearCards();
            _availableCards.Clear();
        };
    }

    public PageInstanceScreenshotViewModel ViewModel { get; } = new();

    public async void Refresh()
    {
        try
        {
            PanBack.ScrollToHome();
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "刷新截图页失败", LauncherLogLevel.Developer);
        }
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        ViewModel.SetInstance(InstancePageHelper.ResolveInstance(parameter));
        PanBack.ScrollToHome();
        PageEnterTask = ReloadAsync();
    }

    public override void OnNavigatedFrom()
    {
        _reload?.Cancel();
    }

    private async Task ReloadAsync()
    {
        _reload?.Cancel();
        using var reload = new CancellationTokenSource();
        _reload = reload;
        PanScreenshots.IsEnabled = false;
        try
        {
            await ViewModel.ReloadAsync(reload.Token);
            if (reload.IsCancellationRequested) return;
            RebuildList();
            var failed = !string.IsNullOrEmpty(ViewModel.Error);
            PanError.IsVisible = failed;
            PanNoPic.IsVisible = !failed && !ViewModel.ShowContent;
            PanContent.IsVisible = !failed && ViewModel.ShowContent;
        }
        finally
        {
            if (ReferenceEquals(_reload, reload))
            {
                _reload = null;
                PanScreenshots.IsEnabled = true;
            }
        }
    }

    private void ClearCards()
    {
        foreach (var card in PanScreenshots.Children.OfType<ScreenshotCard>())
            UnloadScreenshotCard(card);
        PanScreenshots.Children.Clear();
    }

    private void RebuildList()
    {
        ClearCards();
        if (ViewModel.HasScreenshots)
            AppendBatch(AppendCount);
    }

    private void RequireAppend()
    {
        if (!IsLoaded || _reload is not null || !ViewModel.CanAppend)
            return;
        if (PanBack.Offset.Y + PanBack.Viewport.Height < PanBack.Extent.Height - 40d)
            return;
        AppendBatch(AppendCount);
    }

    private void AppendBatch(int count)
    {
        foreach (var item in ViewModel.AppendNext(count))
        {
            var placeholder = new MyVirtualizingElement<MyCard>(() => PrepareCard(item))
            {
                Width = 214d,
                Height = 178d,
                RecycleOffscreen = true
            };
            placeholder.Recycled += RecycleCard;
            PanScreenshots.Children.Add(placeholder);
        }
    }

    private sealed class ScreenshotCard : MyCard
    {
        public Image Preview { get; } = new()
        {
            Stretch = Stretch.Uniform,
            Cursor = new Cursor(StandardCursorType.Hand),
            Margin = new Thickness(4d, 0d)
        };

        public ScreenshotItemViewModel? Item { get; set; }
        public int Revision;
        public string AnimationKey => $"Screenshot {uuid}";
    }

    private ScreenshotCard PrepareCard(ScreenshotItemViewModel item)
    {
        var card = _availableCards.TryPop(out var available) ? available : CreateScreenshotCard();
        card.Item = item;
        ToolTip.SetTip(card, item.DisplayName);
        _ = LoadScreenshotImageAsync(card, item);
        card.Opacity = 0d;
        AnimationService.Run(new OpacityAnimation(card, 1d, 200), card.AnimationKey);
        return card;
    }

    private ScreenshotCard CreateScreenshotCard()
    {
        var card = new ScreenshotCard
        {
            Width = 200d,
            Margin = new Thickness(7d)
        };
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("9,120,Auto")
        };
        var image = card.Preview;
        image.PointerPressed += (_, e) =>
        {
            if (card.Item is not { } item
                || e.GetCurrentPoint(image).Properties.PointerUpdateKind
                != PointerUpdateKind.LeftButtonPressed)
                return;
            ViewModel.SelectedScreenshot = item;
            item.IsSelected = true;
            PageInstanceScreenshotViewModel.OpenScreenshot(item);
        };
        Grid.SetRow(image, 1);
        grid.Children.Add(image);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(3d, 5d, 3d, 5d)
        };
        Grid.SetRow(buttons, 2);
        var open = CreateActionButton("Common.Action.Open", "lucide/folder-open");
        open.Click += (_, _) =>
        {
            if (card.Item is { } item) PageInstanceScreenshotViewModel.OpenScreenshot(item);
        };
        buttons.Children.Add(open);
        var delete = CreateActionButton("Common.Action.Delete", "lucide/trash-2");
        delete.Click += (_, _) =>
        {
            if (card.Item is { } item) _ = DeleteAsync(item, card);
        };
        buttons.Children.Add(delete);
        var copy = CreateActionButton("Common.Action.Copy", "lucide/copy");
        copy.Click += (_, _) =>
        {
            if (card.Item is { } item) _ = CopyAsync(item);
        };
        buttons.Children.Add(copy);
        grid.Children.Add(buttons);
        card.BorderChild = grid;
        return card;
    }

    private static async Task LoadScreenshotImageAsync(
        ScreenshotCard card,
        ScreenshotItemViewModel item)
    {
        var revision = card.Revision;
        try
        {
            var bitmap = await Task.Run(() =>
            {
                if (revision != Volatile.Read(ref card.Revision)) return null;
                using var stream = File.OpenRead(item.FilePath);
                return Bitmap.DecodeToWidth(stream, 400);
            });

            if (bitmap is null) return;
            if (revision != card.Revision)
            {
                bitmap.Dispose();
                return;
            }

            card.Preview.Source = bitmap;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, $"加载截图缩略图失败：{item.FilePath}", LauncherLogLevel.Developer);
        }
    }

    private void RecycleCard(Control control)
    {
        if (control is not ScreenshotCard card) return;
        UnloadScreenshotCard(card);
        _availableCards.Push(card);
    }

    private static void UnloadScreenshotCard(ScreenshotCard card)
    {
        Interlocked.Increment(ref card.Revision);
        card.Item = null;
        AnimationService.CancelAnimationByName(card.AnimationKey);
        if (ToolTip.GetIsOpen(card)) ToolTip.SetIsOpen(card, false);
        var source = card.Preview.Source;
        card.Preview.Source = null;
        (source as IDisposable)?.Dispose();
    }

    private static MyIconButton CreateActionButton(string textKey, string icon)
    {
        var button = new MyIconButton
        {
            SvgIcon = icon,
            Width = 25d,
            Height = 25d,
            Margin = new Thickness(6d, 0d)
        };
        button.SetLocalizedValue(ToolTip.TipProperty, textKey);
        return button;
    }

    private Task CopyAsync(ScreenshotItemViewModel item)
    {
        return PageInstanceScreenshotViewModel.CopyAsync(
            item,
            TopLevel.GetTopLevel(this)?.Clipboard);
    }

    private async Task DeleteAsync(ScreenshotItemViewModel item, ScreenshotCard card)
    {
        if (!await ViewModel.DeleteAsync(item) || !ReferenceEquals(card.Item, item))
            return;
        UnloadScreenshotCard(card);
        PanScreenshots.Children.Remove(card);
    }
}