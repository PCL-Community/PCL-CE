using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PCL.Navigation;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Instance;

/// <summary>实例设置页左栏：按实例能力与隐藏开关列出设置子页，点击通过路由切换右栏； 设置、安装、导出、存档、截图、资源与服务器项带有行内初始化/刷新按钮。</summary>
public partial class PageInstanceLeft : MyPageLeft, IRefreshable
{
    private readonly List<(SubPageId SubPage, MyListItem Item)> _items = [];
    private IReadOnlyList<PageInstanceLeftEntry>? _entries;
    private bool _isBuilding;
    private bool _resetting;

    public PageInstanceLeft()
    {
        InitializeComponent();
        ViewModel.Attach();
        Current = this;
        AnimatedControl = PanItem;
        AttachedToVisualTree += (_, _) => RefreshOnNavigate(PageRouter.Current.Parameter);
        DetachedFromVisualTree += (_, _) => ViewModel.InvalidateRefresh();
    }

    public static McInstance? CurrentInstance => PageInstanceLeftViewModel.CurrentInstance;

    public static PageInstanceLeft? Current { get; private set; }

    public PageInstanceLeftViewModel ViewModel { get; } = new();

    public void Refresh()
    {
        ViewModel.RequestRefresh();
        RefreshOnNavigate();
    }

    public static void SetCurrentInstance(McInstance? instance)
    {
        PageInstanceLeftViewModel.SetCurrentInstance(instance);
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        RefreshOnNavigate(parameter);
    }

    /// <summary>实例分类或 Mod 可用性变化后重建左栏。</summary>
    public void RefreshForInstanceChange()
    {
        ViewModel.RequestRefresh();
        RefreshOnNavigate();
    }

    private void RefreshOnNavigate(PageParameter? parameter = null)
    {
        if (ViewModel.NavigateTo(parameter))
            BuildItems();
        RefreshChecked();
    }

    private void BuildItems()
    {
        if (_isBuilding)
            return;
        _isBuilding = true;
        try
        {
            var entries = ViewModel.BuildEntries();
            if (_entries is not null && _entries.SequenceEqual(entries)) return;
            _entries = null;
            PanItem.Children.Clear();
            _items.Clear();

            foreach (var entry in entries)
            {
                if (entry.IsSection)
                {
                    PanItem.Children.Add(CreateSectionTitle(entry.SectionTitleKey!));
                    continue;
                }

                if (entry.Item is { } item)
                    AddItem(item);
            }

            _entries = entries;
        }
        finally
        {
            _isBuilding = false;
        }
    }

    private MyListItem AddItem(PageInstanceLeftItem definition)
    {
        var item = new MyListItem
        {
            Type = MyListItem.CheckType.RadioBox,
            IsScaleAnimationEnabled = false,
            MinPaddingRight = 35,
            Height = 36,
            VerticalAlignment = VerticalAlignment.Top,
            SvgIcon = definition.SvgIcon,
            LogoScale = definition.LogoScale,
            Tag = definition.SubPage,
            IsVisible = definition.IsVisible
        };
        item.SetLocalizedValue(MyListItem.TitleProperty, definition.TitleKey);
        item.Check += (sender, _) =>
        {
            if (!_isBuilding && sender is MyListItem { Tag: SubPageId target })
                PageInstanceLeftViewModel.ChangePage(target);
        };

        if (definition.IsResetButton || definition.RefreshType is not null)
            item.SetDeferredButtons(() => CreateButtons(definition));

        _items.Add((definition.SubPage, item));
        PanItem.Children.Add(item);
        return item;
    }

    private IEnumerable<MyIconButton> CreateButtons(PageInstanceLeftItem definition)
    {
        var buttons = new List<MyIconButton>();
        if (definition.IsResetButton)
        {
            var reset = new MyIconButton
            {
                SvgIcon = "lucide/rotate-ccw",
                LogoScale = 0.9d
            };
            reset.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Initialize");
            reset.Click += (_, _) => _ = ResetInstanceSettingsAsync();
            buttons.Add(reset);
        }

        if (definition.RefreshType is { } refresh)
        {
            var refreshButton = new MyIconButton
            {
                SvgIcon = "lucide/refresh-cw",
                LogoScale = 0.85d
            };
            refreshButton.SetLocalizedValue(ToolTip.TipProperty, "Common.Action.Refresh");
            refreshButton.Click += (_, _) => PageInstanceLeftViewModel.RefreshSubPage(refresh);
            buttons.Add(refreshButton);
        }

        return buttons;
    }

    private static TextBlock CreateSectionTitle(string titleKey)
    {
        var title = new TextBlock
        {
            Margin = new Thickness(13d, 6d, 5d, 4d)
        };
        title.Classes.Add("SectionTitle");
        if (!string.IsNullOrEmpty(titleKey))
            title.SetLocalizedValue(TextBlock.TextProperty, titleKey);
        return title;
    }

    public void RefreshChecked()
    {
        _isBuilding = true;
        try
        {
            var current = PageInstanceLeftViewModel.CurrentSubPage;
            var target = _items.FirstOrDefault(entry => entry.SubPage == current).Item;
            if (target is { IsVisible: true })
                target.Checked = true;
            foreach (var (subType, item) in _items)
                if (item.IsVisible && item != target)
                    item.Checked = false;
        }
        finally
        {
            _isBuilding = false;
        }
    }

    public static McInstance? ResolveInstance()
    {
        return PageInstanceLeftViewModel.ResolveInstance();
    }

    private async Task ResetInstanceSettingsAsync()
    {
        if (_resetting)
            return;
        _resetting = true;
        try
        {
            if (await ViewModel.ResetInstanceSettingsAsync())
            {
                BuildItems();
                RefreshChecked();
            }
        }
        finally
        {
            _resetting = false;
        }
    }
}