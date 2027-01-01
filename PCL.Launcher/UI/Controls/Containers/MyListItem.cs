using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.UI.Animation.Motion;
using PCL.UI.Animation;
using PCL.UI.Controls.Common;
using Path = Avalonia.Controls.Shapes.Path;
using SvgIconControl = PCL.UI.Controls.SvgIcon.SvgIcon;

namespace PCL.UI.Controls;

/// <summary>
/// 列表项：标题 + 副文本 + 标签 + 图标，可切换为单选、复选或纯点击三种交互。 外层只承接页面转场，内层承载悬停/按下缩放，避免两套
/// RenderTransform 互相覆盖。 颜色、背景、按钮和选中条动画均由状态机统一驱动。
/// </summary>
public partial class MyListItem : Grid, IMyRadio
{
    public delegate void ClickEventHandler(object? sender, PointerReleasedEventArgs? e);

    private const int AnimationTimeIn = 120;
    private const int AnimationTimeOut = 180;

    public readonly int Uuid = LauncherCommon.GetUuid();

    private readonly ColumnDefinition _columnCheck;
    private readonly ColumnDefinition _columnLogo;
    private readonly ColumnDefinition _columnPaddingLeft;
    private readonly ColumnDefinition _columnPaddingRight;
    private bool _isCommandRunning;
    private bool _isExecutingCheckCommand;
    private bool _isHoverAnimationEnabled = true;
    private bool _isMouseDown;
    private bool _isSettingChecked;
    private bool _isSyncingGroup;
    private bool _isUserInteraction;
    private MyListItem? _checkedSource;
    private LeadingEdgeStretchVisiblePose? _checkedSourcePose;
    private bool _showButtonsOnKeyboardFocus;
    private Func<IEnumerable<MyIconButton>>? _deferredButtons;

    private string? _stateLast;

    public MyListItem()
    {
        InitializeComponent();

        _columnCheck = PanBackElement.ColumnDefinitions[0];
        _columnPaddingLeft = PanBackElement.ColumnDefinitions[1];
        _columnLogo = PanBackElement.ColumnDefinitions[2];
        _columnPaddingRight = PanBackElement.ColumnDefinitions[5];

        ApplyCheckedForeground();
        LabTitleElement.Foreground = Foreground;
        LabTitleElement.FontSize = FontSize;
        FocusAdorner = null;

        SizeChanged += (_, e) =>
        {
            if (e.HeightChanged) OnSizeChanged();
        };
        PointerReleased += Button_MouseUp;
        PointerPressed += Button_MouseDown;
        PointerExited += Button_MouseLeave;
        PointerCaptureLost += (_, _) => ResetPointerState();
        PointerEntered += (_, _) => RefreshColor(this, EventArgs.Empty);
        GotFocus += (_, e) => OnFocusChanged(e.NavigationMethod);
        LostFocus += (_, _) => OnFocusLost();
        KeyboardActivation.Attach(this, modifiers => PerformClick(modifiers), null, false);
        Loaded += (_, _) => MyListItem_Loaded();
        ActualThemeVariantChanged += (_, _) => OnActualThemeModeChanged();
        ThemeRefreshWatcher.Watch(this, () => OnActualThemeVariantChanged(this, EventArgs.Empty));
    }

    #region 菜单与事件

    public override string ToString()
    {
        return Title;
    }

    #endregion

    #region 事件与属性

    public event IMyRadio.CheckEventHandler? Check;
    public event IMyRadio.ChangedEventHandler? Changed;
    public event ClickEventHandler? Click;

    /// <summary>最近一次点击携带的修饰键；键盘和自动化调用为 <see cref="KeyModifiers.None" />。</summary>
    public KeyModifiers LastClickKeyModifiers { get; private set; }

    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<MyListItem, string>(nameof(Title), string.Empty);

    public static readonly StyledProperty<double> FontSizeProperty =
        AvaloniaProperty.Register<MyListItem, double>(nameof(FontSize), 14d);

    public static readonly StyledProperty<string> InfoProperty =
        AvaloniaProperty.Register<MyListItem, string>(
            nameof(Info), string.Empty,
            coerce: static (_, value) => NormalizeInfo(value));

