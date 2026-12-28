using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Hints;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Download;

/// <summary>
/// 加载器下载子页外壳：仅依赖 <see cref="ILoaderPageRegistry" /> 获取对应模块，
/// 负责简介卡、加载态与页面生命周期，具体列表渲染委托给模块提供的 <see cref="ILoaderListPresenter" />。
/// </summary>
internal sealed class PageDownloadLoaderPage : MyPageRight, IPageView, IRefreshable
{
    private readonly MyCard? _cardVersions;
    private readonly StackPanel _contentHost;
    private readonly Loading.LoaderBase _loader;
    private readonly MyScrollViewer _panBack;
    private readonly ILoaderListPresenter _presenter;
    private Task? _presentedLoad;

    public PageDownloadLoaderPage(DownloadLoaderKind kind, ILoaderPageRegistry registry)
    {
        var module = registry.Get(kind);
        _loader = module.GetListLoader();
        _presenter = module.CreatePresenter();
        var metadata = module.Metadata;

        var cardTip = BuildIntroCard(metadata);
        var (panLoad, load) = BuildLoadingCard(metadata);

        var stack = new StackPanel
        {
            Margin = new Thickness(5d)
        };
        stack.Children.Add(cardTip);

        Control content;
        if (metadata.UsesFlatCard)
        {
            _contentHost = new StackPanel
            {
                Margin = new Thickness(20d, 40d, 18d, 20d)
            };
            _cardVersions = new MyCard
            {
                Margin = new Thickness(20d, 15d, 20d, 20d)
            };
            _cardVersions.SetLocalizedValue(MyCard.TitleProperty, "Download.Version.VersionList");
            _cardVersions.Children.Add(_contentHost);
            stack.Children.Add(_cardVersions);
            content = _cardVersions;
        }
        else
        {
            _contentHost = new StackPanel
            {
                Margin = new Thickness(20d, 15d, 20d, 5d)
            };
            Grid.SetIsSharedSizeScope(_contentHost, true);
            stack.Children.Add(_contentHost);
            content = _contentHost;
        }

        stack.Children.Add(panLoad);

        _panBack = new MyScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = stack
        };
        Child = _panBack;
        PanScroll = _panBack;

        PageLoaderInit(
            load,
            panLoad,
            content,
            cardTip,
            _loader,
            inputInvoke: static () => Config.Download.VersionListSource);
        content.PropertyChanged += OnContentVisibilityChanged;
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        _panBack.Offset = default;
        if (_loader is Loading.LoaderTask<int> task
            && task.input != Config.Download.VersionListSource)
            PageLoaderRestart(isForceRestart: false);
    }

    public override void OnNavigatedFrom()
    {
    }

    public void Refresh()
    {
        PageLoaderRestart();
    }

    private void OnContentVisibilityChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != IsVisibleProperty
            || args.NewValue is not true
            || _loader.State != LoadState.Finished)
            return;
        var load = (_loader as Loading.LoaderTask)?.lastRunningTask;
        if (load is not null && load == _presentedLoad)
            return;

        try
        {
            _presenter.Populate(_contentHost, _cardVersions);
            _presentedLoad = load;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "可视化加载器版本列表出错");
            HintService.Show(Hints.Error(Lang.Text("Download.Error.OperationFailed")));
        }
    }

    private static MyCard BuildIntroCard(LoaderPageMetadata metadata)
    {
        var labIntro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0d, 0d, 0d, 11d)
        };
        LocalizedText.Bind(
            labIntro,
            TextBlock.TextProperty,
            () => Lang.Text(metadata.DescriptionKey));

        var btnWebsite = new MyButton
        {
            MinWidth = 140d,
            Padding = new Thickness(13d, 0d, 13d, 0d),
            Margin = new Thickness(0d, 0d, 20d, 0d),
            HorizontalAlignment = HorizontalAlignment.Left,
            ColorType = MyButton.ColorState.Highlight
        };
        btnWebsite.SetLocalizedValue(MyButton.TextProperty, "Download.Version.OpenWebsite");
        btnWebsite.Click += (_, _) => LauncherUi.Interaction?.OpenWebsite(metadata.WebsiteUrl);

        var buttonGrid = new Grid
        {
            Height = 35d,
            ColumnDefinitions = new ColumnDefinitions("Auto")
        };
        buttonGrid.ColumnDefinitions[0].SharedSizeGroup = "Button";
        buttonGrid.Children.Add(btnWebsite);

        var tipStack = new StackPanel
        {
            Margin = new Thickness(25d, 40d, 15d, 20d)
        };
        tipStack.Children.Add(labIntro);
        tipStack.Children.Add(buttonGrid);

        var cardTip = new MyCard
        {
            Margin = new Thickness(20d, 20d, 20d, 0d)
        };
        cardTip.SetLocalizedValue(MyCard.TitleProperty, metadata.TitleKey);
        cardTip.Children.Add(tipStack);
        Grid.SetIsSharedSizeScope(cardTip, true);
        return cardTip;
    }

    private static (MyCard Container, MyLoading Indicator) BuildLoadingCard(
        LoaderPageMetadata metadata)
    {
        var load = new MyLoading
        {
            Margin = new Thickness(20d, 20d, 20d, 17d),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        load.SetLocalizedValue(MyLoading.TextProperty, metadata.LoadingKey);

        var panLoad = new MyCard
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(40d, 50d, 40d, 50d),
            UseAnimation = false
        };
        panLoad.Children.Add(load);
        return (panLoad, load);
    }
}