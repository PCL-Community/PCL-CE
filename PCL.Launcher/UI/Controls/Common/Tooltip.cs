using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.UI.Theme;

namespace PCL.UI.Controls;

/// <summary>
///     全局提示服务：接管控件的 <see cref="ToolTip.TipProperty" />，用自绘的浮层替代原生提示，
///     提供淡入缩放动画、光标跟随、滚轮/点击关闭与统一配色。
///     未调用 <see cref="Enable" /> 时完全不影响原生 ToolTip。
/// </summary>
public sealed class Tooltip
{
    private const string Module = "UI.Tooltip";

    private const double ScaleClosed = 0.97d;
    private const double ShadowBlur = 18d;
    private const int MaxContentWidth = 676;
    private const double TipFontSize = 12.5d;
    private const double TipLineHeight = 17d;
    private const int AnimLength = 80;
    private const int AnimExit = 80;
    private const string TooltipThemeKey = "Tooltip Theme Color";
    private const double CursorGap = 15d;

    private static readonly Thickness InnerPad = new(12d, 10d, 12d, 10d);

    private static bool _enabled;
    private static IDisposable? _openingSubscription;
    private static IDisposable? _pressSubscription;
    private static IDisposable? _releaseSubscription;

    private static InputElement? _pressedElement;
    private static IDisposable? _cursorSubscription;

    private static Control? _target;
    private static Popup? _flyout;
    private static Border? _shell;
    private static ScaleTransform? _scaler;
    private static bool _closing;

    private static InputElement? _cursorOwner;
    private static Point _cursorPoint;

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<Tooltip, Control, bool>("IsEnabled", true);

    public static readonly AttachedProperty<bool> FollowCursorProperty =
        AvaloniaProperty.RegisterAttached<Tooltip, Control, bool>("FollowCursor", true);

    private Tooltip()
    {
    }

    public static void SetIsEnabled(Control element, bool value)
    {
        element.SetValue(IsEnabledProperty, value);
    }

    public static bool GetIsEnabled(Control element)
    {
        return element.GetValue(IsEnabledProperty);
    }

    public static void SetFollowCursor(Control element, bool value)
    {
        element.SetValue(FollowCursorProperty, value);
    }

    public static bool GetFollowCursor(Control element)
    {
        return element.GetValue(FollowCursorProperty);
    }

