using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.UI.Theme;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Theming;

namespace PCL.Views.Shell;

/// <summary>
/// 自绘标题栏：左侧 Logo 与四个主入口，二级页面显示返回键与标题，右侧为窗口按钮。 (macOS下会被
/// <see cref="UseSystemCaptionButtons" />隐藏自绘按钮，变成系统原生红绿灯) Logo
/// 模式、自定义文本与左右布局由配置与主题驱动，文本全部走本地化。
/// </summary>
public partial class TitleBar : UserControl
{
    private const string TitleLayerAnimationKey = "TitleBar Title Layer";

    private const string InnerTitleAnimationKey = "TitleBar Inner Title";

    private const string TitleGradientAnimationKey = "TitleBar Theme Gradient";

    private readonly double _defaultHeight;

    private readonly Dictionary<MainTab, MyRadioButton> _tabButtons = [];
    private readonly RadioButtonSelectionIndicator _tabSelectionIndicator;

    private bool _isExtended;

    private bool _isSecondary;

    private double _leadingInset;

    private bool _updating;
    private int _tabSelectionGeneration;

    public TitleBar()
    {
        InitializeComponent();
        _defaultHeight = PanTitle.Height;
        _tabSelectionIndicator = new RadioButtonSelectionIndicator(
            PanTitleTabs,
            TabSelectionIndicator,
            PanTitleSelect,
            stretch: true);
        BuildMainTabs(MainTab.Launch);
        AddHandler(
            PointerPressedEvent,
            Root_OnPointerPressed,
            RoutingStrategies.Tunnel,
            true);
        PanTitleMain.RenderTransform = new TranslateTransform();
        PanInnerTitle.RenderTransform = new TranslateTransform();
        PanTitleMain.SizeChanged += (_, _) => ApplyTitleLeftClamp();
        RefreshTitleAppearance();

        ThemeService.ColorThemeChanged += _OnColorThemeChanged;
        ThemeService.ColorModeChanged += _OnColorModeChanged;
        HiddenFeatureState.Changed += OnHiddenFeatureStateChanged;
        Unloaded += (_, _) =>
        {
            HiddenFeatureState.Changed -= OnHiddenFeatureStateChanged;
            ThemeService.ColorThemeChanged -= _OnColorThemeChanged;
            ThemeService.ColorModeChanged -= _OnColorModeChanged;
            if (AnimationService.IsAnimationRunning(TitleGradientAnimationKey))
            {
                AnimationService.CancelAnimationByName(TitleGradientAnimationKey);
                TitleThemeGradient.Background = ThemeTitleBarBrushBuilder.Build();
            }
        };
    }

    private void OnHiddenFeatureStateChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnHiddenFeatureStateChanged);
            return;
        }

        var previous = _tabButtons.FirstOrDefault(pair => pair.Value.Checked).Key;
        var selected = MainTabDescriptor.Normalize(previous);
        BuildMainTabs(selected);
        Dispatcher.UIThread.Post(_tabSelectionIndicator.Update);
        if (selected != previous)
            PageRouter.Navigate(selected);
    }

    private bool CanAnimateShell =>
        AnimationService.IsEnabled
        && IsLoaded
        && TopLevel.GetTopLevel(this) is not null;

    private void _OnColorThemeChanged(ColorTheme theme)
    {
        RefreshTitleAppearanceOnUi(animateGradient: false);
    }

    private void _OnColorModeChanged(bool isDarkMode, ColorTheme theme)
    {
        RefreshTitleAppearanceOnUi(animateGradient: true);
    }

    private void RefreshTitleAppearanceOnUi(bool animateGradient)
    {
        if (Dispatcher.UIThread.CheckAccess())
            RefreshTitleAppearance(animateGradient);
        else
            Dispatcher.UIThread.Post(() => RefreshTitleAppearance(animateGradient));
    }

    public event Action<MainTab>? TabSelected;
    public event Action? TabSelecting;

    public event Action? BackRequested;

    public event Action? HelpRequested;

    public event Action? MinimizeRequested;

    public event Action? CloseRequested;

    /// <param name="animateGradient">
    ///     为 true（仅深浅色切换）时，若标题栏原本就是自定义主题的三段渐变背景，则让各停止点从当前颜色平滑过渡到新主题色。
    /// </param>
    public void RefreshTitleAppearance(bool animateGradient = false)
    {
        var type = EffectiveTitleType();
        ShapeTitleLogo.IsVisible = type == 1;
        ShapeHMCLTitleLogo.IsVisible = type == 4;
        BtnTitleHelp.IsVisible = type == 4;
        LabTitleLogo.IsVisible = type == 2;
        ImageTitleLogo.IsVisible = type == 3;
        if (type != 4) CELogo.IsVisible = type != 0;

        if (type == 2) LabTitleLogo.Text = Config.Preference.WindowTitleCustomText;
        if (type == 3)
            try
            {
                ImageTitleLogo.Source = Path.Combine(Paths.Data, "Logo.png");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[UI] 加载标题栏图片失败：{ex.Message}");
                ImageTitleLogo.Source = null;
            }

        ApplyLeftAlign(Config.Preference.TopBarLeftAlign, type);
        ApplyTitleGradient(ThemeTitleBarBrushBuilder.Build(), animateGradient);
    }

    private void ApplyTitleGradient(LinearGradientBrush? target, bool animate)
    {
        if (animate
            && target is not null
            && TitleThemeGradient.Background is LinearGradientBrush current
            && current.GradientStops.Count == target.GradientStops.Count
            && current.GradientStops.Count > 0
            && CanAnimateShell
            && !AnimationService.IsInstant)
        {
            var targetColors = target.GradientStops.Select(stop => stop.Color).ToArray();
            AnimationService.CancelAnimationByName(TitleGradientAnimationKey);
            AnimationService.Run(
                new List<IAnimation>
                {
                    new GradientColorAnimation(current, targetColors, ThemeTransition.DurationMilliseconds),
                    new ActionAnimation(
                        () =>
                        {
                            if (ReferenceEquals(TitleThemeGradient.Background, current))
                                TitleThemeGradient.Background = target;
                        },
                        true)
                },
                TitleGradientAnimationKey);
            return;
        }

        AnimationService.CancelAnimationByName(TitleGradientAnimationKey);
        TitleThemeGradient.Background = target;
    }

    public void UpdateState(PageNavigationState state)
    {
        _tabSelectionGeneration++;
        _updating = true;
        try
        {
            var wasSecondary = _isSecondary;
            if (state.IsSecondary != _isSecondary)
            {
                _isSecondary = state.IsSecondary;
                SetSecondaryLayer(state.IsSecondary, true);
            }

            if (state.IsSecondary)
            {
                if (wasSecondary
                    && !string.Equals(LabTitleInner.Text, state.Title, StringComparison.Ordinal))
                    AnimateInnerTitle(state.Title);
                else
                    LabTitleInner.Text = state.Title;
            }

            SetTabChecked(state.Tab);
        }
        finally
        {
            _updating = false;
        }
    }

    private int EffectiveTitleType()
    {
        if (ThemeService.CurrentTheme == ColorTheme.HmclBlue) return 4;
        return _isExtended ? (int)LauncherTitleType.None : (int)Config.Preference.WindowTitleType;
    }

    /// <summary>当窗口使用系统标题栏按钮（macOS 红绿灯）时，隐藏自绘的最小化与关闭按钮。</summary>
    public void UseSystemCaptionButtons()
    {
        BtnTitleMin.IsVisible = false;
        BtnTitleClose.IsVisible = false;
    }

    public void SetSystemTitleBarLayout(double? height, double leadingInset)
    {
        _isExtended = height is not null;
        PanTitle.Height = height ?? _defaultHeight;
        _leadingInset = leadingInset;
        var margin = new Thickness(leadingInset, 0d, 0d, 0d);
        PanTitleLeft.Margin = margin;
        PanInnerTitle.Margin = margin;
        RefreshTitleAppearance();
    }

    private void ApplyTitleLeftClamp()
    {
        var available = PanTitleMain.ColumnDefinitions[0].ActualWidth
            - 30d
            - PanTitleLeft.Margin.Left;
        PanTitleLeft.ColumnDefinitions[0].MaxWidth = available > 0d ? available : 0d;
    }

    private void ApplyLeftAlign(bool leftAlign, int titleType)
    {
        var width = leftAlign && titleType == 0
            ? new GridLength(_leadingInset)
            : new GridLength(1d, GridUnitType.Star);
        PanTitleMain.ColumnDefinitions[0].Width = width;
        ApplyTitleLeftClamp();
    }

    private void AnimateInnerTitle(string title)
    {
        AnimationService.CancelAnimationByName(InnerTitleAnimationKey);
        if (!CanAnimateShell)
        {
            LabTitleInner.Text = title;
            LabTitleInner.Opacity = 1d;
            return;
        }

        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(LabTitleInner, -LabTitleInner.Opacity, 130),
                new ActionAnimation(() => LabTitleInner.Text = title, true),
                new OpacityAnimation(LabTitleInner, 1d, 150, 30)
            },
            InnerTitleAnimationKey);
    }

    private void SetSecondaryLayer(bool secondary, bool animate)
    {
        var main = PanTitleMain;
        var inner = PanInnerTitle;
        AnimationService.CancelAnimationByName(TitleLayerAnimationKey);

        if (!animate || !CanAnimateShell)
        {
            main.IsVisible = !secondary;
            main.Opacity = secondary ? 0d : 1d;
            main.IsHitTestVisible = !secondary;
            ResetTranslate(main);
            inner.IsVisible = secondary;
            inner.Opacity = secondary ? 1d : 0d;
            ResetTranslate(inner);
            return;
        }

        var mainX = GetTranslateX(main);
        if (secondary)
        {
            main.IsHitTestVisible = false;
            inner.IsVisible = true;
            if (inner is { Opacity: <= 0.1d, RenderTransform: TranslateTransform { X: 0d } })
                inner.RenderTransform = new TranslateTransform(-16d, 0d);
            var innerX = GetTranslateX(inner);
            AnimationService.Run(
                new List<IAnimation>
                {
                    new OpacityAnimation(main, -main.Opacity, 150),
                    new TranslateXAnimation(
                        main,
                        12d - mainX,
                        150,
                        ease: new FluentEaseIn(EasePower.Weak)),
                    new OpacityAnimation(inner, 1d - inner.Opacity, 150, 200),
                    new TranslateXAnimation(inner, -innerX, 350, 200, new BackEaseWithPowerOut()),
                    new ActionAnimation(() => main.IsVisible = false, true)
                },
                TitleLayerAnimationKey);
            return;
        }

        main.IsVisible = true;
        main.IsHitTestVisible = true;
        var innerCurrentX = GetTranslateX(inner);
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(inner, -inner.Opacity, 150),
                new TranslateXAnimation(inner, -18d - innerCurrentX, 150, ease: new FluentEaseIn()),
                new OpacityAnimation(main, 1d - main.Opacity, 150, 200),
                new TranslateXAnimation(
                    main,
                    -mainX,
                    350,
                    200,
                    new BackEaseWithPowerOut(EasePower.Weak)),
                new ActionAnimation(() => inner.IsVisible = false, true)
            },
            TitleLayerAnimationKey);
    }

    private static double GetTranslateX(Control control)
    {
        return control.RenderTransform is TranslateTransform transform ? transform.X : 0d;
    }

    private static void ResetTranslate(Control control)
    {
        if (control.RenderTransform is TranslateTransform transform) transform.X = 0d;
    }

    private void BuildMainTabs(MainTab selected)
    {
        PanTitleTabs.Children.Clear();
        _tabButtons.Clear();

        var tabs = PageCatalog.MainTabs
            .Where(tab => tab.IsVisible?.Invoke() ?? true)
            .OrderBy(tab => tab.Order);
        foreach (var descriptor in tabs)
        {
            var button = new MyRadioButton
            {
                Checked = descriptor.Id == selected,
                SvgIcon = descriptor.IconKey,
                LogoScale = descriptor.LogoScale,
                UseExternalSelectionIndicator = true,
                Padding = new Thickness(2d, 0d),
                Margin = new Thickness(5d, 0d),
                CheckCommandParameter = descriptor.Id
            };
            button.SetLocalizedValue(MyRadioButton.TextProperty, descriptor.TitleKey);
            button.Check += Tab_OnCheck;
            _tabButtons[descriptor.Id] = button;
            PanTitleTabs.Children.Add(button);
        }
    }

    private void SetTabChecked(MainTab tab)
    {
        var target = MainTabDescriptor.Normalize(tab);
        if (_tabButtons.TryGetValue(target, out var button) && !button.Checked)
            button.Checked = true;
        Dispatcher.UIThread.Post(_tabSelectionIndicator.Update);
    }

    private async void Tab_OnCheck(MyRadioButton sender, bool raiseByMouse)
    {
        if (_updating || !raiseByMouse) return;
        if (sender.CheckCommandParameter is not MainTab tab) return;
        var generation = ++_tabSelectionGeneration;
        TabSelecting?.Invoke();
        _tabSelectionIndicator.Update();
        if (OperatingSystem.IsWindows()
            && ElementComposition.GetElementVisual(TabSelectionIndicator) is { } visual)
        {
            try
            {
                await visual.Compositor.RequestCompositionBatchCommitAsync().Rendered
                    .WaitAsync(TimeSpan.FromMilliseconds(200));
            }
            catch (TimeoutException)
            {
                // 最小化等情况下合成器可能不出帧；导航仍须完成。
            }
        }
        if (generation == _tabSelectionGeneration && sender.Checked && IsLoaded
            && TopLevel.GetTopLevel(this) is { IsHitTestVisible: true })
            TabSelected?.Invoke(tab);
    }

    private void Back_OnClick(object? sender, EventArgs e)
    {
        BackRequested?.Invoke();
    }

    private void Help_OnClick(object? sender, EventArgs e)
    {
        HelpRequested?.Invoke();
    }

    private void Minimize_OnClick(object? sender, EventArgs e)
    {
        MinimizeRequested?.Invoke();
    }

    private void Close_OnClick(object? sender, EventArgs e)
    {
        CloseRequested?.Invoke();
    }

    private void Root_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (IsInteractiveSource(e.Source)) return;
        if (TopLevel.GetTopLevel(this) is not Window window) return;

        // WPF 版本的窗口策略会强制保持 Normal；这里不再处理双击最大化，
        // 避免 Minimized/Maximized/Normal 与 BeginMoveDrag 叠加导致窗口卡死。
        if (e.ClickCount > 1) return;

        if (window.WindowState == WindowState.Maximized) return;

        try
        {
            PlatformStartup.Shell.BeginMoveDrag(window, e);
            e.Handled = true;
        }
        catch
        {
            // 平台不支持原生移动时由系统窗口管理器处理。
        }
    }

    private bool IsInteractiveSource(object? source)
    {
        for (var visual = source as Visual;
             visual is not null && visual != this;
             visual = visual.GetVisualParent())
            if (visual is MyIconButton or MyRadioButton or Button or RadioButton or ToggleButton)
                return true;
        return false;
    }
}
