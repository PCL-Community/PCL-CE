using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using FluentValidation;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.UI.Theme;
using Path = Avalonia.Controls.Shapes.Path;

namespace PCL.UI.Controls;

/// <summary>
///     下拉框：在 <see cref="ComboBox" /> 模板上补充主题配色、可编辑文本校验与下拉宽度控制。
///     保留 <see cref="HintText" />（映射 <see cref="ComboBox.PlaceholderText" />）、
///     <see cref="DropDownWidthSync" />、<see cref="TextChanged" /> 事件与
///     “可编辑文本与选项不一致时取消选中”的修正；可编辑文本由 <see cref="MyTextBox" /> 承载，
///     通过 <see cref="ValidateRules" /> 参与校验并显示错误文本。
///     前景/背景色经 新动画引擎 过渡；动画关闭时直接落到终值。
/// </summary>
public class MyComboBox : ComboBox
{
    public delegate void TextChangedEventHandler(object sender, TextChangedEventArgs e);

    public static readonly StyledProperty<string> HintTextProperty =
        AvaloniaProperty.Register<MyComboBox, string>(nameof(HintText), string.Empty);

    // 基础

    public int Uuid = InputTheme.NewUuid();

    private ContentPresenter? _contentPresenter;
    private Path? _dropDownGlyph;
    private TextBox? _editableTextBox;
    private Grid? _editorPanel;
    private IDisposable? _editorTextBinding;

    // 键盘导航标记：下拉列表展开后由方向键等按键置位，指针进入列表或按下鼠标时清除。

    // 鼠标按下接口
    private bool _isMouseDown;

    // 修复：下拉框文本修改后，依然误认为还选择着此前的选项
    private bool _isTextChanging;

    // 最近一次输入来自键盘还是指针，用于决定下拉列表展开时的高亮来源。
    private bool _lastInputFromKeyboard;

    private Popup? _popup;
    private Control? _popupContent;
    private DropDownRevealPanel? _revealPanel;
    private bool _dropDownAnimating;
    private bool _dropDownClosing;
    private bool _allowDropDownClose;
    private bool _hostWindowClosing;
    private Window? _hostWindow;
    private int _dropDownAnimationGeneration;
    private EventHandler<CancelEventArgs>? _popupClosingHandler;
    private TopLevel? _popupOpacitySource;
    private double _realWidth = double.NaN;
    private Collection<IValidator<string>> _validateRules = [];

    public MyComboBox()
    {
        DropDownOpened += MyComboBox_DropDownOpened;
        DropDownClosed += MyComboBox_DropDownClosed;
        SelectionChanged += MyComboBox_SelectionChanged;
        PointerPressed += (_, e) =>
        {
            NotifyPointerActivity();
            _isMouseDown = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
            RefreshColor();
        };
        PointerReleased += (_, _) =>
        {
            _isMouseDown = false;
            RefreshColor();
        };
        PointerEntered += (_, _) => RefreshColor();
        PointerExited += (_, _) =>
        {
            _isMouseDown = false;
            RefreshColor();
        };
        GotFocus += (_, _) => RefreshColor();
        LostFocus += (_, _) => RefreshColor();
        Unloaded += (_, _) => StopAnimations();
    }

    private string ForegroundKey => InputAnimation.Key("MyComboBox Foreground", Uuid);
    private string BackgroundKey => InputAnimation.Key("MyComboBox Background", Uuid);

    private string EditableForegroundKey =>
        InputAnimation.Key("MyComboBox EditableForeground", Uuid);

    private string GlyphKey => InputAnimation.Key("MyComboBox Glyph", Uuid);

    private string DropDownHeightKey => InputAnimation.Key("MyComboBox DropDownHeight", Uuid);

    /// <summary>下拉框向下展开的时长（毫秒），与默认 <see cref="SmoothSpringEasing" /> 的归一化物理时长一致。</summary>
    internal const int DropDownExpandDurationMilliseconds = (int)(SmoothSpringEasing.DefaultDurationSeconds * 1000d);

    /// <summary>下拉框向上折叠的时长（毫秒），使用普通缓动曲线，比展开的弹簧更短促。</summary>
    internal const int DropDownCollapseDurationMilliseconds = 180;

    /// <summary>
    ///     Avalonia 的 <see cref="Popup.Closing" /> 是 internal 事件，但它是选项点击、点击外部、Esc/F4、失焦等所有关闭路径
    ///     唯一统一的拦截点。这里反射取得事件访问器用于延迟真正关闭以播放折叠动画；若未来版本不再提供该事件，
    ///     订阅会静默失败并退回直接关闭，不影响下拉框本身。
    /// </summary>
    private static readonly EventInfo? PopupClosingEvent =
        typeof(Popup).GetEvent("Closing", BindingFlags.Instance | BindingFlags.NonPublic);

