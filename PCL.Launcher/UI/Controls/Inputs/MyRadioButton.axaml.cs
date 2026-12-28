using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using PCL.UI.Controls.Common;
using SvgIconControl = PCL.UI.Controls.SvgIcon.SvgIcon;

namespace PCL.UI.Controls;

/// <summary>
///     单选按钮：圆角药丸 + 可选图标 + 文本，支持 <see cref="ColorState.White" /> /
///     <see cref="ColorState.Highlight" /> 两种配色、<see cref="GroupName" /> 分组互斥与
///     <see cref="Check" /> 事件。
///     勾选、悬停与按下状态经 新动画引擎 过渡；动画关闭时直接落到终值。
/// </summary>
public partial class MyRadioButton : UserControl
{
    public delegate void ChangeEventHandler(MyRadioButton sender, bool raiseByMouse);

    public delegate void CheckEventHandler(MyRadioButton sender, bool raiseByMouse);

    public delegate void PreviewClickEventHandler(object sender, RouteEventArgs e);

    public enum ColorState
    {
        White,
        Highlight
    }

    private const int AnimationTimeOfMouseIn = 90;
    private const int AnimationTimeOfMouseOut = 150;
    private const int AnimationTimeOfCheck = 120;
    private const int AnimationTimeOfPress = 60;

    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<MyRadioButton, string>(nameof(Text), string.Empty);

    public static readonly StyledProperty<Thickness> LabTextMarginProperty =
        AvaloniaProperty.Register<MyRadioButton, Thickness>(
            nameof(LabTextMargin),
            new Thickness(8d, 0d, 12d, 0d));

    public new static readonly StyledProperty<Thickness> PaddingProperty =
        AvaloniaProperty.Register<MyRadioButton, Thickness>(nameof(Padding));