    internal static void ShowWhenTrimmed(TextBlock label)
    {
        label.IsHitTestVisible = true;
        label.Background = Brushes.Transparent;
        SetFollowCursor(label, false);
        ToolTip.SetPlacement(label, PlacementMode.Bottom);
        label.Loaded += (_, _) => Update();
        label.SizeChanged += (_, _) => Update();
        label.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty && label.IsLoaded)
                Dispatcher.UIThread.Post(Update, DispatcherPriority.Loaded);
        };
        if (label.IsLoaded)
            Update();
        return;

        void Update()
        {
            var tip = label.Bounds.Width > 0d
                && label.TextLayout.TextLines.Any(line => line.HasCollapsed)
                    ? label.Text
                    : null;
            if (Equals(ToolTip.GetTip(label), tip))
                return;
            if (ReferenceEquals(_target, label))
                Dismiss();
            ToolTip.SetTip(label, tip);
        }
    }

    public static void Enable()
    {
        if (_enabled) return;

        _enabled = true;
        _openingSubscription = ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>(
            _OnToolTipOpening,
            RoutingStrategies.Direct | RoutingStrategies.Bubble,
            true);
        _pressSubscription = InputElement.PointerPressedEvent.AddClassHandler<InputElement>(
            (sender, _) =>
            {
                _pressedElement = sender;
                Dismiss();
            },
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            true);
        _releaseSubscription = InputElement.PointerReleasedEvent.AddClassHandler<InputElement>(
            (sender, _) =>
            {
                if (ReferenceEquals(_pressedElement, sender))
                    _pressedElement = null;
            },
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            true);
        _cursorSubscription = InputElement.PointerMovedEvent.AddClassHandler<InputElement>(
            _OnPointerMoved,
            RoutingStrategies.Tunnel,
            true);

        if (Application.Current is { } application)
            application.ActualThemeVariantChanged += _OnThemeVariantChanged;
        ThemeService.ColorThemeChanged += _OnColorThemeChanged;

        LogWrapper.Debug(Module, "[Tooltip] 全局提示服务已启用，接管 ToolTip.Tip");
    }

    public static void Disable()
    {
        if (!_enabled) return;

        _enabled = false;
        _openingSubscription?.Dispose();
        _openingSubscription = null;
        _pressSubscription?.Dispose();
        _pressSubscription = null;
        _releaseSubscription?.Dispose();
        _releaseSubscription = null;
        _cursorSubscription?.Dispose();
        _cursorSubscription = null;
        _pressedElement = null;

        if (Application.Current is { } application)
            application.ActualThemeVariantChanged -= _OnThemeVariantChanged;
        ThemeService.ColorThemeChanged -= _OnColorThemeChanged;

        _Hush();
        LogWrapper.Debug(Module, "[Tooltip] 全局提示服务已停用");
    }

    public static void Dismiss()
    {
        if (_target is null && _flyout is not { IsOpen: true }) return;
        _WindDown();
    }

    private static void _OnToolTipOpening(Control control, CancelRoutedEventArgs e)
    {
        if (!_enabled) return;

        var content = ToolTip.GetTip(control);
        if (content is null or string { Length: 0 }) return;

        if (!GetIsEnabled(control)) return;
        if (!control.IsEffectivelyEnabled && !ToolTip.GetShowOnDisabled(control)) return;

        if (ReferenceEquals(_target, control) && _flyout is { IsOpen: true })
        {
            e.Cancel = true;
            e.Handled = true;
            return;
        }

        _Hush();
        _target = control;

        if (!_PopUp(control, content))
            return;

        e.Cancel = true;
        e.Handled = true;
    }

    private static bool _PopUp(Control target, object content)
    {
        if (ReferenceEquals(_pressedElement, target)) return false;
        if (_flyout is null)
            _BuildUi();

        if (_flyout is null || _shell is null) return false;

        _AttachPopupTo(target);
        _RenderInside(content);

        _flyout.PlacementTarget = target;
        _flyout.HorizontalOffset = ToolTip.GetHorizontalOffset(target);
        var placement = ToolTip.GetPlacement(target);
        _flyout.VerticalOffset = placement == PlacementMode.Pointer
            || target.IsSet(ToolTip.VerticalOffsetProperty)
                ? ToolTip.GetVerticalOffset(target)
                : 0d;
        if (_FollowsPointer(target))
        {
            _ApplyFollowPlacement(_CursorFor(target));
            _flyout.Opened += _OnFlyoutOpened;
        }
        else
        {
            _flyout.PlacementRect = null;
            _flyout.Placement =
                placement == PlacementMode.Pointer ? PlacementMode.Bottom : placement;
        }

        target.PointerExited += _OnTargetPointerExited;
        target.DetachedFromVisualTree += _OnTargetDetached;
        target.PointerCaptureLost += _OnTargetCaptureLost;

        _closing = false;
        _shell.Opacity = 0d;
        _scaler!.ScaleX = ScaleClosed;
        _scaler.ScaleY = ScaleClosed;

        try
        {
            _flyout.IsOpen = true;
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, Module, "提示浮层打开失败");
            _Hush();
            return false;
        }

        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(_shell, 1d, AnimLength),
                new ScaleTransformAnimation(_shell, 1d - ScaleClosed, AnimLength)
            },
            "Tooltip Open");
        return true;
    }

    /// <summary>
    ///     代码创建的 Popup 不会自动进入逻辑树。挂到目标控件后，PopupRoot 才能解析到
    ///     FluentTheme 中的 PopupRoot 主题，获得透明背景；内置 ToolTip 通过
    ///     <c>Popup.SetPopupParent</c> 完成同样的事情。
    /// </summary>
    private static void _AttachPopupTo(Control target)
    {
        if (_flyout is null || ReferenceEquals(_flyout.Parent, target)) return;

        if (_flyout.Parent is not null)
            ((ISetLogicalParent)_flyout).SetParent(null);

        ((ISetLogicalParent)_flyout).SetParent(target);
    }

    private static void _DetachPopup()
    {
        if (_flyout?.Parent is null) return;
        ((ISetLogicalParent)_flyout).SetParent(null);
    }

    private static bool _FollowsPointer(Control target)
    {
        return GetFollowCursor(target) && ToolTip.GetPlacement(target) == PlacementMode.Pointer;
    }

    private static void _ApplyFollowPlacement(Point point)
    {
        if (_flyout is null) return;

        _flyout.Placement = PlacementMode.AnchorAndGravity;
        _flyout.PlacementAnchor = PopupAnchor.TopLeft;
        _flyout.PlacementGravity = PopupGravity.BottomRight;
        _flyout.PlacementRect = new Rect(
            point.X,
            point.Y,
            1d,
            1d);
    }

    private static void _BuildUi()
    {
        _scaler = new ScaleTransform(ScaleClosed, ScaleClosed);
        _shell = new Border
        {
            BorderThickness = new Thickness(0d),
            CornerRadius = new CornerRadius(8d),
            MaxWidth = 700d,
            UseLayoutRounding = true,
            RenderTransform = _scaler,
            RenderTransformOrigin = new RelativePoint(0d, 0d, RelativeUnit.Relative),
            BoxShadow = BoxShadows.Parse("0 0 18 0 #26000000"),
            IsHitTestVisible = false
        };

        var wrap = new Grid
        {
            Margin = new Thickness(ShadowBlur + 1d),
            Background = Brushes.Transparent
        };
        wrap.Children.Add(_shell);

        _flyout = new Popup
        {
            IsHitTestVisible = false,
            WindowManagerAddShadowHint = false,
            Child = wrap
        };

        _ApplyThemeBrushes();
    }

    private static void _ApplyThemeBrushes()
    {
        _ApplyThemeBrushes(false);
    }

    /// <summary>按当前主题写入浮层底色；<paramref name="animate" /> 为 true 时从当前底色过渡到新主题色。</summary>
    private static void _ApplyThemeBrushes(bool animate)
    {
        if (_shell is null) return;

        IBrush? background = null;
        if (!_TryFindBrush("ColorBrushWhite", out background))
            _TryFindBrush("ColorBrushToolTip", out background);

        if (background is null)
        {
            AnimationService.CancelAnimationByName(TooltipThemeKey);
            _shell.Background = null;
            _shell.BorderBrush = null;
            return;
        }

        if (animate
            && FeedbackAnimation.CanAnimate(_shell)
            && background is ISolidColorBrush target
            && _shell.Background is ISolidColorBrush current)
        {
            var delta = new NColor(target) - new NColor(current);
            if (Math.Abs(delta.A) > 0.001d
                || Math.Abs(delta.R) > 0.001d
                || Math.Abs(delta.G) > 0.001d
                || Math.Abs(delta.B) > 0.001d)
            {
                AnimationService.Run(
                    new List<IAnimation>
                    {
                        new ColorAnimation(_shell, Border.BackgroundProperty, delta, ThemeTransition.DurationMilliseconds),
                        new ActionAnimation(
                            () =>
                            {
                                if (_shell is not null)
                                    _shell.Background = background;
                            },
                            true)
                    },
                    TooltipThemeKey);
                _shell.BorderBrush = null;
                return;
            }
        }

        AnimationService.CancelAnimationByName(TooltipThemeKey);
        _shell.Background = background;
        _shell.BorderBrush = null;
    }

    private static bool _TryFindBrush(string key, out IBrush? brush)
    {
        brush = null;
        if (Application.Current is not { } application
            || !application.TryFindResource(key, out var value))
            return false;

        brush = value switch
        {
            ISolidColorBrush solid => solid,
            Color color => new SolidColorBrush(color),
            _ => null
        };
        return brush is not null;
    }

    private static void _RenderInside(object content)
    {
        if (_shell is null) return;

        _shell.Child = null;

        if (content is string text)
        {
            var block = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Margin = InnerPad,
                FontSize = TipFontSize,
                LineHeight = TipLineHeight,
                MaxWidth = _target is TextBlock label && label.Text == text
                    ? Math.Clamp(label.Bounds.Width + 1d, 200d, MaxContentWidth)
                    : MaxContentWidth
            };
            if (_TryFindBrush("ColorBrush1", out var foreground))
                block.Foreground = foreground;
            _shell.Child = block;
            return;
        }

        _shell.Child = new ContentPresenter
        {
            Content = content,
            Margin = InnerPad,
            MaxWidth = MaxContentWidth,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
    }

    private static void _OnPointerMoved(InputElement sender, PointerEventArgs e)
    {
        if (e.Source is { } source && !ReferenceEquals(sender, source)) return;

        _cursorOwner = sender;
        _cursorPoint = e.GetPosition(sender);
        if (_target is not { } target || _closing || _flyout is not { IsOpen: true }) return;

        if (sender.TranslatePoint(_cursorPoint, target) is not { } point) return;
        if (!new Rect(target.Bounds.Size).Contains(point))
            _WindDown();
        else if (_FollowsPointer(target))
            _ApplyFollowPlacement(point);
    }

    private static void _OnFlyoutOpened(object? sender, EventArgs e)
    {
        if (_flyout is not null)
            _flyout.Opened -= _OnFlyoutOpened;

        if (_target is not { } opened || !_FollowsPointer(opened))
            return;

        Dispatcher.UIThread.Post(
            () =>
            {
                if (_closing || _flyout is not { IsOpen: true }) return;
                if (!ReferenceEquals(_target, opened)) return;
                _ApplyFollowPlacement(_CursorFor(opened));
            },
            DispatcherPriority.Loaded);
    }

    private static Point _CursorFor(Control target)
    {
        if (_cursorOwner is Visual owner
            && owner.TranslatePoint(_cursorPoint, target) is { } point)
            return point;

        return new Rect(target.Bounds.Size).Center;
    }

    private static void _OnTargetPointerExited(object? sender, PointerEventArgs e)
    {
        _WindDown();
    }

    private static void _OnTargetDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _WindDown();
    }

    private static void _OnTargetCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (ReferenceEquals(_pressedElement, sender))
            _pressedElement = null;
    }

    private static void _OnThemeVariantChanged(object? sender, EventArgs e)
    {
        _ApplyThemeBrushes(true);
    }

    private static void _OnColorThemeChanged(ColorTheme theme)
    {
        _ApplyThemeBrushes();
    }

    private static void _WindDown()
    {
        if (_closing) return;
        _closing = true;

        _DetachTarget();

        if (_flyout is not { IsOpen: true } || _shell is null)
        {
            _Hush();
            return;
        }

        var shell = _shell;
        AnimationService.CancelAnimationByName("Tooltip Open");
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(shell, -shell.Opacity, AnimExit),
                new ScaleTransformAnimation(
                    shell,
                    ScaleClosed - (_scaler?.ScaleX ?? 1d),
                    AnimExit),
                new ActionAnimation(_Hush, true)
            },
            "Tooltip Close");
    }

    private static void _DetachTarget()
    {
        if (_target is null) return;

        _target.PointerExited -= _OnTargetPointerExited;
        _target.DetachedFromVisualTree -= _OnTargetDetached;
        _target.PointerCaptureLost -= _OnTargetCaptureLost;
        _target = null;
    }

    private static void _Hush()
    {
        AnimationService.CancelAnimationByName("Tooltip Open");
        AnimationService.CancelAnimationByName("Tooltip Close");
        AnimationService.CancelAnimationByName(TooltipThemeKey);

        _closing = false;
        _DetachTarget();
        // 过渡中途关闭或切换提示时直接落到当前主题的终值，避免浮层复用后残留中间色。
        _ApplyThemeBrushes();

        if (_flyout is not null)
            try
            {
                _flyout.Opened -= _OnFlyoutOpened;
                _flyout.IsOpen = false;
            }
            catch (Exception ex)
            {
                LogWrapper.Debug(ex, Module, "提示浮层关闭失败");
            }
            finally
            {
                _DetachPopup();
            }

        if (_shell is not null)
        {
            _shell.Opacity = 1d;
            _shell.Child = null;
        }

        if (_scaler is not null)
        {
            _scaler.ScaleX = 1d;
            _scaler.ScaleY = 1d;
        }
    }
}