    // 自定义属性

    /// <summary>
    ///     输入提示文本；可编辑模式下同步到内部文本框的占位提示。
    /// </summary>
    public string HintText
    {
        get => GetValue(HintTextProperty);
        set => SetValue(HintTextProperty, value);
    }

    /// <summary>
    ///     下拉列表展开时是否把控件宽度同步到 Popup；关闭时 Popup 至少与控件同宽。
    /// </summary>
    public bool DropDownWidthSync { get; set; } = true;

    /// <summary>
    ///     可编辑文本的校验规则；模板就绪后转发给内部 MyTextBox，由它执行校验并显示错误文本。
    /// </summary>
    public Collection<IValidator<string>> ValidateRules
    {
        get => _validateRules;
        set
        {
            _validateRules = value ?? [];
            if (_editableTextBox is MyTextBox editable)
                editable.ValidateRules = _validateRules;
        }
    }

    /// <summary>
    ///     模板中的可编辑文本框；模板未就绪或不是 MyTextBox 时为 <c>null</c>。
    /// </summary>
    public MyTextBox? EditableTextBox => _editableTextBox as MyTextBox;

    /// <summary>
    ///     可编辑文本是否通过校验；不可编辑或模板未就绪时视为通过。
    /// </summary>
    public bool IsValidated =>
        !IsEditable || _editableTextBox is not MyTextBox editable || editable.IsValidated;

    /// <summary>
    ///     可编辑文本的校验结果；没有错误或不可编辑时为空字符串。
    /// </summary>
    public string ValidateResult =>
        IsEditable && _editableTextBox is MyTextBox editable
            ? editable.ValidateResult
            : string.Empty;

    /// <summary>
    ///     当前是否由键盘导航决定列表项高亮。
    ///     Avalonia 的 <see cref="ComboBoxItem" /> 没有 WPF 的 IsHighlighted，
    ///     这里用焦点（键盘）与指针状态近似：键盘模式下高亮跟随焦点项，指针模式下跟随悬停项。
    /// </summary>
    internal bool IsKeyboardNavigation { get; private set; }

    /// <summary>
    ///     模板中的内容宿主；模板未就绪时为 <c>null</c>。
    /// </summary>
    public ContentPresenter? ContentPresenter =>
        _contentPresenter ??=
            this.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();

    private void StopAnimations()
    {
        InputAnimation.Stop(ForegroundKey, BackgroundKey, EditableForegroundKey, GlyphKey);
        ResetDropDownAnimation(closePendingDropDown: true);
    }

    private void RefreshGlyphRotation(bool animate)
    {
        if (_dropDownGlyph?.RenderTransform is not RotateTransform rotate)
            return;

        var target = IsDropDownOpen ? 180d : 0d;
        if (!animate || !InputAnimation.CanAnimate(this))
        {
            AnimationService.CancelAnimationByName(GlyphKey);
            rotate.Angle = target;
            return;
        }

        AnimationService.Run(
            new RotateTransformAnimation(
                _dropDownGlyph,
                target - rotate.Angle,
                200,
                ease: new FluentEaseOut(
                    EasePower.Strong)),
            GlyphKey);
    }

    /// <summary>
    ///     重新执行可编辑文本的校验；不可编辑时不执行。
    /// </summary>
    public void Validate()
    {
        if (IsEditable)
            (_editableTextBox as MyTextBox)?.Validate();
    }

    /// <summary>
    ///     下拉框文本改变（可编辑模式下由内部文本框转发）。
    /// </summary>
    public event TextChangedEventHandler? TextChanged;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        if (_editableTextBox is not null)
        {
            _editableTextBox.TextChanged -= EditableTextBox_TextChanged;
            _editableTextBox.GotFocus -= EditableTextBox_GotFocus;
            _editableTextBox.RemoveHandler(
                PointerPressedEvent,
                (EventHandler<PointerPressedEventArgs>)EditableTextBox_PointerPressed);
            _editableTextBox = null;
            _editorTextBinding?.Dispose();
            _editorTextBinding = null;
        }

        var editor = e.NameScope.Find("PART_EditableTextBox") as TextBox;
        var popup = e.NameScope.Get<Popup>("PART_Popup");
        _editorPanel = editor is null ? e.NameScope.Find<Grid>("PART_EditorPanel") : null;
        if (IsEditable && _editorPanel is not null)
            editor = CreateEditor(_editorPanel, popup);
        else
            base.OnApplyTemplate(e);

