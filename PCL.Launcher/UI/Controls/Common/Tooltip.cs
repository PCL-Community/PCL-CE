using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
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
using IAnimation = PCL.Core.UI.Animation.Core.IAnimation;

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
    private const double ShadowBlur = 4d;
    private const double ShadowSpread = 1d;
    private const byte ShadowAlpha = 0x66;
    private const double ShadowPad = ShadowBlur + ShadowSpread + 1d;
    private const double GlowTransitionMilliseconds = 300d;
    private const int MaxContentWidth = 676;
    private const double TipFontSize = 12.5d;
    private const double TipLineHeight = 17d;
    private const int AnimLength = 80;
    private const int AnimExit = 80;
    // 移动动画只借用动画服务的渲染帧回调，时长给足；实际由下面的弹簧在收敛后主动停止。
    private const int MovePumpMilliseconds = 60_000;
    // 临界阻尼弹簧的固有频率（弧度/秒）：位移余量平滑地衰减到 0，不会回弹。
    private const double FollowOmega = 24d;
    private const double FollowRestDistance = 0.35d;
    private const double FollowRestSpeed = 8d;
    private const double CursorGap = 12d;
    private const double FlipHysteresis = 8d;
    private const string TooltipThemeKey = "Tooltip Theme Color";
    private const string TooltipMoveKey = "Tooltip Move";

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

    private static bool _scaleOriginReady;

    // 光标跟随：落点由这里算好，再写进 Popup 的偏移，由 Avalonia 的位置器统一移动窗口，不再手动调原生 Move。
    // 位置统一用设备像素表示，避免 DPI 缩放下的取整误差。
    private static bool _followReady;
    private static bool _moving;
    private static double _followScaling = 1d;
    // 以下位置均为设备像素下的弹窗窗口原点（透明外框左上角，壳体再向右下偏移一个发光留白）。
    private static double _targetX;
    private static double _targetY;
    private static double _displayedX;
    private static double _displayedY;
    // 显示位置 = 最新落点 + 位移余量。落点跟着光标移动；翻转时把新旧落点之差留给临界阻尼弹簧消去。
    // 这样光标途中折返只会改写落点或重新计算余量，动画不会重头开始，也就没有重启造成的顿挫。
    private static double _offsetX;
    private static double _offsetY;
    private static double _offsetVelX;
    private static double _offsetVelY;
    private static long _moveStamp;
    private static bool _sideReady;
    private static bool _sideRight = true;
    private static bool _sideBelow = true;
    private static bool _revealPending;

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
        _ResetMotion();
        var followsPointer = _FollowsPointer(target);
        _flyout.ShouldUseOverlayLayer = followsPointer && _FitsOverlay(target);
        if (followsPointer)
        {
            _ConfigureFollowPlacement();
            _revealPending = true;
        }
        else
        {
            _flyout.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.All;
            _flyout.PlacementRect = null;
            _flyout.Placement =
                placement == PlacementMode.Pointer ? PlacementMode.Bottom : placement;
        }

        _shell.LayoutUpdated += _OnShellLayoutUpdated;
        target.PointerExited += _OnTargetPointerExited;
        target.DetachedFromVisualTree += _OnTargetDetached;
        target.PointerCaptureLost += _OnTargetCaptureLost;

        _closing = false;
        _scaleOriginReady = false;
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

        // 跟随光标的提示要等首次布局拿到实际尺寸、算好不遮挡光标的落点后再显现，避免先在错误位置闪一下。
        if (!followsPointer)
            _StartReveal();
        return true;
    }

    private static void _StartReveal()
    {
        if (_shell is null) return;
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(_shell, 1d, AnimLength),
                _CreateScaleAnimation(ScaleClosed, 1d, AnimLength, true)
            },
            "Tooltip Open");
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

    /// <summary>
    ///     光标跟随的定位全部交给 Avalonia：以目标控件左上角为锚点，用 HorizontalOffset / VerticalOffset
    ///     指定可见浮层左上角相对它的偏移。关闭位置器的自动翻转/滑动，由这里自己算落点，
    ///     这样窗口只有位置器这一个移动来源，也不会出现两套定位互相打架。
    /// </summary>
    private static void _ConfigureFollowPlacement()
    {
        if (_flyout is null) return;

        _flyout.Placement = PlacementMode.AnchorAndGravity;
        _flyout.PlacementAnchor = PopupAnchor.TopLeft;
        _flyout.PlacementGravity = PopupGravity.BottomRight;
        _flyout.PlacementRect = null;
        _flyout.PlacementConstraintAdjustment = PopupPositionerConstraintAdjustment.None;
        _flyout.HorizontalOffset = 0d;
        _flyout.VerticalOffset = 0d;
    }

    private static bool _FitsOverlay(Control target)
    {
        if (_shell?.Child is not TextBlock text || TopLevel.GetTopLevel(target) is not Window owner)
            return false;

        var origin = owner.PointToScreen(default);
        var edge = owner.PointToScreen(new Point(owner.ClientSize.Width, owner.ClientSize.Height));
        if (owner.Screens.ScreenFromPoint(origin)?.WorkingArea is not { } area
            || origin.X < area.X
            || origin.Y < area.Y
            || edge.X > area.Right
            || edge.Y > area.Bottom)
            return false;

        text.Measure(Size.Infinity);
        var size = text.DesiredSize;
        const double inset = CursorGap + 2d * ShadowPad;
        return (size.Width + inset) * 2d <= owner.ClientSize.Width
            && (size.Height + inset) * 2d <= owner.ClientSize.Height;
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
            BoxShadow = _CreateGlow(),
            IsHitTestVisible = false,
            Transitions = new Transitions
            {
                new BoxShadowsTransition
                {
                    Property = Border.BoxShadowProperty,
                    Duration = TimeSpan.FromMilliseconds(GlowTransitionMilliseconds)
                }
            }
        };

        var wrap = new Grid
        {
            Margin = new Thickness(ShadowPad),
            IsHitTestVisible = false,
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

    /// <summary>主题强调色；资源缺失时退回默认强调色。</summary>
    private static Color _AccentColor()
    {
        if (Application.Current is { } application
            && application.TryFindResource("ColorObject3", out var resource))
        {
            switch (resource)
            {
                case Color color:
                    return color;
                case ISolidColorBrush { Color: var brushColor }:
                    return brushColor;
            }
        }

        return Colors.DodgerBlue;
    }

    /// <summary>边缘发光：颜色取当前主题色，模糊更小、扩散更大。</summary>
    private static BoxShadows _CreateGlow()
    {
        var accent = _AccentColor();
        return new BoxShadows(
            new BoxShadow
            {
                OffsetX = 0d,
                OffsetY = 0d,
                Blur = ShadowBlur,
                Spread = ShadowSpread,
                Color = Color.FromArgb(ShadowAlpha, accent.R, accent.G, accent.B),
                IsInset = false
            });
    }

    private static void _ApplyGlow()
    {
        if (_shell is null) return;

        var glow = _CreateGlow();
        if (_shell.BoxShadow.Equals(glow)) return;
        if (AnimationService.IsInstant)
        {
            _shell.Transitions = null;
            _shell.BoxShadow = glow;
            return;
        }
        if (_shell.Transitions is null)
            _shell.Transitions = new Transitions
            {
                new BoxShadowsTransition
                {
                    Property = Border.BoxShadowProperty,
                    Duration = TimeSpan.FromMilliseconds(GlowTransitionMilliseconds)
                }
            };
        _shell.BoxShadow = glow;
    }

    private static void _ApplyThemeBrushes()
    {
        _ApplyThemeBrushes(false);
    }

    /// <summary>按当前主题写入浮层底色；<paramref name="animate" /> 为 true 时从当前底色过渡到新主题色。</summary>
    private static void _ApplyThemeBrushes(bool animate)
    {
        if (_shell is null) return;
        _ApplyGlow();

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
        {
            _TryUpdateScaleOrigin(target);
            _WindDown();
        }
        else if (_FollowsPointer(target))
            _SyncFollow(target, point);
        else
            _TryUpdateScaleOrigin(target);
    }

    /// <summary>
    ///     浮层完成布局后窗口位置与内层尺寸才有效：此时解析缩放锚点，并记录光标跟随的起始位置。
    ///     每次布局变化都重新解析，保证光标换到另一处角落时缩放仍在鼠标所在这一侧。
    /// </summary>
    private static void _OnShellLayoutUpdated(object? sender, EventArgs e)
    {
        if (_closing || _shell is null || _target is not { } target) return;
        if (_shell.Bounds.Width <= 0d || _shell.Bounds.Height <= 0d) return;

        if (!_FollowsPointer(target))
        {
            _scaleOriginReady = _TryUpdateScaleOrigin(target);
            return;
        }

        _followScaling = _PopupScaling(target);
        if (_target is null || !ReferenceEquals(_target, target)) return;
        var cursor = target.PointToScreen(_CursorFor(target));

        if (!_followReady)
        {
            if (!_TryPlaceFollow(target, cursor, out var x, out var y, out _)) return;
            _targetX = x;
            _targetY = y;
            _displayedX = x;
            _displayedY = y;
            _followReady = true;
            _ApplyFollowOffset(x, y);
        }
        else
        {
            _FollowTo(target, cursor);
        }

        _scaleOriginReady = _TryUpdateScaleOrigin(target);

        // 首次定位完成后再开始淡入/缩放，保证显现的第一眼就在正确的一侧且不压住光标。
        if (_followReady && _revealPending)
        {
            _revealPending = false;
            _StartReveal();
        }
    }

    /// <summary>弹窗位置器换算偏移时使用的桌面缩放（macOS Retina 为 1.0，Windows / X11 与 RenderScaling 相同）。</summary>
    private static double _PopupScaling(Control target)
    {
        var scaling = (TopLevel.GetTopLevel(target) as WindowBase)?.DesktopScaling
            ?? (TopLevel.GetTopLevel(_shell) as WindowBase)?.DesktopScaling
            ?? TopLevel.GetTopLevel(target)?.RenderScaling
            ?? TopLevel.GetTopLevel(_shell)?.RenderScaling
            ?? 1d;
        return scaling > 0d && double.IsFinite(scaling) ? scaling : 1d;
    }

    private static Point _CursorFor(Control target)
    {
        if (_cursorOwner is Visual owner
            && owner.TranslatePoint(_cursorPoint, target) is { } point)
            return point;

        return new Rect(target.Bounds.Size).Center;
    }

    /// <summary>
    ///     以浮层的实际屏幕位置与光标位置判断光标落在浮层的哪个象限，
    ///     把缩放中心放到对应的那个角上。
    /// </summary>
    private static bool _TryUpdateScaleOrigin(Control target)
    {
        if (_shell is null
            || _flyout?.Child is not { } wrap
            || TopLevel.GetTopLevel(wrap) is not { } root)
            return false;

        var width = _shell.Bounds.Width;
        var height = _shell.Bounds.Height;
        if (width <= 0d || height <= 0d) return false;

        var scaling = (root as WindowBase)?.DesktopScaling ?? root.RenderScaling;
        if (scaling <= 0d) scaling = 1d;

        var cursor = target.PointToScreen(_CursorFor(target));
        var position = wrap.PointToScreen(default);
        var relativeX = (cursor.X - position.X) / (width * scaling);
        var relativeY = (cursor.Y - position.Y) / (height * scaling);

        _shell.RenderTransformOrigin = new RelativePoint(
            relativeX < 0.5d ? 0d : 1d,
            relativeY < 0.5d ? 0d : 1d,
            RelativeUnit.Relative);
        return true;
    }

    private static DoubleAnimation _CreateScaleAnimation(double from, double to, int duration, bool resolveOrigin)
    {
        var progress = 0d;
        var startProgress = 0d;
        var anchored = !resolveOrigin;
        return new DoubleAnimation(
            delta =>
            {
                progress = Math.Min(1d, progress + delta);
                if (!anchored)
                {
                    if (!_scaleOriginReady && _target is { } target)
                        _scaleOriginReady = _TryUpdateScaleOrigin(target);
                    if (!_scaleOriginReady && progress < 1d) return;

                    anchored = true;
                    startProgress = progress;
                }

                if (_scaler is null) return;
                // 等布局确定锚点后才开始计数：此前保持收起值，避免从错误的角开始放大。
                var local = startProgress >= 1d ? 1d : (progress - startProgress) / (1d - startProgress);
                var value = from + (to - from) * Math.Max(0d, local);
                _scaler.ScaleX = value;
                _scaler.ScaleY = value;
            },
            1d,
            duration);
    }

    /// <summary>
    ///     计算光标跟随的落点。壳体（不含外发光留白）始终与光标保持 <see cref="CursorGap" /> 的间距：
    ///     默认在光标右下，放不下时翻到上方/左侧；翻转带回差，避免在临界点来回抖动。
    ///     返回的坐标是可见壳体左上角的屏幕位置，单位为设备像素。
    /// </summary>
    private static bool _TryPlaceFollow(
        Control target,
        PixelPoint cursor,
        out double windowX,
        out double windowY,
        out bool sideChanged)
    {
        windowX = 0d;
        windowY = 0d;
        sideChanged = false;
        if (_shell is null || _shell.Bounds.Width <= 0d || _shell.Bounds.Height <= 0d) return false;

        var scale = _followScaling > 0d ? _followScaling : 1d;
        var shellWidth = _shell.Bounds.Width * scale;
        var shellHeight = _shell.Bounds.Height * scale;
        var gap = CursorGap * scale;
        // 四个候选落点（壳体左上角）：光标右侧/左侧、下方/上方，均保持壳体不覆盖光标。
        var rightX = cursor.X + gap;
        var leftX = cursor.X - gap - shellWidth;
        var belowY = cursor.Y + gap;
        var aboveY = cursor.Y - gap - shellHeight;

        var owner = TopLevel.GetTopLevel(target) ?? TopLevel.GetTopLevel(_shell);
        var screen = owner?.Screens?.ScreenFromPoint(cursor);
        Rect? bounds = screen?.WorkingArea is { } area
            ? new Rect(area.X, area.Y, area.Width, area.Height)
            : null;
        if (_flyout is { ShouldUseOverlayLayer: true } or { IsUsingOverlayLayer: true }
            && owner is not null)
        {
            var origin = owner.PointToScreen(default);
            var client = new Rect(
                origin.X,
                origin.Y,
                Math.Max(0d, owner.ClientSize.Width - 2d * ShadowPad) * scale,
                Math.Max(0d, owner.ClientSize.Height - 2d * ShadowPad) * scale);
            bounds = bounds?.Intersect(client) ?? client;
        }

        var right = true;
        var below = true;
        if (bounds is { } work)
        {
            var slack = FlipHysteresis * scale;
            var fitsRight = rightX >= work.Left && rightX + shellWidth <= work.Right;
            var fitsLeft = leftX >= work.Left && leftX + shellWidth <= work.Right;
            var fitsBelow = belowY >= work.Top && belowY + shellHeight <= work.Bottom;
            var fitsAbove = aboveY >= work.Top && aboveY + shellHeight <= work.Bottom;
            var prefersRight = work.Right - cursor.X >= cursor.X - work.Left;
            var prefersBelow = work.Bottom - cursor.Y >= cursor.Y - work.Top;

            // 回差只加在“离开当前一侧”时：右侧/下方是默认侧，已经放不下但溢出不超过 slack 时仍留在原侧
            // （壳体随后被钳制在工作区内，最多只吃掉一点间距），溢出更多才翻到左侧/上方。
            // 反过来从左侧/上方回到默认侧时，只要默认侧按正常边界能放下就立刻回去——不要求额外余量，
            // 这样鼠标回到原来的位置（哪怕原来就贴近边缘）时，浮层一定会跟着移回原侧。
            if (_sideReady && _sideRight)
                right = fitsRight
                    || rightX + shellWidth <= work.Right + slack
                    || !fitsLeft && prefersRight;
            else
                right = fitsRight || !fitsLeft && prefersRight;

            if (_sideReady && _sideBelow)
                below = fitsBelow
                    || belowY + shellHeight <= work.Bottom + slack
                    || !fitsAbove && prefersBelow;
            else
                below = fitsBelow || !fitsAbove && prefersBelow;

            windowX = Math.Clamp(right ? rightX : leftX, work.Left, Math.Max(work.Left, work.Right - shellWidth));
            windowY = Math.Clamp(below ? belowY : aboveY, work.Top, Math.Max(work.Top, work.Bottom - shellHeight));
        }
        else
        {
            right = !_sideReady || _sideRight;
            below = !_sideReady || _sideBelow;
            windowX = right ? rightX : leftX;
            windowY = below ? belowY : aboveY;
        }

        sideChanged = _sideReady && (right != _sideRight || below != _sideBelow);
        _sideRight = right;
        _sideBelow = below;
        _sideReady = true;
        return true;
    }

    /// <summary>
    ///     把壳体左上角应处的屏幕位置换算成目标控件坐标系下的偏移。位置器以目标控件左上角为锚点，
    ///     先按偏移定位透明外框，再加上发光留白；因此偏移正好指向壳体的屏幕位置，窗口由位置器唯一驱动。
    /// </summary>
    private static void _ApplyFollowOffset(double x, double y)
    {
        if (_flyout is null || _target is not { } target) return;
        var scale = _followScaling > 0d ? _followScaling : 1d;
        var anchor = target.PointToScreen(default);
        _flyout.HorizontalOffset = (x - anchor.X) / scale;
        _flyout.VerticalOffset = (y - anchor.Y) / scale;
    }

    /// <summary>
    ///     光标跟随。未翻转到另一侧时窗口直接跟手；发生翻转时从当前显示位置平滑滑到新落点。
    ///     所有位移都只通过 Popup 的偏移交给 Avalonia 位置器执行，不再额外调用原生 Move。
    /// </summary>
    private static void _SyncFollow(Control target, Point point)
    {
        if (!_followReady || _closing || _shell is null) return;
        var cursor = target.PointToScreen(point);
        _FollowTo(target, cursor);
    }

    private static void _FollowTo(Control target, PixelPoint cursor)
    {
        if (!_TryPlaceFollow(target, cursor, out var nextX, out var nextY, out var sideChanged)) return;
        _targetX = nextX;
        _targetY = nextY;
        if (sideChanged)
        {
            // 翻转让落点瞬移了；把“当前显示位置 − 新落点”记为弹簧的位移余量，并保留已有速度，
            // 显示位置仍然连续，不会跳回起点，也不会因为光标中途折返而重启动画。
            _offsetX = _displayedX - _targetX;
            _offsetY = _displayedY - _targetY;
            _StartFollowMove();
        }
        else if (!_moving)
        {
            _displayedX = nextX;
            _displayedY = nextY;
            _ApplyFollowOffset(nextX, nextY);
        }
        _scaleOriginReady = _TryUpdateScaleOrigin(target);
    }

    private static void _StartFollowMove()
    {
        AnimationService.CancelAnimationByName(TooltipMoveKey);
        _moving = false;
        if (Math.Abs(_offsetX) < FollowRestDistance && Math.Abs(_offsetY) < FollowRestDistance
            && Math.Abs(_offsetVelX) < FollowRestSpeed && Math.Abs(_offsetVelY) < FollowRestSpeed)
        {
            _SettleFollow();
            return;
        }

        if (AnimationService.IsInstant)
        {
            _SettleFollow();
            return;
        }

        _moving = true;
        _moveStamp = Stopwatch.GetTimestamp();
        // 仅作为渲染帧泵：每来一帧按真实经过的时间解一次弹簧，不依赖固定帧数或帧间隔是否均匀。
        AnimationService.Run(
            new DoubleAnimation(
                _ => _OnFollowFrame(),
                1d,
                MovePumpMilliseconds),
            TooltipMoveKey);
    }

    private static void _OnFollowFrame()
    {
        if (!_moving || _closing) return;
        _SampleFollowOffset(Stopwatch.GetTimestamp());
    }

    /// <summary>
    ///     临界阻尼弹簧的解析解：余量 x(t) = (x₀ + (v₀ + ωx₀)t)·e^(−ωt)，v(t) = (v₀ − ω(v₀ + ωx₀)t)·e^(−ωt)。
    ///     直接按经过的真实时间求值而不是逐帧累加，掉帧或帧间隔不匀时轨迹不变，起步速度为 0 且不会过冲。
    /// </summary>
    private static void _SampleFollowOffset(long stamp)
    {
        if (!_moving) return;
        var dt = (stamp - _moveStamp) / (double)Stopwatch.Frequency;
        if (dt <= 0d) return;
        _moveStamp = stamp;

        var omega = FollowOmega;
        var decay = Math.Exp(-omega * dt);
        var cx = _offsetVelX + omega * _offsetX;
        var cy = _offsetVelY + omega * _offsetY;
        _offsetX = (_offsetX + cx * dt) * decay;
        _offsetY = (_offsetY + cy * dt) * decay;
        _offsetVelX = (_offsetVelX - omega * cx * dt) * decay;
        _offsetVelY = (_offsetVelY - omega * cy * dt) * decay;

        if (Math.Abs(_offsetX) < FollowRestDistance && Math.Abs(_offsetY) < FollowRestDistance
            && Math.Abs(_offsetVelX) < FollowRestSpeed && Math.Abs(_offsetVelY) < FollowRestSpeed)
        {
            _SettleFollow();
            AnimationService.CancelAnimationByName(TooltipMoveKey);
            return;
        }

        _displayedX = _targetX + _offsetX;
        _displayedY = _targetY + _offsetY;
        _ApplyFollowOffset(_displayedX, _displayedY);
    }

    private static void _SettleFollow()
    {
        _moving = false;
        _offsetX = 0d;
        _offsetY = 0d;
        _offsetVelX = 0d;
        _offsetVelY = 0d;
        _displayedX = _targetX;
        _displayedY = _targetY;
        _ApplyFollowOffset(_targetX, _targetY);
    }

    private static void _StopFollowMove()
    {
        AnimationService.CancelAnimationByName(TooltipMoveKey);
        _moving = false;
        _offsetX = 0d;
        _offsetY = 0d;
        _offsetVelX = 0d;
        _offsetVelY = 0d;
    }

    private static void _ResetMotion()
    {
        _StopFollowMove();
        _followReady = false;
        _sideReady = false;
        _sideRight = true;
        _sideBelow = true;
        _revealPending = false;
        _displayedX = 0d;
        _displayedY = 0d;
        _targetX = 0d;
        _targetY = 0d;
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
        var scaleFrom = _scaler?.ScaleX ?? 1d;
        AnimationService.CancelAnimationByName("Tooltip Open");
        _StopFollowMove();
        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(shell, -shell.Opacity, AnimExit),
                _CreateScaleAnimation(scaleFrom, ScaleClosed, AnimExit, false),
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
        _ResetMotion();

        _closing = false;
        _scaleOriginReady = false;
        _DetachTarget();
        if (_shell is not null)
            _shell.LayoutUpdated -= _OnShellLayoutUpdated;
        // 过渡中途关闭或切换提示时直接落到当前主题的终值，避免浮层复用后残留中间色。
        _ApplyThemeBrushes();

        if (_flyout is not null)
            try
            {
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
            _shell.RenderTransformOrigin = new RelativePoint(0d, 0d, RelativeUnit.Relative);
        }

        if (_scaler is not null)
        {
            _scaler.ScaleX = 1d;
            _scaler.ScaleY = 1d;
        }
    }
}
