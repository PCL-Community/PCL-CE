using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FluentValidation;
using FluentValidation.Results;
using PCL.Core.Utils.Validate;
using PCL.UI.Controls.Behaviors;

namespace PCL.UI.Controls;

/// <summary>
/// 带验证的输入文本框。 保留 <see cref="HintText" />（映射原生 PlaceholderText）、
/// <see cref="ValidateRules" />/<see cref="ValidateResult" />/<see cref="IsValidated" /> 验证体系、
/// <see cref="ValidateChanged" />/<see cref="ValidatedTextChanged" /> 事件与
/// <see cref="HasBackground" />/<see cref="CornerRadius" /> 视觉开关。 验证失败时在输入框下方展开错误文本层（模板中的
/// PART_Error）； 边框、底色与文字颜色经 新动画引擎 过渡。
/// </summary>
public class MyTextBox : TextBox
{
    public delegate void ValidateChangedEventHandler(object sender, EventArgs e);

    private const int AnimationTimeOfFocus = 10;
    private const int AnimationTimeOfMouseIn = 100;
    private const int AnimationTimeOfMouseOut = 100;
    private const int AnimationTimeOfError = 200;
    private const int AnimationTimeOfDisabled = 200;
    private const int AnimationTimeOfValidate = 150;
    private const int ValidateDebounceMilliseconds = 200;

    public static readonly StyledProperty<string> ValidateResultProperty =
        AvaloniaProperty.Register<MyTextBox, string>(
            nameof(ValidateResult),
            string.Empty);

    public static readonly DirectProperty<MyTextBox, bool> IsValidatedProperty =
        AvaloniaProperty.RegisterDirect<MyTextBox, bool>(
            nameof(IsValidated),
            textBox => textBox.IsValidated);

    public static readonly StyledProperty<string> HintTextProperty =
        AvaloniaProperty.Register<MyTextBox, string>(
            nameof(HintText),
            string.Empty);

    private readonly DispatcherTimer _validateTimer;

    // 基础

    public int Uuid = InputTheme.NewUuid();
    private TextBlock? _errorText;
    private string? _validatedBeforeTextChanged;
    private bool _isErrorVisible;
    private bool _isValidated = true;
    private TextChangedEventArgs? _pendingTextChanged;
    private ScrollViewer? _scrollViewer;
    private bool _showValidationErrors;
    private ValidateState _shownValidateResult = ValidateState.NotInited;
    private TextPresenter? _textPresenter;
    private Collection<IValidator<string>> _validateRules = [];
    private double _wheelTarget;

    /// <summary>额外控件初始化事件表，用于同步 TextChanged。</summary>
    public List<EventHandler<TextChangedEventArgs>> changedEventList = [];

    static MyTextBox()
    {
        ClipboardInterceptor.Enable();
    }

    public MyTextBox()
    {
        _validateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(ValidateDebounceMilliseconds)
        };
        _validateTimer.Tick += (_, _) => Validate();

        using (AnimationService.SuspendControl())
        {
            BorderThickness = new Thickness(1d);
            FontSize = 13d;
            MinHeight = 28d;
            CornerRadius = new CornerRadius(3d);
            VerticalContentAlignment = VerticalAlignment.Center;
            ContainerTheme.BindDynamic(this, SelectionBrushProperty, "ColorBrushTextBoxSelection");
        }