    public static readonly StyledProperty<bool> CheckedProperty =
        AvaloniaProperty.Register<MyRadioButton, bool>(
            nameof(Checked),
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> UseExternalSelectionIndicatorProperty =
        AvaloniaProperty.Register<MyRadioButton, bool>(
            nameof(UseExternalSelectionIndicator));

    public static readonly StyledProperty<string?> GroupNameProperty =
        AvaloniaProperty.Register<MyRadioButton, string?>(nameof(GroupName));

    public static readonly StyledProperty<ICommand?> CheckCommandProperty =
        AvaloniaProperty.Register<MyRadioButton, ICommand?>(nameof(CheckCommand));

    public static readonly StyledProperty<object?> CheckCommandParameterProperty =
        AvaloniaProperty.Register<MyRadioButton, object?>(nameof(CheckCommandParameter));

    private static readonly Dictionary<object, List<WeakReference<MyRadioButton>>> GroupRegistry =
        new(GroupKeyComparer.Instance);

    private static readonly Lock GroupRegistryLock = new();

    // 基础

    public int Uuid = InputTheme.NewUuid();

    private bool _hasLegacyLogo;
    private bool _isExecutingCheckCommand;
    private bool _isMouseDown;
    private bool _isSettingChecked;
    private bool _isUserInteraction;
    private string _logo = string.Empty;
    private string _svgIcon = string.Empty;

    public MyRadioButton()
    {
        InitializeComponent();
        PanBackElement.Padding = Padding;
        RefreshLogoHostVisibility();
        ThemeRefreshWatcher.Watch(this, () => RefreshColor(false));

        Loaded += (_, _) =>
        {
            LabTextElement.Text = Text;
            UnregisterGroup(GroupName);
            RegisterGroup(GroupName);
        };

        Unloaded += (_, _) =>
        {
            UnregisterGroup(GroupName);
            StopAnimations();
        };

        PointerPressed += Radiobox_MouseDown;
        PointerReleased += Radiobox_MouseUp;
        PointerExited += Radiobox_MouseLeave;
        PointerEntered += Radiobox_MouseEnter;
        KeyboardActivation.Attach(this, PerformClick);
    }

    // 自定义属性

    public string Logo
    {
        get => _logo;
        set
        {
            _logo = value ?? string.Empty;
            _hasLegacyLogo = !string.IsNullOrWhiteSpace(_logo);
            if (ShapeLogoElement is null)
                return;
            ShapeLogoElement.Data = _hasLegacyLogo ? Geometry.Parse(_logo) : null;
            UpdateIconVisibility();
            RefreshLogoHostVisibility();
            RefreshColor();
        }
    }

    public string SvgIcon
    {
        get => _svgIcon;
        set
        {
            value ??= string.Empty;
            if (value == _svgIcon)
                return;
            _svgIcon = value;
            if (ShapeSvgIconElement is null)
                return;
            ShapeSvgIconElement.Icon = _svgIcon;
            ApplyLogoScale();
            UpdateIconVisibility();
            RefreshLogoHostVisibility();
            RefreshColor();
        }
    }

    private bool IsUsingSvgIcon => !string.IsNullOrWhiteSpace(_svgIcon);

    private double EffectiveLogoScale => IsUsingSvgIcon ? 1d : LogoScale;

    private bool HasAnyIcon => IsUsingSvgIcon || _hasLegacyLogo;

    public double LogoScale
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            ApplyLogoScale();
        }
    } = 1d;

    public bool Checked
    {
        get => GetValue(CheckedProperty);
        set => SetChecked(value, false, true);
    }

    public bool UseExternalSelectionIndicator
    {
        get => GetValue(UseExternalSelectionIndicatorProperty);
        set => SetValue(UseExternalSelectionIndicatorProperty, value);
    }

    public string? GroupName
    {
        get => GetValue(GroupNameProperty);
        set => SetValue(GroupNameProperty, value);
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

    public InlineCollection Inlines => LabText.Inlines!;

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Thickness LabTextMargin
    {
        get => GetValue(LabTextMarginProperty);
        set => SetValue(LabTextMarginProperty, value);
    }

    public new Thickness Padding
    {
        get => GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    public ColorState ColorType
    {
        get;
        set
        {
            if (field == value)
                return;
            field = value;
            RefreshColor();
        }
    } = ColorState.White;

    private string BackgroundKey => InputAnimation.Key("MyRadioButton Background", Uuid);
    private string TextColorKey => InputAnimation.Key("MyRadioButton TextColor", Uuid);
    private string LogoColorKey => InputAnimation.Key("MyRadioButton LogoColor", Uuid);
    private string SvgColorKey => InputAnimation.Key("MyRadioButton SvgColor", Uuid);

    /// <summary>
    ///     文本宿主，供内联文本与排版微调使用。
    /// </summary>
    public TextBlock LabText => LabTextElement;

    private void StopAnimations()
    {
        InputAnimation.Stop(BackgroundKey, TextColorKey, LogoColorKey, SvgColorKey);
    }

    /// <summary>执行选中语义；键盘 Enter/Space 与自动化调用共用。</summary>
    public void PerformClick()
    {
        if (!IsEffectivelyEnabled || Checked) return;
        SetChecked(true, true, true);
    }

    public event CheckEventHandler? Check;

    public event PreviewClickEventHandler? PreviewClick;

    /// <summary>
    ///     手动设置 Checked 属性。
    /// </summary>
    /// <param name="value">新的 Checked 属性。</param>
    /// <param name="raiseByMouse">是否由用户引发。</param>
    /// <param name="anime">是否播放配色过渡；批量取消选中时传 <c>false</c> 直接落到终值。</param>
    public void SetChecked(bool value, bool raiseByMouse, bool anime)
    {
        try
        {
            // 自定义属性基础

            var isChanged = Checked != value;
            _isUserInteraction = raiseByMouse;
            try
            {
                if (isChanged)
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

                // 保证只有一个单选框选中

                if (Parent is null && string.IsNullOrEmpty(GroupName))
                    return;
                EnsureSingleChecked();

                // 更改外观

                if (!isChanged)
                    return;
                RefreshColor(anime);

                // 触发事件
                if (Checked)
                    Check?.Invoke(this, raiseByMouse);
                CustomEventService.Raise(this);
            }
            finally
            {
                _isUserInteraction = false;
            }
        }
        catch (Exception ex)
        {
            InputTheme.LogDebug(ex, "单选按钮勾选改变错误");
        }
    }

    private void EnsureSingleChecked()
    {
        if (!string.IsNullOrEmpty(GroupName))
        {
            if (!Checked)
                return;
            foreach (var radioButton in GetGroupMembers(GroupName)
                         .Where(radioButton => !ReferenceEquals(radioButton, this)))
                radioButton.SetChecked(false, false, false);
            return;
        }

        if (Parent is not Panel parentPanel)
            return;

        var radioButtonList = new List<MyRadioButton>();
        var checkedCount = 0;

        foreach (var control in parentPanel.Children)
            if (control is MyRadioButton radioButton)
            {
                radioButtonList.Add(radioButton);
                if (radioButton.Checked)
                    checkedCount += 1;
            }

        switch (checkedCount)
        {
            case 0:
                if (radioButtonList.Count > 0)
                    radioButtonList[0].Checked = true;
                break;
            case > 1 when Checked:
                foreach (var radioButton in radioButtonList.Where(radioButton =>
                             radioButton.Checked && !ReferenceEquals(radioButton, this)))
                    radioButton.Checked = false;
                break;
            case > 1:
            {
                var firstChecked = false;
                foreach (var radioButton in
                         radioButtonList.Where(radioButton => radioButton.Checked))
                    if (firstChecked)
                        radioButton.Checked = false;
                    else
                        firstChecked = true;

                break;
            }
        }
    }

    private void RegisterGroup(string? groupName)
    {
        if (string.IsNullOrEmpty(groupName))
            return;
        lock (GroupRegistryLock)
        {
            if (!GroupRegistry.TryGetValue(groupName, out var members))
            {
                members = [];
                GroupRegistry[groupName] = members;
            }

            members.RemoveAll(reference =>
                !reference.TryGetTarget(out var target) || ReferenceEquals(target, this));
            members.Add(new WeakReference<MyRadioButton>(this));
        }

        if (Checked)
            EnsureSingleChecked();
    }

    private void UnregisterGroup(string? groupName)
    {
        if (string.IsNullOrEmpty(groupName))
            return;
        lock (GroupRegistryLock)
        {
            if (!GroupRegistry.TryGetValue(groupName, out var members))
                return;
            members.RemoveAll(reference =>
                !reference.TryGetTarget(out var target) || ReferenceEquals(target, this));
            if (members.Count == 0)
                GroupRegistry.Remove(groupName);
        }
    }

    private static List<MyRadioButton> GetGroupMembers(string groupName)
    {
        var radioButtons = new List<MyRadioButton>();
        lock (GroupRegistryLock)
        {
            if (!GroupRegistry.TryGetValue(groupName, out var members))
                return radioButtons;
            members.RemoveAll(reference => !reference.TryGetTarget(out _));
            if (members.Count == 0)
            {
                GroupRegistry.Remove(groupName);
                return radioButtons;
            }

            foreach (var reference in members)
                if (reference.TryGetTarget(out var target))
                    radioButtons.Add(target);
        }

        return radioButtons;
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

    // 点击事件

    private void Radiobox_MouseUp(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left)
            return;
        if (Checked)
            return;
        if (!_isMouseDown)
            return;

        _isMouseDown = false;
        var args = new RouteEventArgs(true);
        PreviewClick?.Invoke(this, args);
        if (args.handled)
            return;
        SetChecked(true, true, true);
    }

    private void Radiobox_MouseDown(object? sender, PointerPressedEventArgs e)
    {
        if (Checked)
            return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _isMouseDown = true;
        RefreshColor();
    }

    private void Radiobox_MouseLeave(object? sender, PointerEventArgs e)
    {
        _isMouseDown = false;
        RefreshColor();
    }

    private void Radiobox_MouseEnter(object? sender, PointerEventArgs e)
    {
        RefreshColor();
    }

    // 外观

    private void ApplyLogoScale()
    {
        if (LogoHostElement is not { } host)
            return;

        var scale = EffectiveLogoScale;
        if (host.RenderTransform is ScaleTransform transform)
        {
            if (transform.ScaleX != scale) transform.ScaleX = scale;
            if (transform.ScaleY != scale) transform.ScaleY = scale;
        }
        else
        {
            host.RenderTransform = new ScaleTransform(scale, scale);
        }
    }

    private void UpdateIconVisibility()
    {
        if (ShapeLogoElement is null || ShapeSvgIconElement is null)
            return;

        ShapeSvgIconElement.IsVisible = IsUsingSvgIcon;
        ShapeLogoElement.IsVisible = !IsUsingSvgIcon && _hasLegacyLogo;
    }

    private void RefreshLogoHostVisibility()
    {
        if (LogoHostElement is null || LabTextElement is null)
            return;

        LogoHostElement.IsVisible = HasAnyIcon;
        LogoHostElement.Width = HasAnyIcon ? 16d : 0d;
        LogoHostElement.Height = 16d;
        LogoHostElement.Margin = HasAnyIcon ? new Thickness(12d, 0d, 0d, 0d) : default;
        var textMargin = LabTextMargin;
        LabTextElement.Margin = HasAnyIcon || IsSet(LabTextMarginProperty)
            ? textMargin
            : new Thickness(
                Math.Max(textMargin.Left, textMargin.Right),
                textMargin.Top,
                Math.Max(textMargin.Left, textMargin.Right),
                textMargin.Bottom);
    }

    /// <summary>
    ///     供主题切换或外部主题服务调用，重新计算当前状态的配色。
    /// </summary>
    public void RefreshMyRadioButtonColor()
    {
        RefreshColor();
    }

    /// <summary>
    ///     重新计算当前状态的底色与前景色。
    /// </summary>
    /// <param name="animate">是否播放配色过渡；首次挂载或外部强制刷新时传 <c>false</c>。</param>
    /// <param name="overrideTime">覆盖过渡时长（毫秒）；深浅色切换时传入统一的主题过渡时长。</param>
    private void RefreshColor(bool animate = true, int? overrideTime = null)
    {
        try
        {
            if (PanBackElement is null || LabTextElement is null || !this.IsAttachedToVisualTree())
                return;

            var accent = InputTheme.ColorOf(
                this,
                "ColorObject3",
                InputTheme.ColorOf(InputTheme.Accent(this), Colors.DodgerBlue));
            var semiTransparent = InputTheme.ColorOf(
                this,
                InputTheme.SemiTransparentKey,
                Colors.Transparent);
            var pressTint = InputTheme.ColorOf(
                this,
                "ColorObject8",
                InputTheme.ColorOf(InputTheme.ItemChecked(this), Colors.AliceBlue));

            Color background;
            Color foreground;
            int time;

            if (ColorType == ColorState.White)
            {
                foreground = Colors.White;
                if (Checked)
                {
                    background = UseExternalSelectionIndicator
                        ? Colors.Transparent
                        : Colors.White;
                    foreground = accent;
                    time = AnimationTimeOfCheck;
                }
                else if (_isMouseDown)
                {
                    background = WithAlpha(pressTint, 0x78);
                    time = AnimationTimeOfPress;
                }
                else if (IsPointerOver)
                {
                    background = WithAlpha(pressTint, 0x32);
                    time = AnimationTimeOfMouseIn;
                }
                else
                {
                    background = UseExternalSelectionIndicator
                        ? Colors.Transparent
                        : semiTransparent;
                    time = AnimationTimeOfMouseOut;
                }
            }
            else
            {
                foreground = accent;
                if (Checked)
                {
                    background = accent;
                    foreground = Colors.White;
                    time = AnimationTimeOfCheck;
                }
                else if (_isMouseDown)
                {
                    background = InputTheme.ColorOf(
                        this,
                        "ColorBrush6",
                        InputTheme.ColorOf(InputTheme.AccentLight(this), Colors.AliceBlue));
                    time = AnimationTimeOfMouseIn;
                }
                else if (IsPointerOver)
                {
                    background = InputTheme.ColorOf(
                        InputTheme.AccentLight(this),
                        Colors.AliceBlue);
                    time = AnimationTimeOfMouseIn;
                }
                else
                {
                    background = semiTransparent;
                    time = AnimationTimeOfMouseOut;
                }
            }

            if (UseExternalSelectionIndicator)
            {
                var alpha = Checked ? 0 : _isMouseDown ? 0x78 : IsPointerOver ? 0x32 : 0;
                background = WithAlpha(ColorType == ColorState.White ? Colors.White : accent, (byte)alpha);
            }

            time = overrideTime ?? time;
            var effective = animate && InputAnimation.CanAnimate(this);

            InputAnimation.ColorLiteral(
                PanBackElement,
                Border.BackgroundProperty,
                background,
                time,
                BackgroundKey,
                effective);
            InputAnimation.ColorLiteral(
                LabTextElement,
                TextBlock.ForegroundProperty,
                foreground,
                time,
                TextColorKey,
                effective);
            InputAnimation.ColorLiteral(
                ShapeLogoElement,
                Shape.FillProperty,
                foreground,
                time,
                LogoColorKey,
                effective);
            InputAnimation.ColorLiteral(
                ShapeSvgIconElement,
                SvgIconControl.IconBrushProperty,
                foreground,
                time,
                SvgColorKey,
                effective);
        }
        catch (Exception ex)
        {
            InputTheme.LogDebug(ex, "刷新单选按钮颜色出错");
        }
    }

    private static Color WithAlpha(Color color, byte alpha)
    {
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    // 属性变更处理

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == CheckedProperty)
        {
            if (!_isSettingChecked)
            {
                EnsureSingleChecked();
                RefreshColor();
            }

            if (_isUserInteraction)
                ExecuteCheckCommand();
        }
        else if (change.Property == GroupNameProperty)
        {
            if (!IsLoaded)
                return;
            UnregisterGroup(change.OldValue as string);
            RegisterGroup(change.NewValue as string);
        }
        else if (change.Property == TextProperty)
        {
            LabTextElement?.Text = change.NewValue as string ?? string.Empty;
        }
        else if (change.Property == LabTextMarginProperty)
        {
            RefreshLogoHostVisibility();
        }
        else if (change.Property == PaddingProperty)
        {
            if (PanBackElement is not null && change.NewValue is Thickness padding)
                PanBackElement.Padding = padding;
        }
        else if (change.Property == UseExternalSelectionIndicatorProperty)
        {
            RefreshColor();
        }
    }

    // 主题

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        ApplyLogoScale();
        UpdateIconVisibility();
        RefreshLogoHostVisibility();
        RefreshColor(false);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshColor(true, ThemeTransition.DurationMilliseconds);
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new PclToggleAutomationPeer(
            this,
            () => Checked,
            PerformClick,
            () => Text,
            AutomationControlType.RadioButton);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Up or Key.Right or Key.Down)
        {
            var members = string.IsNullOrEmpty(GroupName)
                ? Parent is Panel panel
                    ? panel
                        .Children.OfType<MyRadioButton>()
                        .Where(x => x is { IsEffectivelyEnabled: true, IsVisible: true })
                        .ToList()
                    : []
                :
                [
                    .. GetGroupMembers(GroupName)
                        .Where(x => x is { IsEffectivelyEnabled: true, IsVisible: true })
                ];
            if (members.Count > 1)
            {
                var index = members.IndexOf(this);
                var delta = e.Key is Key.Left or Key.Up ? -1 : 1;
                var next = members[(index + delta + members.Count) % members.Count];
                next.SetChecked(true, true, true);
                next.Focus();
                e.Handled = true;
                return;
            }
        }

        base.OnKeyDown(e);
    }

    #region 分组

    private sealed class GroupKeyComparer : IEqualityComparer<object>
    {
        public static readonly GroupKeyComparer Instance = new();

        public new bool Equals(object? x, object? y)
        {
            return x is string groupNameX && y is string groupNameY
                ? string.Equals(groupNameX, groupNameY, StringComparison.Ordinal)
                : ReferenceEquals(x, y);
        }

        public int GetHashCode(object obj)
        {
            return obj is string groupName
                ? StringComparer.Ordinal.GetHashCode(groupName)
                : RuntimeHelpers.GetHashCode(obj);
        }
    }

    #endregion
}