        // 用非泛型查找再转换：泛型 Find<T> 在模板部件类型不匹配时会抛异常（Avalonia 12 行为），
        // 这里改为安全回退，避免模板与代码类型不一致时直接让整个界面线程崩溃。
        _contentPresenter = e.NameScope.Find("PART_ContentPresenter") as ContentPresenter
            ?? this.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault();
        // 模板重套前先收尾旧的动画与事件订阅，并解除旧 Popup 的放置监听。
        ResetDropDownAnimation(closePendingDropDown: true);
        if (_popup is not null)
        {
            DetachPopupClosing();
            _popup.Opened -= Popup_Opened;
            _popup.Closed -= Popup_Closed;
        }
        DetachPopup();
        _popup = popup;
        _popup.OverlayInputPassThroughElement = this;
        _popup.Opened += Popup_Opened;
        _popup.Closed += Popup_Closed;
        AttachPopupClosing();
        _revealPanel = e.NameScope.Find<DropDownRevealPanel>("PanPopup");
        _dropDownGlyph = e.NameScope.Find<Path>("DropDownGlyph");
        RefreshGlyphRotation(false);
        if (editor is not null) AttachEditor(editor);
    }

    private MyTextBox CreateEditor(Grid panel, Popup popup)
    {
        var editor = new MyTextBox
        {
            Name = "PART_EditableTextBox",
            Margin = new Thickness(0d, 0d, 21.5d, 0d),
            Padding = default,
            Background = Brushes.Transparent,
            BorderThickness = default,
            VerticalAlignment = VerticalAlignment.Center,
            HasBackground = false
        };
        _editorTextBinding = editor.Bind(TextBox.TextProperty, this[!!TextProperty]);
        var popupIndex = panel.Children.IndexOf(popup);
        panel.Children.Insert(popupIndex < 0 ? panel.Children.Count : popupIndex, editor);

        var scope = new NameScope();
        scope.Register("PART_Popup", popup);
        scope.Register("PART_EditableTextBox", editor);
        scope.Complete();
        base.OnApplyTemplate(new TemplateAppliedEventArgs(scope));
        return editor;
    }

    private void AttachEditor(TextBox editor)
    {
        _editableTextBox = editor;
        try
        {
            if (_editableTextBox is MyTextBox editable)
            {
                // 可编辑文本框由 MyTextBox 承担：外壳配色交给组合框，校验规则与错误层沿用 MyTextBox。
                editable.HasBackground = false;
                editable.BorderThickness = new Thickness(0d);
                editable.HintText = HintText;
                editable.ValidateRules = ValidateRules;
            }

            _editableTextBox.TextChanged += EditableTextBox_TextChanged;
            _editableTextBox.GotFocus += EditableTextBox_GotFocus;
            _editableTextBox.AddHandler(
                PointerPressedEvent,
                (EventHandler<PointerPressedEventArgs>)EditableTextBox_PointerPressed,
                RoutingStrategies.Tunnel);
            _editableTextBox.Tag = Tag;
            _editableTextBox.PlaceholderText = HintText;
            _editableTextBox.CaretBrush = InputTheme.TextSecondary(this);

            if (!string.IsNullOrEmpty(Text))
                _editableTextBox.Text = Text;
        }
        catch (Exception ex)
        {
            InputTheme.LogDebug(ex, $"初始化可编辑文本框失败（{Name ?? ""}）");
        }
    }

    // 状态配色

    /// <summary>
    ///     重新计算当前状态的前景/背景色。
    /// </summary>
    /// <param name="overrideTime">覆盖过渡时长（毫秒）；深浅色切换时传入统一的主题过渡时长。</param>
    public void RefreshColor(bool animate = true, int? overrideTime = null)
    {
        string foregroundKey;
        IBrush foregroundFallback;
        string backgroundKey;
        IBrush backgroundFallback;
        int time;

        if (IsEffectivelyEnabled)
        {
            if (_isMouseDown
                || IsDropDownOpen
                || (IsEditable && _editableTextBox?.IsFocused == true))
            {
                foregroundKey = InputTheme.AccentKey;
                foregroundFallback = InputTheme.Accent(this);
                backgroundKey = InputTheme.AccentLightKey;
                backgroundFallback = InputTheme.AccentLight(this);
                time = 10;
            }
            else if (IsPointerOver)
            {
                foregroundKey = InputTheme.AccentHoverKey;
                foregroundFallback = InputTheme.AccentHover(this);
                backgroundKey = InputTheme.AccentLightKey;
                backgroundFallback = InputTheme.AccentLight(this);
                time = 100;
            }
            else
            {
                foregroundKey = InputTheme.IdleBorderKey;
                foregroundFallback = InputTheme.IdleBorder(this);
                backgroundKey = InputTheme.IdleBackgroundKey;
                backgroundFallback = InputTheme.IdleBackground(this);
                time = 100;
            }
        }
        else
        {
            foregroundKey = InputTheme.DisabledBorderKey;
            foregroundFallback = InputTheme.TextSecondary(this);
            backgroundKey = InputTheme.DisabledBackgroundKey;
            backgroundFallback = InputTheme.DisabledBackground(this);
            time = 200;
        }

        time = overrideTime ?? time;

        InputAnimation.Color(
            this,
            ForegroundProperty,
            foregroundKey,
            foregroundFallback,
            time,
            ForegroundKey,
            animate);
        InputAnimation.Color(
            this,
            BackgroundProperty,
            backgroundKey,
            backgroundFallback,
            time,
            BackgroundKey,
            animate);

        // MyTextBox 自行维护前景色，避免两套颜色过渡互相覆盖
        if (_editableTextBox is not null && _editableTextBox is not MyTextBox)
            InputAnimation.Color(
                _editableTextBox,
                ForegroundProperty,
                foregroundKey,
                foregroundFallback,
                time,
                EditableForegroundKey,
                animate);
    }

    private void MyComboBox_DropDownOpened(object? sender, EventArgs e)
    {
        _realWidth = Width;
        if (DropDownWidthSync && !double.IsNaN(Bounds.Width) && Bounds.Width > 0d)
            Width = Bounds.Width;

        // 不同步宽度时，Popup 至少与控件同宽。
        if (_popup is not null && !double.IsNaN(Bounds.Width))
            _popup.MinWidth = DropDownWidthSync ? 0d : Bounds.Width;

        if (IsEditable)
            _editableTextBox?.SelectAll();

        // 由键盘打开时直接采用键盘高亮，由指针打开时采用悬停高亮。
        SetKeyboardNavigation(_lastInputFromKeyboard);

        AttachPopup();
        RefreshColor();
    }

    private void MyComboBox_DropDownClosed(object? sender, EventArgs e)
    {
        Width = _realWidth;
        SetKeyboardNavigation(false);
        DetachPopup();
        RefreshColor();
    }

    // 下拉列表展开与折叠动画

    /// <summary>
    ///     下拉列表展开时把 <c>PanPopup</c> 的 <see cref="DropDownRevealPanel.RevealFactor" /> 从 0 动画到 1；
    ///     面板量测出的布局高度逐帧变化，Popup 宿主据此每帧调整真实窗口的高度，窗口下边缘随列表一起向下生长，
    ///     弹簧末段越过 1 时窗口下缘略微外扩再收回。内容始终按自然高度排版和滚动，不被压缩重排。
    ///     折叠时会先拦截弹窗关闭，把高度用普通缓动收回 0 后再真正关闭；取消、关闭或卸载时立即恢复完整状态。
    /// </summary>
    private void Popup_Opened(object? sender, EventArgs e)
    {
        ResetDropDownAnimation();
        _hostWindowClosing = false;
        if (_revealPanel is null)
            return;
        if (!InputAnimation.CanAnimate(this))
            return;

        // Opened 在弹出宿主首次布局与显示之后触发，此时面板已按完整状态量测过，自然高度可用。
        var naturalHeight = _revealPanel.NaturalHeight;
        if (!double.IsFinite(naturalHeight) || naturalHeight <= 0d)
        {
            naturalHeight = _revealPanel.Bounds.Height;
            if (!double.IsFinite(naturalHeight) || naturalHeight <= 0d)
                return;
        }

        _dropDownAnimating = true;
        _revealPanel.RevealFactor = 0d;
        var generation = ++_dropDownAnimationGeneration;
        AnimationService.Run(
            new DropDownRevealAnimation(this, _revealPanel, DropDownExpandDurationMilliseconds, 0d, generation),
            DropDownHeightKey);
    }

    private void Popup_Closed(object? sender, EventArgs e)
    {
        ResetDropDownAnimation();
    }

    /// <summary>
    ///     弹窗即将关闭时先拦下来播放折叠动画，动画结束后再由 <see cref="CompleteDropDownClose" /> 放行；
    ///     动画不可用或已在折叠中则不再重复启动。真正需要立即关闭的场合通过 <c>_allowDropDownClose</c> 放行。
    /// </summary>
    private void Popup_Closing(object? sender, CancelEventArgs e)
    {
        if (_allowDropDownClose || _hostWindowClosing || _revealPanel is null)
            return;
        if (_dropDownClosing)
        {
            e.Cancel = true;
            return;
        }
        if (!InputAnimation.CanAnimate(this))
            return;

        // 展开到一半就被关闭时，从当前露出的高度接着收回；回弹段则从当前略高于自然高度的位置收回。
        var startFactor = Math.Clamp(_revealPanel.RevealFactor, 0d, SmoothSpringEasing.DefaultOvershootFactor);
        if (startFactor <= 0.001d)
            return; // 还完全没露出来，直接关闭即可，不必空等一段从 0 到 0 的动画。
        e.Cancel = true;
        _dropDownAnimating = true;
        _dropDownClosing = true;
        var generation = ++_dropDownAnimationGeneration;
        AnimationService.Run(
            new DropDownCollapseAnimation(this, _revealPanel, startFactor, DropDownCollapseDurationMilliseconds, generation),
            DropDownHeightKey);
    }

    /// <summary>折叠动画结束时放行真正的弹窗关闭；Closed 回调里会复位到自然高度供下次展开使用。</summary>
    private void CompleteDropDownClose()
    {
        if (_popup is null)
        {
            if (_revealPanel is not null)
                _revealPanel.RevealFactor = 1d;
            return;
        }

        _allowDropDownClose = true;
        try
        {
            _popup.Close();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", "折叠动画结束后关闭下拉弹窗失败");
        }
        finally
        {
            _allowDropDownClose = false;
        }
    }

    /// <summary>展开到一半被关闭后重新打开时，从当前高度继续向上展开，避免先塌回 0 再重来。</summary>
    private void ResumeDropDownExpand()
    {
        if (_revealPanel is null)
            return;

        var fromFactor = Math.Clamp(_revealPanel.RevealFactor, 0d, 1d);
        _dropDownAnimating = true;
        _dropDownClosing = false;
        var generation = ++_dropDownAnimationGeneration;
        AnimationService.Run(
            new DropDownRevealAnimation(this, _revealPanel, DropDownExpandDurationMilliseconds, fromFactor, generation),
            DropDownHeightKey);
    }

    private void AttachPopupClosing()
    {
        if (_popup is null || _popupClosingHandler is not null)
            return;

        var addMethod = PopupClosingEvent?.GetAddMethod(true);
        if (addMethod is null)
            return;

        var handler = new EventHandler<CancelEventArgs>(Popup_Closing);
        try
        {
            addMethod.Invoke(_popup, new object?[] { handler });
            _popupClosingHandler = handler;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", "无法订阅下拉弹窗的关闭前事件，折叠动画将不生效");
        }
    }

    private void DetachPopupClosing()
    {
        if (_popup is null || _popupClosingHandler is null)
            return;

        var removeMethod = PopupClosingEvent?.GetRemoveMethod(true);
        try
        {
            removeMethod?.Invoke(_popup, new object?[] { _popupClosingHandler });
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", "无法取消订阅下拉弹窗的关闭前事件");
        }
        finally
        {
            _popupClosingHandler = null;
        }
    }

    /// <summary>
    ///     取消高度动画并把内容根恢复到可直接交互的完整状态。
    ///     <paramref name="closePendingDropDown" /> 为 <c>true</c> 时，若之前拦截过弹窗关闭（折叠动画被中途取消），
    ///     会立即放行并真正关闭弹窗，避免留下一个已请求关闭却仍显示的弹窗。
    /// </summary>
    private void ResetDropDownAnimation(bool closePendingDropDown = false)
    {
        var wasClosing = _dropDownClosing;
        _dropDownAnimating = false;
        _dropDownClosing = false;
        _dropDownAnimationGeneration++;
        AnimationService.CancelAnimationByName(DropDownHeightKey);
        if (_revealPanel is not null && _revealPanel.RevealFactor != 1d)
            _revealPanel.RevealFactor = 1d;

        if (closePendingDropDown && wasClosing && !_hostWindowClosing && _popup is not null)
        {
            _allowDropDownClose = true;
            try
            {
                _popup.Close();
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "UI", "放行下拉弹窗关闭时出错");
            }
            finally
            {
                _allowDropDownClose = false;
            }
        }
    }

    /// <summary>
    ///     下拉展开专用的高度揭示动画：进度由欠阻尼的 <see cref="SmoothSpringEasing" /> 驱动，
    ///     面板对外报告的布局高度按进度从 0 增长到自然高度，末段略微超过自然高度回弹再收回。
    ///     进度完全由动画自身的时间进度写入，取消瞬间不推进到终值，由调用方统一恢复完整高度。
    /// </summary>
    private sealed class DropDownRevealAnimation : FromToAnimationBase<double>
    {
        private readonly MyComboBox _owner;
        private readonly DropDownRevealPanel _root;
        private readonly double _fromFactor;
        private readonly int _generation;

        internal DropDownRevealAnimation(
            MyComboBox owner,
            DropDownRevealPanel root,
            int durationMilliseconds,
            double fromFactor,
            int generation)
        {
            _owner = owner;
            _root = root;
            _fromFactor = fromFactor;
            _generation = generation;
            ValueType = AnimationValueType.Absolute;
            From = fromFactor;
            HasFrom = true;
            To = 1d;
            Duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMilliseconds));
            Easing = new SmoothSpringEasing();
        }

        public override IAnimationFrame? ComputeNextFrame(IAnimatable target)
        {
            var progress = SampleEasedProgress();
            // 从一半高度接着展开时按同一弹簧曲线从当前高度插值到自然高度；从 0 开始就是纯弹簧进度。
            // 上限按默认回弹峰值留出余量，避免非默认参数或数值误差把高度推得过远；下限不允许出现负高度。
            var factor = Math.Clamp(_fromFactor + (1d - _fromFactor) * progress, 0d, SmoothSpringEasing.DefaultOvershootFactor);
            // 不能用“进度 >= 1”判断结束：欠阻尼弹簧越过终点后直到缓慢收回前采样值都 > 1，
            // 那样会在刚越过自然高度的那一帧就提前定格，回弹永远不会发生。只认采样时钟是否走完。
            var finished = IsSampledProgressFinished;
            return new ActionAnimationFrame(() =>
            {
                if (!_owner._dropDownAnimating || _owner._dropDownAnimationGeneration != _generation)
                    return;
                if (finished)
                {
                    _owner._dropDownAnimating = false;
                    _root.RevealFactor = 1d;
                }
                else
                {
                    _root.RevealFactor = factor;
                }
            });
        }
    }

    /// <summary>
    ///     折叠动画：从当前露出系数按一条普通缓动曲线（三次缓入缓出）收回到 0，
    ///     面板布局高度随之逐帧减小，弹窗真实下边缘向上收拢；到站后才放行弹窗关闭。
    ///     中途重新打开时由 <see cref="ResumeDropDownExpand" /> 接管，本动画的后续帧会因代次不匹配而被忽略。
    /// </summary>
    private sealed class DropDownCollapseAnimation : FromToAnimationBase<double>
    {
        private readonly MyComboBox _owner;
        private readonly DropDownRevealPanel _root;
        private readonly double _startFactor;
        private readonly int _generation;

        internal DropDownCollapseAnimation(
            MyComboBox owner,
            DropDownRevealPanel root,
            double startFactor,
            int durationMilliseconds,
            int generation)
        {
            _owner = owner;
            _root = root;
            _startFactor = startFactor;
            _generation = generation;
            ValueType = AnimationValueType.Absolute;
            From = startFactor;
            HasFrom = true;
            To = 0d;
            Duration = TimeSpan.FromMilliseconds(Math.Max(1, durationMilliseconds));
            Easing = CubicEaseInOut.Shared;
        }

        public override IAnimationFrame? ComputeNextFrame(IAnimatable target)
        {
            var progress = SampleEasedProgress();
            var factor = Math.Clamp(_startFactor * (1d - progress), 0d, 1d);
            var finished = IsSampledProgressFinished;
            return new ActionAnimationFrame(() =>
            {
                if (!_owner._dropDownAnimating || _owner._dropDownAnimationGeneration != _generation)
                    return;
                if (finished)
                {
                    _owner._dropDownAnimating = false;
                    _owner._dropDownClosing = false;
                    _root.RevealFactor = 0d;
                    _owner.CompleteDropDownClose();
                }
                else
                {
                    _root.RevealFactor = factor;
                }
            });
        }
    }

    private void UpdatePopupPlacement(object? sender, EventArgs e)
    {
        if (_popupContent is not { } content
            || !content.IsAttachedToVisualTree()
            || !this.IsAttachedToVisualTree())
            return;

        var above = content.PointToScreen(default).Y < this.PointToScreen(default).Y;
        PseudoClasses.Set(":popup-above", above);
        PseudoClasses.Set(":popup-below", !above);
    }

    private void MyComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (IsEditable && SelectedItem is not null)
            FillEditableText(GetItemDisplayText(SelectedItem));

        if (IsLoaded && !AnimationService.IsSuspended)
            CustomEventService.Raise(this);
    }

    private void FillEditableText(string text)
    {
        if (_editableTextBox is not null && _editableTextBox.Text != text)
        {
            _isTextChanging = true;
            try
            {
                _editableTextBox.Text = text;
            }
            finally
            {
                _isTextChanging = false;
            }
        }

        if (!string.Equals(Text, text, StringComparison.Ordinal))
            SetCurrentValue(TextProperty, text);
    }

    private static string GetItemDisplayText(object? item)
    {
        return item switch
        {
            null => string.Empty,
            ContentControl content => content.Content?.ToString() ?? string.Empty,
            _ => item.ToString() ?? string.Empty
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        // 记录输入来源，并在下拉列表展开时把高亮来源切到键盘；指针进入列表后切回指针。
        _lastInputFromKeyboard = true;

        if (IsDropDownOpen)
            // ReSharper disable once SwitchStatementMissingSomeEnumCasesNoDefault
            // 能不能不要提示给 200 多个 Key 加进来了
            switch (e.Key)
            {
                case Key.Up:
                case Key.Down:
                case Key.Home:
                case Key.End:
                case Key.PageUp:
                case Key.PageDown:
                    SetKeyboardNavigation(true);
                    break;
            }

        base.OnKeyDown(e);
    }

    /// <summary>
    ///     指针进入控件或列表项时调用：高亮来源切回指针，并刷新已生成的列表项。
    /// </summary>
    internal void NotifyPointerActivity()
    {
        _lastInputFromKeyboard = false;
        SetKeyboardNavigation(false);
    }

    private void SetKeyboardNavigation(bool value)
    {
        if (IsKeyboardNavigation == value)
            return;

        IsKeyboardNavigation = value;
        RefreshItemHighlights();
    }

    private void RefreshItemHighlights()
    {
        foreach (var item in GetRealizedContainers().OfType<MyComboBoxItem>())
            item.RefreshColor();
    }

    // Popup 透明度

    /// <summary>
    ///     把所属窗口的透明度同步到 Popup 承载内容。
    ///     Popup 在桌面平台上是独立顶层窗口，无法直接设置透明度；这里订阅所属 TopLevel 的
    ///     <see cref="Visual.Opacity" /> 并写入内容根元素。浮层模式（<see cref="Popup.IsUsingOverlayLayer" />）
    ///     下内容已位于主窗口的浮层中，随窗口一起透明，不重复设置。
    ///     Popup 宿主会绑定主题变体，主题切换时内容随主窗口一起更新。
    /// </summary>
    private void AttachPopup()
    {
        DetachPopup();

        if (_popup?.Child is not { } content)
            return;

        _popupContent = content;
        content.LayoutUpdated += UpdatePopupPlacement;
        UpdatePopupPlacement(content, EventArgs.Empty);
        if (_popup.IsUsingOverlayLayer || TopLevel.GetTopLevel(this) is not { } owner)
            return;

        _popupOpacitySource = owner;
        owner.PropertyChanged += OwnerTopLevel_PropertyChanged;
        content.Opacity = owner.Opacity;
    }

    private void DetachPopup()
    {
        if (_popupOpacitySource is not null)
        {
            _popupOpacitySource.PropertyChanged -= OwnerTopLevel_PropertyChanged;
            _popupContent?.ClearValue(OpacityProperty);
        }

        if (_popupContent is not null)
            _popupContent.LayoutUpdated -= UpdatePopupPlacement;

        _popupOpacitySource = null;
        _popupContent = null;
        PseudoClasses.Set(":popup-above", false);
        PseudoClasses.Set(":popup-below", false);
    }

    private void OwnerTopLevel_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == OpacityProperty && _popupContent is not null && sender is Visual source)
            _popupContent.Opacity = source.Opacity;
    }

    private void EditableTextBox_GotFocus(object? sender, FocusChangedEventArgs e)
    {
        _editableTextBox?.SelectAll();
    }

    private void EditableTextBox_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_editableTextBox is null || _editableTextBox.IsFocused) return;
        if (!e.GetCurrentPoint(_editableTextBox).Properties.IsLeftButtonPressed) return;

        _editableTextBox.Focus();
        _editableTextBox.SelectAll();
        e.Handled = true;
    }

    private void EditableTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        // 非可编辑模式下模板仍会把 Text 同步到隐藏文本框，这里不向外转发变化
        if (!IsEditable || _editableTextBox is null)
            return;

        if (_isTextChanging)
        {
            TextChanged?.Invoke(sender ?? this, e);
            return;
        }

        var rawText = _editableTextBox.Text ?? string.Empty;
        var selectedText = GetItemDisplayText(SelectedItem);
        if (SelectedItem is not null && rawText != selectedText)
        {
            var rawSelectionStart = _editableTextBox.SelectionStart;
            _isTextChanging = true;
            try
            {
                SelectedItem = null;
                _editableTextBox.Text = rawText;
                _editableTextBox.SelectionStart = rawSelectionStart;
                _editableTextBox.SelectionEnd = rawSelectionStart;
            }
            finally
            {
                _isTextChanging = false;
            }
        }

        TextChanged?.Invoke(sender ?? this, e);
    }


    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            base.OnPointerPressed(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Right)
            base.OnPointerReleased(e);
    }

    public override bool UpdateSelectionFromEvent(Control container, RoutedEventArgs eventArgs)
    {
        var isRightButton = eventArgs is PointerEventArgs
        {
            Properties.PointerUpdateKind: PointerUpdateKind.RightButtonPressed
            or PointerUpdateKind.RightButtonReleased
        };
        return !isRightButton && base.UpdateSelectionFromEvent(container, eventArgs);
    }

    // 容器

    internal static readonly FuncTemplate<Panel?> InlineItemsPanel = new(() => new StackPanel());

    protected override void OnInitialized()
    {
        base.OnInitialized();

        if (ItemsSource is null && !IsSet(ItemsPanelProperty))
            ItemsPanel = InlineItemsPanel;
    }

    protected override Control CreateContainerForItemOverride(
        object? item,
        int index,
        object? recycleKey)
    {
        return new MyComboBoxItem();
    }

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        return NeedsContainer<ComboBoxItem>(item, out recycleKey);
    }

    // 属性变更处理

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        // 在弹出宿主首次量测之前先收起面板，避免弹窗以完整高度闪现一帧后再缩回。
        // 若折叠动画还在播放时重新打开，则从当前露出高度接着展开，不要先跳回 0。
        if (change.Property == IsDropDownOpenProperty
            && change.GetNewValue<bool>()
            && _revealPanel is not null)
        {
            if (_popup is { IsOpen: false } popup && TopLevel.GetTopLevel(this) is { } owner)
            {
                popup.MinWidth = Bounds.Width;
                var top = this.TranslatePoint(default, owner);
                var above = 0d;
                var below = 0d;
                if (DropDownWidthSync
                    && top is { X: >= 0, Y: >= 0 } point
                    && point.X + Bounds.Width <= owner.ClientSize.Width
                    && point.Y + Bounds.Height <= owner.ClientSize.Height)
                {
                    above = Math.Floor(point.Y);
                    below = Math.Floor(owner.ClientSize.Height - point.Y - Bounds.Height);
                }

                var openAbove = below < MaxDropDownHeight && above >= MaxDropDownHeight;
                var available = openAbove ? above : below;
                popup.Placement = openAbove ? PlacementMode.Top : PlacementMode.Bottom;
                popup.ShouldUseOverlayLayer =
                    MaxDropDownHeight > 0d && MaxDropDownHeight <= available;
                popup.MaxHeight = popup.ShouldUseOverlayLayer ? available : double.PositiveInfinity;
            }

            if (InputAnimation.CanAnimate(this))
            {
                if (_dropDownClosing)
                    ResumeDropDownExpand();
                else
                    _revealPanel.RevealFactor = 0d;
            }
        }

        base.OnPropertyChanged(change);

        if (change.Property == TextProperty && IsEditable && !_isTextChanging)
        {
            FillEditableText(change.NewValue as string ?? string.Empty);
        }
        else if (change.Property == HintTextProperty)
        {
            var hint = change.NewValue as string ?? string.Empty;
            PlaceholderText = hint;
            _editableTextBox?.PlaceholderText = hint;
            if (_editableTextBox is MyTextBox editableText)
                editableText.HintText = hint;
        }
        else if (change.Property == IsEditableProperty)
        {
            IsTabStop = !IsEditable;
            if (_editorPanel is not null && _popup is not null)
            {
                if (_editableTextBox is not null)
                    _editableTextBox.IsVisible = IsEditable;
                else if (IsEditable)
                    AttachEditor(CreateEditor(_editorPanel, _popup));
            }

            if (this.IsAttachedToVisualTree()) RefreshColor();
        }
        else if (change.Property == IsEffectivelyEnabledProperty)
        {
            RefreshColor();
        }
        else if (change.Property == IsDropDownOpenProperty)
        {
            RefreshGlyphRotation(true);
        }
        else if (change.Property == TagProperty)
        {
            _editableTextBox?.Tag = change.NewValue;
        }
    }

    // 主题

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _hostWindow = TopLevel.GetTopLevel(this) as Window;
        if (_hostWindow is not null)
            _hostWindow.Closing += HostWindow_Closing;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        // 仅切换主题色（不改深浅模式）时不会触发 ActualThemeVariantChanged，需监听 ColorThemeChanged
        ThemeService.ColorThemeChanged += OnColorThemeChanged;
        RefreshColor(false);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_hostWindow is not null)
            _hostWindow.Closing -= HostWindow_Closing;
        _hostWindow = null;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        ThemeService.ColorThemeChanged -= OnColorThemeChanged;
        DetachPopup();
        StopAnimations();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>
    ///     所属窗口正在关闭时不再拦截弹窗关闭去播放折叠动画：窗口本身马上销毁，弹窗随宿主直接关闭即可。
    /// </summary>
    private void HostWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        _hostWindowClosing = true;
        ResetDropDownAnimation(closePendingDropDown: true);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshColor(true, ThemeTransition.DurationMilliseconds);
    }

    private void OnColorThemeChanged(ColorTheme theme)
    {
        RefreshColor(false);
    }
}