        TextChanged += OnTextChanged;
        ContextRequested += OnContextRequested;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _validateTimer.IsEnabled)
                Validate();
        };

        // 隧道阶段处理滚轮，让多行文本框内部也走与页面一致的平滑滚动
        AddHandler(PointerWheelChangedEvent, OnPreviewPointerWheel, RoutingStrategies.Tunnel);

        PointerEntered += (_, _) => RefreshColor();
        PointerExited += (_, _) => RefreshColor();
        GotFocus += (_, _) => RefreshColor();
        LostFocus += (_, _) =>
        {
            if (_validateTimer.IsEnabled)
                Validate();
            RefreshColor();
        };
        Loaded += (_, _) =>
        {
            UpdateHintText();
            Validate(false);
        };
        ThemeRefreshWatcher.Watch(
            this,
            () =>
            {
                RefreshColor(false);
                RefreshTextColor(false);
            });
        Unloaded += (_, _) =>
        {
            _validateTimer.Stop();
            _pendingTextChanged = null;
            StopAnimations();
        };
    }

    internal bool IsComposing => !string.IsNullOrEmpty(_textPresenter?.PreeditText);
    internal bool ShowErrorsOnSubmitOnly { get; init; }

    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Handled || ContextMenu is not null || IsSet(ContextFlyoutProperty)) return;

        ContainerTheme.BindDynamic(this, ContextFlyoutProperty, "DefaultTextBoxContextFlyout");
        if (ContextFlyout is PopupFlyoutBase flyout)
            flyout.ShowAt(this, e.TryGetPosition(null, out _));
        else
            ContextFlyout?.ShowAt(this);
        e.Handled = ContextFlyout?.IsOpen == true;
    }

    private string BorderColorKey => InputAnimation.Key("MyTextBox BorderColor", Uuid);
    private string BackgroundColorKey => InputAnimation.Key("MyTextBox BackgroundColor", Uuid);
    private string TextColorKey => InputAnimation.Key("MyTextBox TextColor", Uuid);
    private string ErrorLayerKey => InputAnimation.Key("MyTextBox ErrorLayer", Uuid);
    private string WheelScrollKey => InputAnimation.Key("MyTextBox WheelScroll", Uuid);

    // 自定义属性

    /// <summary>是否绘制背景；为 <c>false</c> 时背景透明（用于内嵌输入）。</summary>
    public bool HasBackground { get; set; } = true;

    /// <summary>验证失败时是否展示错误文本。</summary>
    public bool ShowValidateResult { get; set; } = true;

    /// <summary>输入验证结果。若为空字符串则无错误，否则为第一个错误原因。</summary>
    public string ValidateResult
    {
        get => GetValue(ValidateResultProperty);
        set => SetValue(ValidateResultProperty, value);
    }

    /// <summary>是否通过了输入验证。</summary>
    public bool IsValidated => _isValidated && !_validateTimer.IsEnabled;

    /// <summary>输入验证的规则。</summary>
    public Collection<IValidator<string>> ValidateRules
    {
        get => _validateRules;
        set
        {
            _validateRules = value ?? [];
            Validate();
        }
    }

    public string HintText
    {
        get => GetValue(HintTextProperty);
        set => SetValue(HintTextProperty, value);
    }

    /// <summary>输入验证状态改变。</summary>
    public event ValidateChangedEventHandler? ValidateChanged;

    /// <summary>通过验证的文本变化事件。</summary>
    public event EventHandler<TextChangedEventArgs>? ValidatedTextChanged
    {
        add
        {
            if (value is not null)
                changedEventList.Add(value);
        }
        remove
        {
            if (value is not null)
                changedEventList.Remove(value);
        }
    }

    // 模板

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);

        _textPresenter = e.NameScope.Find<TextPresenter>("PART_TextPresenter");
        _scrollViewer = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");

        _errorText = e.NameScope.Find<TextBlock>("PART_Error");
        _isErrorVisible = false;
        UpdateErrorLayer(false);
    }

    private void OnPreviewPointerWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Handled || e.Delta.Y == 0d || _scrollViewer is not { } viewer)
            return;

        var scale = MyScrollViewer.PreciseWheelScale;
        var step = scale > 0d ? scale : 120d;
        var from = AnimationService.IsAnimationRunning(WheelScrollKey)
            ? _wheelTarget
            : viewer.Offset.Y;
        var maximum = Math.Max(0d, viewer.Extent.Height - viewer.Viewport.Height);
        var target = Math.Clamp(from - e.Delta.Y * step, 0d, maximum);
        if (Math.Abs(target - from) < 0.01d)
            return;

        e.Handled = true;

        if (!InputAnimation.CanAnimate(this) || scale > 0d || Math.Abs(e.Delta.Y) < 0.5d)
        {
            AnimationService.CancelAnimationByName(WheelScrollKey);
            viewer.Offset = new Vector(viewer.Offset.X, target);
            return;
        }

        _wheelTarget = target;
        AnimationService.Run(
            new DoubleAnimation(
                delta => viewer.Offset += new Vector(0d, delta),
                target - viewer.Offset.Y,
                300,
                0,
                new FluentEaseOut((EasePower)6)),
            WheelScrollKey);
    }

    // 输入验证

    internal void ValidateForSubmit()
    {
        if (ShowErrorsOnSubmitOnly)
            _showValidationErrors = true;
        Validate();
    }

    /// <summary>进行输入验证。</summary>
    public void Validate()
    {
        Validate(true);
    }

    internal Func<string, string?>? TextValidator { get; set; }

    internal void ApplyValidation(string text, IValidator<string> rule, ValidationResult result)
    {
        if (Text != text || ValidateRules.Count != 1 || !ReferenceEquals(ValidateRules[0], rule))
        {
            Validate();
            return;
        }

        _validatedBeforeTextChanged = text;
        _showValidationErrors = IsLoaded && !ShowErrorsOnSubmitOnly;
        Validate(true, result.IsValid ? string.Empty : result.Errors[0].ErrorMessage);
    }

    private void Validate(bool animate, string? preparedResult = null)
    {
        _validateTimer.Stop();
        var pendingTextChanged = _pendingTextChanged;
        _pendingTextChanged = null;

        // 先刷新原始结果，再计算显示状态，避免 IsValidated 的防抖判断干扰
        var stringResult = GetValidateResult(preparedResult);
        ValidateResult = stringResult;
        _isValidated = string.IsNullOrEmpty(stringResult);

        var newState = IsValidated
            ? ValidateState.Success
            : _showValidationErrors
                ? ValidateState.FailedAndShowDetail
                : ValidateState.FailedButTextNotChanged;

        var stateChanged = _shownValidateResult != newState;
        _shownValidateResult = newState;

        if (stateChanged)
            UpdateErrorLayer(animate);

        RefreshColor(animate);
        RefreshTextColor(animate);

        if (stateChanged)
            ValidateChanged?.Invoke(this, EventArgs.Empty);

        if (!IsValidated)
            return;

        foreach (var handler in changedEventList.ToArray())
            handler(this, pendingTextChanged ?? new TextChangedEventArgs(TextChangedEvent));
    }

    /// <summary>强制显示结果为正常，类似尚未输入过文本的状态。不影响实际的检查结果。</summary>
    public void ForceShowAsSuccess()
    {
        _validateTimer.Stop();
        _pendingTextChanged = null;
        _showValidationErrors = false;
        _shownValidateResult = ValidateState.Success;
        UpdateErrorLayer(true);
        RefreshColor();
        RefreshTextColor();
        ValidateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        UpdateHintText();
        if (_validatedBeforeTextChanged is { } validated)
        {
            _validatedBeforeTextChanged = null;
            if (Text == validated) return;
        }

        _showValidationErrors = IsLoaded && !ShowErrorsOnSubmitOnly;
        _pendingTextChanged = e;

        // 文件系统校验会访问磁盘，连续输入时合并执行
        if (NeedsDeferredValidation())
        {
            _validateTimer.Stop();
            _validateTimer.Start();
            return;
        }

        Validate();
    }

    private bool NeedsDeferredValidation()
    {
        if (TextValidator is { } validate
            && (validate == FileNameValidator.GetFirstError
                || validate == FolderPathValidator.GetFirstError))
            return true;
        foreach (var rule in ValidateRules)
            if (rule is FileSystemValidator)
                return true;
        return false;
    }

    private void UpdateHintText()
    {
        PlaceholderText = HintText;
    }

    private string GetValidateResult(string? preparedResult)
    {
        var text = Text ?? string.Empty;
        if (TextValidator?.Invoke(text) is { Length: > 0 } error) return error;
        if (preparedResult is not null) return preparedResult;
        if (ValidateRules.Count == 0) return string.Empty;
        foreach (var rule in ValidateRules)
        {
            var result = rule.Validate(text);
            if (!result.IsValid) return result.Errors[0].ErrorMessage;
        }

        return string.Empty;
    }

    private void UpdateErrorLayer(bool animate)
    {
        var shouldShow = ShowValidateResult && !_isValidated && _showValidationErrors;
        Classes.Set("invalid", shouldShow);

        if (_errorText is null)
            return;

        if (shouldShow)
            ShowErrorLayer(animate);
        else
            HideErrorLayer(animate);
    }

    private void ShowErrorLayer(bool animate)
    {
        if (_errorText is not { } errorText)
            return;

        if (_isErrorVisible) return;

        _isErrorVisible = true;
        var startHeight = errorText.IsVisible ? errorText.Bounds.Height : 0d;
        errorText.IsVisible = true;
        errorText.Height = double.NaN;

        if (!animate || !InputAnimation.CanAnimate(this))
        {
            AnimationService.CancelAnimationByName(ErrorLayerKey);
            errorText.Opacity = 1d;
            return;
        }

        errorText.Measure(new Size(Bounds.Width, double.PositiveInfinity));
        var targetHeight = errorText.DesiredSize.Height
            - errorText.Margin.Top
            - errorText.Margin.Bottom;
        errorText.Height = startHeight;
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(
                    errorText,
                    1d - errorText.Opacity,
                    AnimationTimeOfValidate),
                new HeightAnimation(
                    errorText,
                    targetHeight - startHeight,
                    AnimationTimeOfValidate,
                    ease: new FluentEaseOut()),
                new ActionAnimation(() => errorText.Height = double.NaN, true)
            },
            ErrorLayerKey);
    }

    private void HideErrorLayer(bool animate)
    {
        if (_errorText is not { } errorText)
            return;

        if (!_isErrorVisible)
        {
            if (!animate || !InputAnimation.CanAnimate(this))
            {
                AnimationService.CancelAnimationByName(ErrorLayerKey);
                errorText.IsVisible = false;
                errorText.Opacity = 0d;
                errorText.Height = 0d;
            }

            return;
        }

        _isErrorVisible = false;

        if (!animate || !InputAnimation.CanAnimate(this))
        {
            AnimationService.CancelAnimationByName(ErrorLayerKey);
            errorText.IsVisible = false;
            errorText.Opacity = 0d;
            errorText.Height = 0d;
            return;
        }

        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(errorText, -errorText.Opacity, AnimationTimeOfValidate),
                new HeightAnimation(
                    errorText,
                    -errorText.Bounds.Height,
                    AnimationTimeOfValidate,
                    ease: new FluentEaseOut()),
                new ActionAnimation(() => errorText.IsVisible = false, true)
            },
            ErrorLayerKey);
    }

    // 颜色

    /// <param name="overrideTime">覆盖过渡时长（毫秒）；深浅色切换时传入统一的主题过渡时长。</param>
    private void RefreshColor(bool animate = true, int? overrideTime = null)
    {
        try
        {
            IBrush borderFallback;
            IBrush backgroundFallback;
            string borderKey;
            string? backgroundKey = null;
            Color? backgroundLiteral = null;
            var transparentBackground = false;
            int time;

            if (!IsEffectivelyEnabled)
            {
                borderKey = InputTheme.DisabledBorderKey;
                borderFallback = InputTheme.TextSecondary(this);
                backgroundKey = InputTheme.DisabledBackgroundKey;
                backgroundFallback = InputTheme.DisabledBackground(this);
                time = AnimationTimeOfDisabled;
            }
            else if (IsValidated || !_showValidationErrors)
            {
                if (IsFocused)
                {
                    borderKey = InputTheme.AccentKey;
                    borderFallback = InputTheme.Accent(this);
                    backgroundKey = InputTheme.AccentLightKey;
                    backgroundFallback = InputTheme.AccentLight(this);
                    time = AnimationTimeOfFocus;
                }
                else if (IsPointerOver)
                {
                    borderKey = InputTheme.AccentHoverKey;
                    borderFallback = InputTheme.AccentHover(this);
                    backgroundKey = InputTheme.AccentLightKey;
                    backgroundFallback = InputTheme.AccentLight(this);
                    time = AnimationTimeOfMouseIn;
                }
                else
                {
                    borderKey = InputTheme.IdleBorderKey;
                    borderFallback = InputTheme.IdleBorder(this);
                    backgroundKey = InputTheme.IdleBackgroundKey;
                    backgroundFallback = InputTheme.IdleBackground(this);
                    time = AnimationTimeOfMouseOut;
                }
            }
            else
            {
                borderKey = InputTheme.ErrorKey;
                borderFallback = InputTheme.Error(this);
                backgroundFallback = InputTheme.ErrorBackground(this);
                backgroundLiteral = ToColor(backgroundFallback);
                time = AnimationTimeOfError;
            }

            if (!HasBackground)
            {
                backgroundKey = null;
                transparentBackground = true;
                time = AnimationTimeOfError;
            }

            time = overrideTime ?? time;

            InputAnimation.Color(
                this,
                BorderBrushProperty,
                borderKey,
                borderFallback,
                time,
                BorderColorKey,
                animate);

            if (transparentBackground)
                InputAnimation.ColorLiteral(
                    this,
                    BackgroundProperty,
                    Colors.Transparent,
                    time,
                    BackgroundColorKey,
                    animate);
            else if (backgroundLiteral is { } literal)
                InputAnimation.ColorLiteral(
                    this,
                    BackgroundProperty,
                    literal,
                    time,
                    BackgroundColorKey,
                    animate);
            else if (backgroundKey is not null)
                InputAnimation.Color(
                    this,
                    BackgroundProperty,
                    backgroundKey,
                    backgroundFallback,
                    time,
                    BackgroundColorKey,
                    animate);
        }
        catch (Exception ex)
        {
            InputTheme.LogDebug(ex, "文本框颜色改变出错");
        }
    }

    private static Color ToColor(IBrush? brush)
    {
        return brush is ISolidColorBrush solid ? solid.Color : Colors.Transparent;
    }

    private void RefreshTextColor(bool animate = true, int? overrideTime = null)
    {
        var key = IsEffectivelyEnabled ? InputTheme.TextKey : InputTheme.DisabledTextKey;
        var fallback = InputTheme.Brush(
            this,
            key,
            IsEffectivelyEnabled ? Brushes.Black : Brushes.Gray);
        InputAnimation.Color(
            this,
            ForegroundProperty,
            key,
            fallback,
            overrideTime ?? AnimationTimeOfDisabled,
            TextColorKey,
            animate && !string.IsNullOrEmpty(Text));
    }

    private void StopAnimations()
    {
        InputAnimation.Stop(
            BorderColorKey,
            BackgroundColorKey,
            TextColorKey,
            ErrorLayerKey,
            WheelScrollKey);
    }

    /// <summary>在按下回车时触发自定义事件。</summary>
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            CustomEventService.Raise(this);
        base.OnKeyUp(e);
    }

    // 属性变更处理

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == TextProperty)
        {
            _validatedBeforeTextChanged = null;
        }
        else if (change.Property == ValidateResultProperty)
        {
            SetAndRaise(
                IsValidatedProperty,
                ref _isValidated,
                string.IsNullOrEmpty(change.NewValue as string));
            RefreshTextColor();
        }
        else if (change.Property == HintTextProperty)
        {
            UpdateHintText();
        }
        else if (change.Property == IsEffectivelyEnabledProperty)
        {
            RefreshColor();
            RefreshTextColor();
        }
    }

    // 主题

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        RefreshColor(false);
        RefreshTextColor(false);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        StopAnimations();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshColor(true, ThemeTransition.DurationMilliseconds);
        RefreshTextColor(true, ThemeTransition.DurationMilliseconds);
    }

    private enum ValidateState
    {
        NotInited,
        Success,
        FailedButTextNotChanged,
        FailedAndShowDetail,
        FailedAndHideDetail,
        NotLoaded
    }
}