    private static string NormalizeInfo(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (!value.AsSpan().ContainsAny('\r', '\n')) return value;

        return string.Join(' ', value.Split(['\r', '\n'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    public static readonly StyledProperty<string> LogoProperty =
        AvaloniaProperty.Register<MyListItem, string>(nameof(Logo), string.Empty);

    public static readonly StyledProperty<string> SvgIconProperty =
        AvaloniaProperty.Register<MyListItem, string>(nameof(SvgIcon), string.Empty);

    public static readonly StyledProperty<double> LogoScaleProperty =
        AvaloniaProperty.Register<MyListItem, double>(nameof(LogoScale), 1d);

    public static readonly StyledProperty<CornerRadius> LogoCornerRadiusProperty =
        AvaloniaProperty.Register<MyListItem, CornerRadius>(
            nameof(LogoCornerRadius),
            new CornerRadius(-1d));

    public static readonly StyledProperty<CheckType> TypeProperty =
        AvaloniaProperty.Register<MyListItem, CheckType>(nameof(Type));

    public static readonly StyledProperty<bool> CheckedProperty =
        AvaloniaProperty.Register<MyListItem, bool>(
            nameof(Checked),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsScaleAnimationEnabledProperty =
        AvaloniaProperty.Register<MyListItem, bool>(nameof(IsScaleAnimationEnabled), true);

    public static readonly StyledProperty<int> PaddingLeftProperty =
        AvaloniaProperty.Register<MyListItem, int>(nameof(PaddingLeft));

    public static readonly StyledProperty<int> MinPaddingRightProperty =
        AvaloniaProperty.Register<MyListItem, int>(nameof(MinPaddingRight), 4);

    public static readonly StyledProperty<object?> TagsProperty =
        AvaloniaProperty.Register<MyListItem, object?>(nameof(Tags));

    public static readonly StyledProperty<IEnumerable<string>?> PlainTagsProperty =
        AvaloniaProperty.Register<MyListItem, IEnumerable<string>?>(nameof(PlainTags));

    public static readonly StyledProperty<IEnumerable<MyIconButton>?> ButtonsProperty =
        AvaloniaProperty.Register<MyListItem, IEnumerable<MyIconButton>?>(nameof(Buttons));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<MyListItem, IBrush?>(nameof(Foreground), Brushes.Black);

    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<MyListItem, ICommand?>(nameof(Command));

    public static readonly StyledProperty<object?> CommandParameterProperty =
        AvaloniaProperty.Register<MyListItem, object?>(nameof(CommandParameter));

    public static readonly StyledProperty<ICommand?> CheckCommandProperty =
        AvaloniaProperty.Register<MyListItem, ICommand?>(nameof(CheckCommand));

    public static readonly StyledProperty<object?> CheckCommandParameterProperty =
        AvaloniaProperty.Register<MyListItem, object?>(nameof(CheckCommandParameter));

    static MyListItem()
    {
        TitleProperty.Changed.AddClassHandler<MyListItem>((item, e) => item.OnTitleChanged(e));
        InfoProperty.Changed.AddClassHandler<MyListItem>((item, e) => item.OnInfoChanged(e));
        LogoProperty.Changed.AddClassHandler<MyListItem>((item, e) =>
            item.UpdateLogo(e.NewValue as string));
        SvgIconProperty.Changed.AddClassHandler<MyListItem>((item, _) =>
            item.UpdateLogo(item.Logo));
        ButtonsProperty.Changed.AddClassHandler<MyListItem>((item, e) =>
            item.SetButtons(e.NewValue as IEnumerable<MyIconButton>));
        TypeProperty.Changed.AddClassHandler<MyListItem>((item, e) =>
            item.ApplyType(e.NewValue is CheckType type ? type : CheckType.None));
        LogoScaleProperty.Changed.AddClassHandler<MyListItem>((item, _) => item.ApplyLogoScale());
        LogoCornerRadiusProperty.Changed.AddClassHandler<MyListItem>((item, _) =>
            item.RefreshLogoCornerRadius());
        IsScaleAnimationEnabledProperty.Changed.AddClassHandler<MyListItem>((item, e) =>
            item.ApplyScaleAnimationEnabled(e.NewValue is true));
        PaddingLeftProperty.Changed.AddClassHandler<MyListItem>((item, e) =>
            item.ApplyPaddingLeft(e.NewValue is int value ? value : 0));
        MinPaddingRightProperty.Changed.AddClassHandler<MyListItem>((item, _) =>
            item.OnMinPaddingRightChanged());
        TagsProperty.Changed.AddClassHandler<MyListItem>((item, e) => item.SetTags(e.NewValue));
        PlainTagsProperty.Changed.AddClassHandler<MyListItem>((item, e) =>
            TagPanelHelper.FillPlain(item.PanTags, e.NewValue as IEnumerable<string>));
    }

    /// <summary>标题；换行会被移除。</summary>
    public string Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, (value ?? string.Empty).Replace("\r", "").Replace("\n", ""));
    }

    /// <summary>字号。</summary>
    public double FontSize
    {
        get => GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <summary>副文本。</summary>
    public string Info
    {
        get => GetValue(InfoProperty);
        set
        {
            if (Info == value)
                return;
            SetValue(InfoProperty, value);
        }
    }

    /// <summary>图片地址（http / 本地位图）或矢量图 Data。</summary>
    public string Logo
    {
        get => GetValue(LogoProperty);
        set => SetValue(LogoProperty, value);
    }

    /// <summary>lucide 图标名（如 lucide/x）；优先于 Logo。</summary>
    public string SvgIcon
    {
        get => GetValue(SvgIconProperty);
        set => SetValue(SvgIconProperty, value);
    }

    public double LogoScale
    {
        get => GetValue(LogoScaleProperty);
        set => SetValue(LogoScaleProperty, value);
    }

    /// <summary>图标圆角；仅对位图 Logo 生效，任一角小于 0 时关闭。</summary>
    public CornerRadius LogoCornerRadius
    {
        get => GetValue(LogoCornerRadiusProperty);
        set => SetValue(LogoCornerRadiusProperty, value);
    }

    /// <summary>是否启用缩放动画；影响 RectBack 与 PanBack 的 Transform。</summary>
    public bool IsScaleAnimationEnabled
    {
        get => GetValue(IsScaleAnimationEnabledProperty);
        set => SetValue(IsScaleAnimationEnabledProperty, value);
    }

    /// <summary>左侧缩进。</summary>
    public int PaddingLeft
    {
        get => GetValue(PaddingLeftProperty);
        set => SetValue(PaddingLeftProperty, value);
    }

    /// <summary>右边距的最小值。存在右侧按钮时，悬停会扩展到 5 + 按钮数 * 25。</summary>
    public int MinPaddingRight
    {
        get => GetValue(MinPaddingRightProperty);
        set => SetValue(MinPaddingRightProperty, value);
    }

    /// <summary>右侧按钮集合。</summary>
    public IEnumerable<MyIconButton>? Buttons
    {
        get => GetValue(ButtonsProperty);
        set => SetValue(ButtonsProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public ICommand? CheckCommand
    {
        get => GetValue(CheckCommandProperty);
        set => SetValue(CheckCommandProperty, value);
    }

    public object? CheckCommandParameter
    {
        get => GetValue(CheckCommandParameterProperty);
        set => SetValue(CheckCommandParameterProperty, value);
    }

    public enum CheckType
    {
        None,
        Clickable,
        RadioBox,
        CheckBox
    }

    public CheckType Type
    {
        get => GetValue(TypeProperty);
        set => SetValue(TypeProperty, value);
    }

    public bool Checked
    {
        get => GetValue(CheckedProperty);
        // 属性赋同一个值必须是无操作：选中后各页面会反复把当前项再写一次 true，
        // 若把这种同值写入转成 SetChecked(..., anime: false)，就会请求瞬时终态，取消正在进行的滑动/回收动画并让指示条生硬跳回。
        // 需要强制取消动画并落到终态的调用方请显式调用 SetChecked(value, user, anime: false)。
        set
        {
            if (value != Checked)
                SetChecked(value, false, true);
        }
    }

    /// <summary>标签：String（以 | 分隔）或字符串集合，内容按本地化资源键解析。</summary>
    public object? Tags
    {
        get => GetValue(TagsProperty);
        set => SetValue(TagsProperty, value);
    }

    /// <summary>直接写入的标签文本；不做本地化，语言切换不影响这些标签。</summary>
    public IEnumerable<string>? PlainTags
    {
        get => GetValue(PlainTagsProperty);
        set => SetValue(PlainTagsProperty, value);
    }

    private void SetTags(object? value)
    {
        var list = value switch
        {
            string str => [.. str.Split('|')],
            IEnumerable<string> strings => [.. strings],
            _ => new List<string>()
        };
        TagPanelHelper.FillLocalized(PanTags, list);
    }

    /// <summary>是否启用鼠标悬停动画；逐项进入动画期间由 MyPageLeft 临时关闭。</summary>
    public bool HoverAnimationEnabled
    {
        get => _isHoverAnimationEnabled;
        set
        {
            if (_isHoverAnimationEnabled == value)
                return;
            _isHoverAnimationEnabled = value;
            if (IsPointerOver) RefreshColor(this, EventArgs.Empty);
        }
    }

    #endregion

    #region 视觉部件

    public Grid PanBack => PanBackElement;

    public Border RectBack => RectBackElement;

    public Border RectCheck => RectCheckElement;

    public TextBlock LabTitle => LabTitleElement;

    private (TagPanel Tags, TextBlock Info)? _details;

    public StackPanel PanTags => (_details ??= CreateDetails()).Tags;

    public TextBlock LabInfo => (_details ??= CreateDetails()).Info;

    private (TagPanel, TextBlock) CreateDetails()
    {
        var tags = new TagPanel
        {
            Margin = new Thickness(3.5d, 0d, -3d, 0d),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Orientation = Orientation.Horizontal,
            IsHitTestVisible = false,
            IsVisible = false
        };
        var info = new TextBlock
        {
            Margin = new Thickness(4d, 0d, 0d, 0d),
            FontSize = 12d,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsHitTestVisible = false,
            IsVisible = false,
            Opacity = 0.6d,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var row = new DockPanel
        {
            Children =
            {
                tags,
                info
            }
        };
        SetRow(row, 2);
        SetColumn(row, 3);
        SetColumnSpan(row, 2);
        PanBackElement.Children.Add(row);
        return (tags, info);
    }

    /// <summary>标题内联集合；仅供初始化完成后的代码调用。</summary>
    public InlineCollection Inlines => LabTitleElement.Inlines!;

    public Control? buttonStack;
    public Control? pathLogo;

    #endregion

    #region 生命周期

    private void MyListItem_Loaded()
    {
        ApplyType(Type);
        RefreshColor(this, EventArgs.Empty);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateBackChrome();
        ApplyCheckedForeground();
        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        // 主题过渡中途离树时先恢复各颜色属性到动态资源，避免复用控件残留插值中的一次性颜色。
        if (AnimationService.IsAnimationRunning(ThemeAnimationKey))
            RestoreThemeAnimatedProperties();
        AnimationService.CancelAnimationByName("ListItem Color " + Uuid);
        AnimationService.CancelAnimationByName("MyListItem Theme " + Uuid);
        AnimationService.CancelAnimationByName("MyListItem Checked " + Uuid);
        AnimationService.CancelAnimationByName("MyListItem Checked " + Uuid + " Color");
        ResetCheckTransforms();
        // 取消淡出后按选中状态恢复不透明度，避免复用的未选中项残留半透明指示条、或选中项停在淡出中途。
        RectCheckElement.Opacity = Checked && Type is CheckType.RadioBox or CheckType.CheckBox ? 1d : 0d;
        _isMouseDown = false;
        _stateLast = null;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>深浅色切换：从当前颜色平滑过渡到新主题色；动画不可用时直接落到终态。</summary>
    private void OnActualThemeModeChanged()
    {
        if (AnimateThemeColors())
            return;

        RestoreThemeAnimatedProperties();
    }

    /// <summary>主题色变化（不改变深浅）：沿用直接赋终值的处理。</summary>
    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RestoreThemeAnimatedProperties();
    }

    private string ThemeAnimationKey => "MyListItem Theme " + Uuid;

    /// <summary>
    ///     深浅色切换时只让背景、边框、选中条与文字颜色平滑过渡，不触碰悬停/选中的缩放与位移状态。
    ///     控件尚不可动画或动画关闭时返回 <see langword="false" />，由调用方直接落到终态。
    /// </summary>
    private bool AnimateThemeColors()
    {
        if (!ContainerAnimation.CanAnimate(this))
            return false;

        var state = RectBackElement.Opacity <= 0d ? "Idle" : _stateLast ?? "Idle";
        var backKey = state switch
        {
            "MouseDown" => "ColorBrush6",
            "MouseOver" or "Checked" => "ColorBrushBg1",
            _ => "ColorBrush7"
        };
        var foregroundKey = Checked && Type is CheckType.RadioBox or CheckType.CheckBox
            ? CheckedForegroundKey
            : "ColorBrush1";
        var time = ThemeTransition.DurationMilliseconds;

        AnimationService.CancelAnimationByName(ThemeAnimationKey);
        AnimationService.Run(
            new List<IAnimation>
            {
                new ColorAnimation(RectBackElement, Border.BackgroundProperty, backKey, time),
                new ColorAnimation(RectBackElement, Border.BorderBrushProperty, "ColorBrush6", time),
                new ColorAnimation(this, ForegroundProperty, foregroundKey, time),
                new ColorAnimation(this, BackgroundProperty, "ColorBrushSemiTransparent", time),
                new ColorAnimation(RectCheckElement, Border.BackgroundProperty, "ColorBrush3", time)
            },
            ThemeAnimationKey);
        return true;
    }

    /// <summary>
    ///     停止主题过渡并把被它驱动的颜色恢复为动态资源绑定，随后由调用方写入当前状态对应的终态。
    ///     避免过渡中途发生状态切换时颜色停留在中间值。
    /// </summary>
    private void RestoreThemeAnimatedProperties()
    {
        AnimationService.CancelAnimationByName(ThemeAnimationKey);
        ApplyCheckedForeground();
        ContainerTheme.BindDynamic(this, BackgroundProperty, "ColorBrushSemiTransparent");
        ContainerTheme.BindDynamic(RectBackElement, Border.BackgroundProperty, "ColorBrush7");
        ContainerTheme.BindDynamic(RectBackElement, Border.BorderBrushProperty, "ColorBrush6");
        ContainerTheme.BindDynamic(RectCheckElement, Border.BackgroundProperty, "ColorBrush3");
        var state = RectBackElement.Opacity <= 0d ? "Idle" : _stateLast ?? "Idle";
        if (state == "MouseDown")
            ContainerTheme.BindDynamic(RectBackElement, Border.BackgroundProperty, "ColorBrush6");
        else if (state is "MouseOver" or "Checked")
            ContainerTheme.BindDynamic(RectBackElement, Border.BackgroundProperty, "ColorBrushBg1");
    }

    /// <summary>主题过渡进行中若发生悬停/选中/禁用等状态切换，先收尾受影响的颜色再播放状态动画。</summary>
    private void FinishThemeTransitionIfRunning()
    {
        if (AnimationService.IsAnimationRunning(ThemeAnimationKey))
            RestoreThemeAnimatedProperties();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ForegroundProperty)
        {
            LabTitleElement.Foreground = Foreground;
            if (pathLogo is SvgIconControl icon)
                icon.IconBrush = Foreground;
            else if (pathLogo is Path path)
                path.Fill = Foreground;
        }
        else if (change.Property == FontSizeProperty)
        {
            LabTitleElement.FontSize = FontSize;
        }
        else if (change.Property == CheckedProperty && !_isSettingChecked)
        {
            EnsureSingleChecked();
            RefreshCheckedVisual(change.NewValue is true, true);
        }
        else if (change.Property == IsEffectivelyEnabledProperty
                 || change.Property == IsVisibleProperty
                 || change.Property == IsHitTestVisibleProperty
                 || change.Property == CommandProperty
                 || change.Property == CheckCommandProperty)
        {
            UpdateInteractivity();
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return Type switch
        {
            CheckType.RadioBox => new PclToggleAutomationPeer(
                this,
                () => Checked,
                () => PerformClick(),
                () => Title,
                AutomationControlType.RadioButton),
            CheckType.CheckBox => new PclToggleAutomationPeer(
                this,
                () => Checked,
                () => PerformClick(),
                () => Title),
            _ => new PclButtonAutomationPeer(
                this,
                () => PerformClick(),
                () => Title,
                AutomationControlType.ListItem)
        };
    }

    #endregion

    #region 颜色与尺寸

    private double EffectiveHeight
    {
        get
        {
            if (Bounds.Height > 0d)
                return Bounds.Height;
            return double.IsNaN(Height) ? 0d : Height;
        }
    }

    private bool IsCompact => EffectiveHeight > 0d && EffectiveHeight < 40d;

    /// <summary>悬停/按下/离开时的颜色、背景缩放与右侧按钮过渡。</summary>
    public void RefreshColor(object? sender, EventArgs e)
    {
        string stateNew;
        int time;
        if (_isMouseDown && !(Type == CheckType.RadioBox && Checked))
        {
            stateNew = "MouseDown";
            time = AnimationTimeIn;
        }
        else if (IsPointerOver && _isHoverAnimationEnabled)
        {
            stateNew = "MouseOver";
            time = AnimationTimeIn;
        }
        else if (Type == CheckType.CheckBox && Checked)
        {
            stateNew = "Checked";
            time = AnimationTimeOut;
        }
        else
        {
            stateNew = "Idle";
            time = AnimationTimeOut;
        }

        if (_deferredButtons is { } create && ShouldShowButtons(stateNew))
        {
            _deferredButtons = null;
            Buttons = create();
        }

        if ((_stateLast ?? string.Empty) == stateNew)
            return;
        FinishThemeTransitionIfRunning();
        _stateLast = stateNew;

        if (!IsEffectivelyVisible || !ContainerAnimation.CanAnimate(this))
        {
            if (IsLoaded) AnimationService.CancelAnimationByName("ListItem Color " + Uuid);
            ApplyColorStateInstant(stateNew);
            return;
        }

        var animationKey = "ListItem Color " + Uuid;
        var animations = new List<IAnimation>();
        var showButtons = ShouldShowButtons(stateNew);
        AddButtonAnimations(animations, showButtons, time);

        var back = RectBackElement;
        if (stateNew is "MouseOver" or "MouseDown" or "Checked")
        {
            animations.Add(
                new OpacityAnimation(
                    back,
                    1d - back.Opacity,
                    time,
                    ease: new FluentEaseOut()));
            animations.Add(
                new ColorAnimation(
                    back,
                    Border.BackgroundProperty,
                    stateNew == "MouseDown" ? "ColorBrush6" : "ColorBrushBg1",
                    time));

            if (IsScaleAnimationEnabled)
            {
                var backScale = ContainerAnimation.EnsureScale(back, 0.8d, 0.8d);
                var selfScale = ContainerAnimation.EnsureScale(PanBackElement);
                animations.Add(
                    new ScaleTransformAnimation(
                        back,
                        1d - backScale.ScaleX,
                        (int)Math.Round(time * 1.6d),
                        ease: new FluentEaseOut()));
                var scaleDelta = (_isMouseDown ? 0.98d : 1d) - selfScale.ScaleX;
                if (scaleDelta != 0d && !(Type == CheckType.RadioBox && stateNew == "MouseDown"))
                {
                    animations.Add(
                        new ScaleTransformAnimation(
                            PanBackElement,
                            scaleDelta,
                            _isMouseDown
                                ? Math.Min(AnimationTimeIn, 80)
                                : (int)Math.Round(time * 1.2d),
                            ease: new FluentEaseOut()));
                }
            }
        }
        else
        {
            animations.Add(new OpacityAnimation(back, -back.Opacity, time));
            animations.Add(
                new ColorAnimation(back, Border.BackgroundProperty, "ColorBrush7", time));

            if (IsScaleAnimationEnabled)
            {
                var backScale = ContainerAnimation.EnsureScale(back, 0.8d, 0.8d);
                var selfScale = ContainerAnimation.EnsureScale(PanBackElement);
                animations.Add(
                    new ScaleTransformAnimation(
                        PanBackElement,
                        1d - selfScale.ScaleX,
                        (int)Math.Round(time * 1.5d),
                        ease: new FluentEaseOut()));
                animations.Add(
                    new ScaleTransformAnimation(
                        back,
                        0.996d - backScale.ScaleX,
                        time,
                        ease: new FluentEaseOut()));
                animations.Add(new ScaleTransformAnimation(back, -0.246d, 1, after: true));
            }
        }

        AnimationService.Run(animations, animationKey);
    }

    /// <summary>无动画路径：直接写入悬停/按下/离开的终态。</summary>
    private void ApplyColorStateInstant(string stateNew)
    {
        var showButtons = ShouldShowButtons(stateNew);
        if (buttonStack is not null)
        {
            buttonStack.Opacity = showButtons ? 1d : 0d;
            buttonStack.IsHitTestVisible = showButtons;
            _columnPaddingRight.Width = new GridLength(
                showButtons
                    ? Math.Max(MinPaddingRight, 5d + (Buttons?.Count() ?? 0) * 25d)
                    : MinPaddingRight);
            SetButtonTabStops(showButtons);
        }

        var back = RectBackElement;
        back.Opacity = stateNew == "Idle" ? 0d : 1d;
        switch (stateNew)
        {
            case "MouseDown":
                ContainerTheme.BindDynamic(back, Border.BackgroundProperty, "ColorBrush6");
                break;
            case "MouseOver":
            case "Checked":
                ContainerTheme.BindDynamic(back, Border.BackgroundProperty, "ColorBrushBg1");
                break;
            default:
                BindRectBackIdle();
                break;
        }

        if (IsScaleAnimationEnabled)
        {
            SetScale(back, stateNew == "Idle" ? 0.75d : 1d);
            SetScale(PanBackElement, stateNew == "MouseDown" ? 0.98d : 1d);

            static void SetScale(Visual element, double value)
            {
                element.RenderTransformOrigin = RelativePoint.Center;
                var scale = ContainerAnimation.EnsureScale(element, value, value);
                scale.ScaleX = value;
                scale.ScaleY = value;
            }
        }
        else
        {
            back.RenderTransform = null;
            PanBackElement.RenderTransform = null;
        }
    }

    private bool ShouldShowButtons(string stateNew)
    {
        return stateNew is "MouseOver" or "MouseDown"
            || (_showButtonsOnKeyboardFocus && IsKeyboardFocusWithin);
    }

    private void AddButtonAnimations(List<IAnimation> animations, bool show, int time)
    {
        if (buttonStack is null)
            return;

        buttonStack.IsHitTestVisible = show;
        SetButtonTabStops(show);
        var opacityDelta = (show ? 1d : 0d) - buttonStack.Opacity;
        if (opacityDelta != 0d)
            animations.Add(
                new OpacityAnimation(
                    buttonStack,
                    opacityDelta,
                    (int)Math.Round(time * (show ? 0.7d : 0.4d)),
                    show ? (int)Math.Round(time * 0.3d) : 0));
        // 与 WPF 一致：列宽变化会让整个 Grid 重新测量，因此不逐帧动画，状态切换时一次性设为终值
        _columnPaddingRight.Width = new GridLength(
            show
                ? Math.Max(MinPaddingRight, 5d + (Buttons?.Count() ?? 0) * 25d)
                : MinPaddingRight);
    }

    private void OnFocusChanged(NavigationMethod navigationMethod)
    {
        var keyboard = navigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
        if (!keyboard && !_showButtonsOnKeyboardFocus) return;
        _showButtonsOnKeyboardFocus = keyboard;
        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    private void OnFocusLost()
    {
        if (!_showButtonsOnKeyboardFocus) return;
        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    private void OnSizeChanged()
    {
        var hasLogo = IsUsingSvgIcon || !string.IsNullOrWhiteSpace(Logo);
        _columnCheck.Width = new GridLength(
            Type is CheckType.None or CheckType.Clickable
                ? IsCompact
                    ? 4d
                    : 2d
                : 6d);
        _columnLogo.Width = new GridLength((hasLogo ? 34d : 0d) + (IsCompact ? 0d : 4d));

        pathLogo?.Margin = IsBitmapLogo
            ? new Thickness(4d, 5d, 3d, 5d)
            : new Thickness(
                IsCompact ? 6d : 8d,
                8d,
                IsCompact ? 4d : 6d,
                8d);

        LabTitleElement.Margin = new Thickness(4d, 0d, 0d, IsCompact ? 0d : 2d);
        UpdateBackChrome();
        if (Checked)
            ApplyCheckedForeground();
    }

    private void UpdateBackChrome()
    {
        var radius = IsScaleAnimationEnabled || EffectiveHeight > 40d ? 6d : 0d;
        RectBackElement.CornerRadius = new CornerRadius(radius);
        RectBackElement.RenderTransformOrigin = RelativePoint.Center;
        PanBackElement.RenderTransformOrigin = RelativePoint.Center;

        if (IsScaleAnimationEnabled)
        {
            if (RectBackElement.RenderTransform is not ScaleTransform)
                RectBackElement.RenderTransform = new ScaleTransform(0.75d, 0.75d);
            if (PanBackElement.RenderTransform is not ScaleTransform)
                PanBackElement.RenderTransform = new ScaleTransform(1d, 1d);
        }
        else
        {
            RectBackElement.RenderTransform = null;
            PanBackElement.RenderTransform = null;
        }
    }

    private void BindRectBackIdle()
    {
        ContainerTheme.BindDynamic(RectBackElement, Border.BackgroundProperty, "ColorBrush7");
        ContainerTheme.BindDynamic(RectBackElement, Border.BorderBrushProperty, "ColorBrush6");
    }

    #endregion

    #region 属性应用

    private void OnTitleChanged(AvaloniaPropertyChangedEventArgs e)
    {
        LabTitleElement.Text =
            (e.NewValue as string ?? string.Empty).Replace("\r", "").Replace("\n", "");
    }

    private void OnInfoChanged(AvaloniaPropertyChangedEventArgs e)
    {
        var value = e.NewValue as string;
        LabInfo.Text = value ?? string.Empty;
        LabInfo.IsVisible = !string.IsNullOrEmpty(value);
    }

    private void ApplyPaddingLeft(int value)
    {
        _columnPaddingLeft.Width = new GridLength(value);
    }

    private void ApplyScaleAnimationEnabled(bool value)
    {
        UpdateBackChrome();
        _stateLast = null;
        if (this.IsAttachedToVisualTree()) RefreshColor(this, EventArgs.Empty);
    }

    private void OnMinPaddingRightChanged()
    {
        if (buttonStack is null)
        {
            _columnPaddingRight.Width = new GridLength(MinPaddingRight);
            return;
        }

        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    #endregion

    #region Logo

    private bool IsUsingSvgIcon => !string.IsNullOrWhiteSpace(SvgIcon);

    private void UpdateLogo(string? logo)
    {
        if (pathLogo is ListItemLogoImage image
            && !IsUsingSvgIcon
            && !string.IsNullOrEmpty(logo)
            && !logo.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            && IsBitmapPath(logo))
        {
            image.Unload();
            image.UseNearestNeighbor = IsAvatarCachePath(logo);
            image.Source = logo;
            return;
        }

        if (pathLogo is not null)
            PanBackElement.Children.Remove(pathLogo);
        pathLogo = null;

        if (IsUsingSvgIcon)
        {
            var icon = new SvgIconControl
            {
                IsHitTestVisible = false,
                Icon = SvgIcon,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            icon.IconBrush = Foreground;
            pathLogo = icon;
        }
        else if (!string.IsNullOrEmpty(logo))
        {
            if (logo.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                pathLogo = new MyImage
                {
                    IsHitTestVisible = false,
                    Source = logo,
                    CornerRadius = LogoCornerRadius,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch
                };
            else if (IsBitmapPath(logo))
                pathLogo = new ListItemLogoImage
                {
                    IsHitTestVisible = false,
                    Source = logo,
                    CornerRadius = LogoCornerRadius,
                    UseNearestNeighbor = IsAvatarCachePath(logo),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Stretch
                };
            else
                try
                {
                    var path = new Path
                    {
                        IsHitTestVisible = false,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Stretch = Stretch.Uniform,
                        Data = Geometry.Parse(logo)
                    };
                    path.Fill = Foreground;
                    pathLogo = path;
                }
                catch (Exception ex)
                {
                    LauncherCommon.Log(ex, "解析列表项 Logo 失败：" + logo);
                    pathLogo = null;
                }
        }

        if (pathLogo is not null)
        {
            ApplyLogoScale();
            SetColumn(pathLogo, 2);
            SetRowSpan(pathLogo, 4);
            OnSizeChanged();
            PanBackElement.Children.Add(pathLogo);
        }

        var hasLogo = IsUsingSvgIcon || !string.IsNullOrWhiteSpace(logo);
        _columnLogo.Width = new GridLength((hasLogo ? 34d : 0d) + (IsCompact ? 0d : 4d));
    }

    private static bool IsBitmapPath(string logo)
    {
        return logo.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || logo.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || logo.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsBitmapLogo => !IsUsingSvgIcon && IsBitmapPath(Logo);

    private static bool IsAvatarCachePath(string path)
    {
        var temp = Paths.Temp;
        if (string.IsNullOrEmpty(temp))
            return false;

        var normalized = path.Replace('\\', '/');
        var headCache = System.IO.Path.Combine(temp, "Cache", "Skin", "Head").Replace('\\', '/');
        var capeCache = System.IO.Path.Combine(temp, "Cache", "Cape").Replace('\\', '/');
        return normalized.Contains(headCache, StringComparison.OrdinalIgnoreCase)
            || normalized.Contains(capeCache, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyLogoScale()
    {
        if (pathLogo is null or SvgIconControl) return;
        var scale = LogoScale;
        if (scale == 1d)
        {
            if (pathLogo.RenderTransform is not null)
                pathLogo.RenderTransform = null;
            return;
        }

        pathLogo.RenderTransformOrigin = RelativePoint.Center;
        pathLogo.RenderTransform = new ScaleTransform(scale, scale);
    }

    private bool IsLogoCornerRadiusEnabled()
    {
        return LogoCornerRadius is
            { TopLeft: >= 0, TopRight: >= 0, BottomLeft: >= 0, BottomRight: >= 0 };
    }

    private void RefreshLogoCornerRadius()
    {
        if (pathLogo is MyImage image && IsLogoCornerRadiusEnabled())
            image.CornerRadius = LogoCornerRadius;
    }

    #endregion

    #region 勾选

    /// <summary>手动设置 Checked 属性。</summary>
    /// <param name="value">新的 Checked 属性。</param>
    /// <param name="user">是否由用户引发。</param>
    /// <param name="anime">是否执行动画。</param>
    public void SetChecked(bool value, bool user, bool anime)
    {
        try
        {
            var changedEventArgs = new RouteEventArgs(user);
            var rawValue = Checked;
            _isUserInteraction = user;
            if (Type == CheckType.RadioBox)
            {
                if (value && anime && _checkedSource is null && Parent is Panel panel)
                {
                    _checkedSource = panel.Children.OfType<MyListItem>().FirstOrDefault(item =>
                        item.Type == CheckType.RadioBox
                        && item.IsVisible
                        && item.Checked
                        && !ReferenceEquals(item, this));
                    // 在旧项被取消选中（其变换随即复位、隐藏）之前记录它当前可见的指示条位姿：
                    // 旧项的指示条可能正在滑动或拉伸，必须把进行中的平移、缩放及两项高度差一起算进去，
                    // 下一次动画才能从同一可见位置与可见长度原地接续。
                    var coordinateHost = LeadingEdgeStretchRetarget.ResolveCoordinateHost(this);
                    _checkedSourcePose = _checkedSource is { } source && coordinateHost is not null
                        ? LeadingEdgeStretchRetarget.TryCapture(source.RectCheckElement, coordinateHost)
                        : null;
                }

                if (IsInitialized && value != Checked)
                {
                    SetCheckedValue(value);
                    Changed?.Invoke(this, changedEventArgs);
                    if (changedEventArgs.handled)
                    {
                        RevertChecked(rawValue);
                        return;
                    }
                }

                SetCheckedValue(value);
            }
            else
            {
                if (value == Checked)
                    return;
                SetCheckedValue(value);
                if (IsInitialized)
                {
                    Changed?.Invoke(this, changedEventArgs);
                    if (changedEventArgs.handled)
                    {
                        RevertChecked(rawValue);
                        return;
                    }
                }
            }

            if (value)
            {
                var checkEventArgs = new RouteEventArgs(user);
                Check?.Invoke(this, checkEventArgs);
                if (checkEventArgs.handled)
                {
                    RevertChecked(rawValue);
                    return;
                }
            }

            if (Type == CheckType.RadioBox)
            {
                if (Parent is null)
                    return;
                EnsureSingleChecked();
            }

            // 页面导航后会再次同步所有条目的选中状态，其中也包括刚刚选中、动画仍在回收的条目。
            // 选中态未变化且仍允许动画时不能重走表现层：否则会取消正在运行的动画，把残余伸长量一帧内重置为静止。
            // 但调用方明确要求瞬时同步（anime 为 false）时，即使选中值未变也要落到稳定终态并取消进行中的动画。
            if (rawValue != value || !anime)
                RefreshCheckedVisual(value, anime);

            if (_isUserInteraction && Checked != rawValue)
                ExecuteCheckCommand();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "设置 Checked 失败");
        }
        finally
        {
            _isUserInteraction = false;
        }
    }

    private void RevertChecked(bool rawValue)
    {
        _checkedSource = null;
        _checkedSourcePose = null;
        SetCheckedValue(rawValue);
        RefreshCheckedVisual(rawValue, false);
    }

    private void SetCheckedValue(bool value)
    {
        _isSettingChecked = true;
        try
        {
            SetValue(CheckedProperty, value);
        }
        finally
        {
            _isSettingChecked = false;
        }
    }

    private void EnsureSingleChecked()
    {
        if (Type != CheckType.RadioBox || _isSyncingGroup)
            return;
        if (Parent is not Panel panel)
            return;
        if (panel is RadioGroupPanel group)
        {
            if (Checked)
                group.SelectItem(this);
            return;
        }

        var radioBoxList = panel
            .Children
            .OfType<MyListItem>()
            .Where(item => item.Type == CheckType.RadioBox && item.IsVisible)
            .ToList();
        if (radioBoxList.Count == 0)
            return;

        var checkedCount = radioBoxList.Count(item => item.Checked);
        _isSyncingGroup = true;
        try
        {
            switch (checkedCount)
            {
                case 0:
                {
                    radioBoxList[0].Checked = true;
                    break;
                }

                case > 1 when Checked:
                {
                    foreach (var control in radioBoxList.Where(control =>
                                 control.Checked && !ReferenceEquals(control, this)))
                        control.Checked = false;
                    break;
                }

                case > 1:
                {
                    var firstChecked = false;
                    foreach (var control in radioBoxList.Where(control => control.Checked))
                        if (firstChecked)
                            control.Checked = false;
                        else
                            firstChecked = true;
                    break;
                }
            }
        }
        finally
        {
            _isSyncingGroup = false;
        }
    }

    /// <summary>
    ///     切换选中时竖条的前缘沿贝塞尔曲线从上一项滑到当前项并精确停靠，
    ///     行进中纵向只向后缘方向拉伸、到站后速度单调递减地平滑回收；没有可用起点时仅淡入。
    ///     复选框沿用弹出式缩放动画；瞬时同步时直接落到静止终态。
    /// </summary>
    private void RefreshCheckedVisual(bool value, bool anime)
    {
        FinishThemeTransitionIfRunning();
        var animationKey = "MyListItem Checked " + Uuid;
        var colorKey = animationKey + " Color";
        var check = RectCheckElement;
        // 自定义动画按时间采样；瞬时模式（速度 >= 200）下直接落到终态，避免停在起点。
        var canAnimate = anime
            && ContainerAnimation.CanAnimatePage(this)
            && !AnimationService.IsInstant;
        AnimationService.CancelAnimationByName(animationKey);
        AnimationService.CancelAnimationByName(colorKey);

        if (Type is CheckType.None or CheckType.Clickable)
        {
            _checkedSource = null;
            _checkedSourcePose = null;
            check.IsVisible = false;
            check.Opacity = 0d;
            ApplyCheckedForeground();
            return;
        }

        check.IsVisible = true;
        PrepareCheckBar(check);
        if (!canAnimate)
        {
            // 瞬时同步：取消进行中的缩放/滑动并把指示条复位到静止终态，不能残留半截缩放或位移。
            _checkedSource = null;
            _checkedSourcePose = null;
            ResetCheckTransforms();
            check.Opacity = value ? 1d : 0d;
            ApplyCheckedForeground();
            if (Type == CheckType.CheckBox)
                RefreshColor(this, EventArgs.Empty);
            return;
        }

        var multiple = Type == CheckType.CheckBox;
        if (multiple)
        {
            _checkedSource = null;
            _checkedSourcePose = null;
            AnimateCheckBar(check, value, animationKey);
            RefreshColor(this, EventArgs.Empty);
        }
        else if (value)
        {
            SlideRadioBar(check, animationKey);
        }
        else
        {
            // 取消选中单选项：复位可能残留的伸缩/位移，清除起点并直接隐藏指示条。
            _checkedSource = null;
            _checkedSourcePose = null;
            ResetCheckTransforms();
            check.Opacity = 0d;
        }

        var foreground = value ? CheckedForegroundKey : "ColorBrush1";
        var duration = value ? multiple ? 200 : 180 : 120;
        AnimationService.Run(
            new List<IAnimation>
            {
                new ColorAnimation(this, ForegroundProperty, foreground, duration),
                new ActionAnimation(ApplyCheckedForeground, true)
            },
            colorKey);
    }

    private static void AnimateCheckBar(Border check, bool value, string animationKey)
    {
        var scale = ContainerAnimation.EnsureScale(check, 1d, check.Opacity);
        if (value)
        {
            check.Opacity = 1d;
            AnimationService.Run(
                new DoubleAnimation(
                    delta => scale.ScaleY = Math.Max(0d, scale.ScaleY + delta),
                    1d - scale.ScaleY,
                    300,
                    ease: new BackEaseWithPowerOut(EasePower.Weak)),
                animationKey);
        }
        else
        {
            AnimationService.Run(
                new List<IAnimation>
                {
                    new DoubleAnimation(
                        delta => scale.ScaleY = Math.Max(0d, scale.ScaleY + delta),
                        -scale.ScaleY,
                        120,
                        ease: new FluentEaseIn(EasePower.Weak)),
                    new OpacityAnimation(check, -check.Opacity, 70, 40)
                },
                animationKey);
        }
    }

    /// <summary>
    ///     单选指示条：前缘沿行程曲线从源项滑到目标项并精确停靠，纵向只拉伸后缘并按回收曲线收回。
    ///     起点取自 <see cref="_checkedSourcePose" />（在旧项复位前捕获），使快速连续切选从当前可见中心与可见长度接续。
    /// </summary>
    private void SlideRadioBar(Border check, string animationKey)
    {
        var (translate, scale) = PrepareCheckTransforms(check);
        scale.ScaleX = 1d;
        scale.ScaleY = 1d;
        var source = _checkedSource;
        var sourcePose = _checkedSourcePose;
        _checkedSource = null;
        _checkedSourcePose = null;
        // 所有位置都换算到源项与目标项共同的父容器坐标（通常是承载单选项的 Panel）：
        // 目标指示条在 PanBackElement 内纵向居中，取容器中心映射后的可见中心（含目标项自身的悬停缩放）；
        // 源可见中心与其之差除以该项内层容器当前的纵向缩放，才是指示条的局部平移量。
        // 源与目标的高度差、间距、列表滚动与祖先变换都已完整体现在两个根坐标的差里，不会再额外叠加。
        var targetLayoutExtent = check.Height;
        var targetAncestorScale = LeadingEdgeStretchRetarget.ReadVerticalScale(PanBackElement);
        var coordinateHost = LeadingEdgeStretchRetarget.ResolveCoordinateHost(this);
        var targetRestCenter = coordinateHost is not null && PanBackElement.Bounds.Height > 0d
            ? PanBackElement.TranslatePoint(
                new Point(0d, PanBackElement.Bounds.Height * 0.5d), coordinateHost)?.Y ?? double.NaN
            : double.NaN;
        var initialTranslateY = 0d;
        var initialStretch = 0d;
        var canSlide = source is not null
            && sourcePose is { } pose
            && coordinateHost is not null
            && Bounds.Height > 0d
            && targetLayoutExtent > 0d
            && LeadingEdgeStretchRetarget.TryResolveInitialPose(
                pose, targetRestCenter, targetLayoutExtent, targetAncestorScale,
                out initialTranslateY, out initialStretch);

        translate.X = 0d;
        // 先把目标写成与源当前一致的可见位姿，避免新动画第一帧到来前闪回未拉伸的静止尺寸。
        translate.Y = canSlide ? initialTranslateY : 0d;
        if (canSlide)
            scale.ScaleY = 1d + initialStretch;

        check.Opacity = 1d;
        if (canSlide)
        {
            AnimationService.Run(
                new LeadingEdgeStretchAnimation(
                    LeadingEdgeStretchMotion.Default, translate, scale, StretchAxis.Vertical,
                    translate.Y, 0d, check.Height, fromStretch: initialStretch),
                animationKey);
        }
        else
        {
            // 首次出现或无法确定起点：只淡入
            check.Opacity = 0d;
            AnimationService.Run(new OpacityAnimation(check, 1d, 160), animationKey);
        }
    }

    /// <summary>
    ///     选中标记同时需要位移与纵向缩放：统一挂到由平移、缩放组成的变换组上，
    ///     已有的变换组直接复用，避免打断进行中的动画；以标记中心为缩放原点，
    ///     上下边缘对称伸出相同的 halfHeight*(ScaleY-1)，动画把中心向运动反方向回移半个伸长量，
    ///     使运动前缘精确停在目标位置，伸长只朝后缘展开。
    /// </summary>
    private static (TranslateTransform Translate, ScaleTransform Scale) PrepareCheckTransforms(Border check)
    {
        return LeadingEdgeStretchTransforms.Prepare(check);
    }

    /// <summary>把选中标记的位移与缩放恢复到静止状态，动画被取消或控件卸载时调用。</summary>
    private void ResetCheckTransforms()
    {
        var check = RectCheckElement;
        switch (check.RenderTransform)
        {
            case TransformGroup:
                LeadingEdgeStretchTransforms.Reset(check);
                break;
            case ScaleTransform scale:
                scale.ScaleX = 1d;
                scale.ScaleY = 1d;
                break;
            case TranslateTransform translate:
                translate.X = 0d;
                translate.Y = 0d;
                break;
        }
    }

    private static void PrepareCheckBar(Border check)
    {
        const double height = 20d;
        check.Height = height;
        check.VerticalAlignment = VerticalAlignment.Center;
        check.Margin = new Thickness(-1d, 0d, 0d, 0d);
        check.CornerRadius = new CornerRadius(height * 0.5d);
    }

    private string CheckedForegroundKey => IsCompact ? "ColorBrush3" : "ColorBrush2";

    private string? _foregroundKey;
    private BindingExpressionBase? _foregroundBinding;

    private void ApplyCheckedForeground()
    {
        var key = Checked && Type is CheckType.RadioBox or CheckType.CheckBox
            ? CheckedForegroundKey
            : "ColorBrush1";
        if (_foregroundKey == key
            && _foregroundBinding is not null
            && ReferenceEquals(
                BindingOperations.GetBindingExpressionBase(this, ForegroundProperty),
                _foregroundBinding))
            return;

        _foregroundBinding = Bind(ForegroundProperty, new DynamicResourceExtension(key));
        _foregroundKey = key;
    }

    private void ExecuteCheckCommand()
    {
        var command = CheckCommand;
        if (_isExecutingCheckCommand
            || command is null
            || !command.CanExecute(CheckCommandParameter))
            return;
        _isExecutingCheckCommand = true;
        try
        {
            command.Execute(CheckCommandParameter);
        }
        finally
        {
            _isExecutingCheckCommand = false;
        }
    }

    #endregion

    #region 类型与按钮

    private void ApplyType(CheckType value)
    {
        _columnCheck.Width = new GridLength(
            value is CheckType.None or CheckType.Clickable
                ? IsCompact
                    ? 4d
                    : 2d
                : 6d);

        var isCheck = value is CheckType.RadioBox or CheckType.CheckBox;
        RectCheckElement.IsVisible = isCheck;
        if (!isCheck)
        {
            if (Checked)
                SetCheckedValue(false);
            RectCheckElement.Height = 0d;
            RectCheckElement.Opacity = 0d;
            RectCheckElement.RenderTransform = null;
            ApplyCheckedForeground();
        }
        else if (Checked)
        {
            RefreshCheckedVisual(true, false);
        }
        else
        {
            RectCheckElement.Height = 0d;
            RectCheckElement.Opacity = 0d;
        }

        UpdateInteractivity();
    }

    internal void SetDeferredButtons(Func<IEnumerable<MyIconButton>> create)
    {
        _deferredButtons = create;
    }

    private void SetButtons(IEnumerable<MyIconButton>? value)
    {
        if (buttonStack is not null)
        {
            PanBackElement.Children.Remove(buttonStack);
            buttonStack = null;
        }

        if (value is null)
        {
            ResetButtonPadding();
            return;
        }

        var buttons = value.ToList();
        switch (buttons.Count)
        {
            case 0:
            {
                ResetButtonPadding();
                return;
            }

            case 1:
            {
                var button = buttons[0];
                ConfigureButton(button, true);
                button.Opacity = 0d;
                button.IsHitTestVisible = false;
                button.IsTabStop = false;
                SetColumnSpan(button, 10);
                SetRowSpan(button, 10);
                PanBackElement.Children.Add(button);
                buttonStack = button;
                break;
            }

            default:
            {
                var stack = new StackPanel
                {
                    Opacity = 0d,
                    IsHitTestVisible = false,
                    Margin = new Thickness(0d, 0d, 5d, 0d),
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                };
                SetColumnSpan(stack, 10);
                SetRowSpan(stack, 10);
                foreach (var button in buttons)
                {
                    ConfigureButton(button, false);
                    button.IsTabStop = false;
                    stack.Children.Add(button);
                }

                PanBackElement.Children.Add(stack);
                buttonStack = stack;
                break;
            }
        }

        _columnPaddingRight.Width = new GridLength(MinPaddingRight);
        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    private static void ConfigureButton(MyIconButton button, bool withRightMargin)
    {
        if (double.IsNaN(button.Height))
            button.Height = 25d;
        if (double.IsNaN(button.Width))
            button.Width = 25d;
        button.Margin = withRightMargin
            ? new Thickness(0d, 0d, 5d, 0d)
            : default;
        button.HorizontalAlignment = HorizontalAlignment.Right;
        button.VerticalAlignment = VerticalAlignment.Center;
    }

    private void ResetButtonPadding()
    {
        _columnPaddingRight.Width = new GridLength(MinPaddingRight);
        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    private void SetButtonTabStops(bool enabled)
    {
        if (Buttons is null)
            return;
        foreach (var button in Buttons)
            button.IsTabStop = enabled;
    }

    #endregion

    #region 点击

    private void Button_MouseUp(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isMouseDown)
            return;
        if (IsInteractiveChild(e.Source))
        {
            ResetPointerState();
            return;
        }

        _isMouseDown = false;
        buttonStack?.IsHitTestVisible = true;
        PerformClick(e.KeyModifiers, e);
        e.Handled = true;
    }

    /// <summary>执行点击语义；鼠标释放、键盘 Enter/Space 与自动化调用共用。</summary>
    public void PerformClick(
        KeyModifiers modifiers = KeyModifiers.None,
        PointerReleasedEventArgs? pointerArgs = null)
    {
        if (!IsEffectivelyEnabled)
            return;
        LastClickKeyModifiers = modifiers;
        Click?.Invoke(this, pointerArgs);
        ExecuteCommand();
        if (HasCustomEvent)
            CustomEventService.Raise(this);

        switch (Type)
        {
            case CheckType.Clickable:
                LauncherCommon.Log("[Control] 按下单击列表项：" + Title);
                break;

            case CheckType.RadioBox:
                LauncherCommon.Log("[Control] 按下单选列表项：" + Title);
                if (!Checked)
                    SetChecked(true, true, true);
                break;

            case CheckType.CheckBox:
                LauncherCommon.Log("[Control] 按下复选列表项（" + !Checked + "）：" + Title);
                SetChecked(!Checked, true, true);
                break;

            case CheckType.None:
                break;

            default:
                throw new ArgumentOutOfRangeException();
        }

        RefreshColor(this, EventArgs.Empty);
    }

    private void Button_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        if (!IsInteractiveItem || IsInteractiveChild(e.Source))
            return;

        _isMouseDown = true;
        _showButtonsOnKeyboardFocus = false;
        buttonStack?.IsHitTestVisible = false;
        RefreshColor(this, EventArgs.Empty);
    }

    private void Button_MouseLeave(object? sender, PointerEventArgs e)
    {
        ResetPointerState();
    }

    internal void CancelPressState()
    {
        ResetPointerState();
    }

    private void ResetPointerState()
    {
        _isMouseDown = false;
        buttonStack?.IsHitTestVisible = true;
        _stateLast = null;
        RefreshColor(this, EventArgs.Empty);
    }

    private bool IsInteractiveChild(object? source)
    {
        if (source is not Visual visual)
            return false;

        for (var current = visual;
             current is not null && !ReferenceEquals(current, this);
             current = current.GetVisualParent())
            if (current is MyIconButton || ReferenceEquals(current, buttonStack))
                return true;

        return false;
    }

    private void ExecuteCommand()
    {
        var command = Command;
        if (_isCommandRunning || command is null || !command.CanExecute(CommandParameter))
            return;
        _isCommandRunning = true;
        try
        {
            command.Execute(CommandParameter);
        }
        finally
        {
            _isCommandRunning = false;
        }
    }

    #endregion

    #region 交互能力

    private bool IsInteractiveItem =>
        Type is CheckType.RadioBox or CheckType.CheckBox or CheckType.Clickable
        || Click is not null
        || Command is not null
        || CheckCommand is not null
        || HasCustomEvent;

    private void UpdateInteractivity()
    {
        var interactive =
            IsEffectivelyEnabled && IsVisible && IsHitTestVisible && IsInteractiveItem;

        Focusable = interactive;
        IsTabStop = interactive;
    }

    /// <summary>控件上是否配置了自定义事件（附加事件类型或事件集合）。</summary>
    private bool HasCustomEvent =>
        CustomEventService.GetEventType(this) != EventType.None
        || GetValue(CustomEventService.EventsProperty) is { Events.Count: > 0 };

    #endregion
}
