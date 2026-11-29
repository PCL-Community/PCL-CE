using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Views;
using PlainToolkit.ObjectiveC.Runtime;

namespace PCL;

/// <summary>在融入标题栏模式下整体定位原生标题栏，使红绿灯与系统录屏指示器共用坐标系。</summary>
internal sealed class MacOsCaptionButtonLayout : IDisposable
{
    private static readonly ObjCSel StandardWindowButton = ObjCSel.FromString("standardWindowButton:");
    private static readonly ObjCSel ContentView = ObjCSel.FromString("contentView");
    private static readonly ObjCSel Superview = ObjCSel.FromString("superview");
    private static readonly ObjCSel Frame = ObjCSel.FromString("frame");
    private static readonly ObjCSel Bounds = ObjCSel.FromString("bounds");
    private static readonly ObjCSel IsFlipped = ObjCSel.FromString("isFlipped");
    private static readonly ObjCSel ConvertPointToView = ObjCSel.FromString("convertPoint:toView:");
    private static readonly ObjCSel SetFrameOrigin = ObjCSel.FromString("setFrameOrigin:");
    private static readonly ObjCSel LayoutSubtreeIfNeeded = ObjCSel.FromString("layoutSubtreeIfNeeded");
    private static readonly ObjCSel Retain = ObjCSel.FromString("retain");
    private static readonly ObjCSel Release = ObjCSel.FromString("release");

    private const double ContentSpacing = 12d;
    private const int MaximumRetries = 20;
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMilliseconds(50);

    private readonly MainWindow _window;
    private readonly double _left;
    private readonly double _verticalOffset;
    private readonly double _minimumLeadingInset;
    private readonly Dictionary<nuint, OriginalPosition> _originalPositions = [];
    private readonly Dictionary<nint, byte> _decorationVisibility = [];
    private OriginalContainerPosition? _originalContainer;
    private MacOsNativeResizeObserver? _nativeResizeObserver;
    private bool _unified;
    private bool _applying;
    private double? _leadingInset;
    private bool _updateQueued;
    private DispatcherTimer? _retryTimer;
    private int _retryCount;
    private int _updateVersion;

    public MacOsCaptionButtonLayout(
        MainWindow window,
        double left,
        double verticalOffset,
        double minimumLeadingInset)
    {
        _window = window;
        _left = left;
        _verticalOffset = verticalOffset;
        _minimumLeadingInset = minimumLeadingInset;
        window.Opened += OnOpened;
        window.ScalingChanged += OnScalingChanged;
        window.PropertyChanged += OnPropertyChanged;
        window.Closed += OnClosed;
    }

    public bool IsDisposed { get; private set; }

    /// <summary>在切换原生工具栏之前恢复容器位置，避免自定义偏移残留到独立标题栏。</summary>
    public void PrepareForStyleChange(bool unified)
    {
        if (IsDisposed) return;
        CancelPendingUpdate();
        _unified = false;
        ReleaseContainer(restore: true);
        var nsWindow = GetNativeWindow();
        if (!nsWindow.IsNull)
            foreach (var button in GetButtons(nsWindow))
                if (_originalPositions.TryGetValue(button.Kind, out var position)
                    && position.Handle == button.View.Value && position.Parent == button.Parent.Value)
                    button.View.SendMessage(SetFrameOrigin, position.Origin);
        _originalPositions.Clear();
        _unified = unified;
        _leadingInset = null;
    }

    public void ScheduleUpdate()
    {
        if (IsDisposed || !_unified || _updateQueued) return;
        CancelPendingUpdate();
        _updateQueued = true;
        var version = _updateVersion;
        Dispatcher.UIThread.Post(
            () =>
            {
                // 样式切换后，旧回调不能清除新一轮更新的排队标记。
                if (version != _updateVersion) return;
                _updateQueued = false;
                Update(version);
            },
            DispatcherPriority.Loaded);
    }

    public void UpdateLayout()
    {
        if (IsDisposed || !_unified || _applying) return;
        // 首次显示前以及 AppKit 重排后立即定位，不把系统默认位置留到下一轮 Dispatcher。
        CancelPendingUpdate();
        Update(_updateVersion);
    }

    private void Update(int version)
    {
        if (version != _updateVersion || _applying) return;
        if (IsDisposed || !_unified || !_window.ExtendClientAreaToDecorationsHint)
        {
            CancelPendingUpdate();
            return;
        }

        bool applied;
        _applying = true;
        try
        {
            applied = TryApply();
        }
        finally
        {
            _applying = false;
        }

        if (version != _updateVersion || applied || _retryCount >= MaximumRetries) return;

        // 原生视图可能晚于 Avalonia 的窗口事件就绪；有限延迟重试，避免持续占用 UI 线程。
        _retryCount++;
        var timer = new DispatcherTimer { Interval = RetryInterval };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (version != _updateVersion) return;
            _retryTimer = null;
            Update(version);
        };
        _retryTimer = timer;
        timer.Start();
    }

    private void CancelPendingUpdate()
    {
        _updateVersion++;
        _updateQueued = false;
        _retryCount = 0;
        _retryTimer?.Stop();
        _retryTimer = null;
    }

    private bool TryApply()
    {
        var titleBarHeight = _window.WindowDecorationMargin.Top;
        if (titleBarHeight <= 0d) return false;
        var nsWindow = GetNativeWindow();
        if (nsWindow.IsNull) return false;
        var contentView = nsWindow.SendMessage<ObjCObject>(ContentView);
        if (contentView.IsNull) return false;
        var root = contentView.SendMessage<ObjCObject>(Superview);
        if (root.IsNull) return false;
        // 先完成 AppKit 工具栏的延迟布局，否则后续原生重排会覆盖自定义位置。
        root.SendMessage(LayoutSubtreeIfNeeded);

        var buttons = GetButtons(nsWindow);
        if (buttons.Count == 0 || buttons[0].Kind != 0) return false;
        var rootBounds = ReadRect(root, Bounds);
        if (rootBounds.Size.Width <= 0d || rootBounds.Size.Height <= 0d) return false;
        var container = GetTitleBarContainer(buttons[0].Parent, root);
        if (container.IsNull || buttons.Any(button => GetTitleBarContainer(button.Parent, root).Value != container.Value))
            return false;
        var containerFrame = ReadRect(container, Frame);
        var flipped = root.SendMessage<byte>(IsFlipped) != 0;
        var topLeft = new NativePoint
        {
            X = containerFrame.Origin.X - rootBounds.Origin.X,
            Y = flipped
                ? containerFrame.Origin.Y - rootBounds.Origin.Y
                : rootBounds.Origin.Y + rootBounds.Size.Height - containerFrame.Origin.Y - containerFrame.Size.Height
        };
        if (_originalContainer is not { } original || original.View.Value != container.Value || original.Parent.Value != root.Value)
        {
            ReleaseContainer(restore: true);
            container.SendMessage(Retain);
            root.SendMessage(Retain);
            _originalContainer = new OriginalContainerPosition(container, root, topLeft, topLeft);
        }
        else
        {
            // 工具栏挂载或系统重排可能改写容器位置；先刷新基准，再处理同一轮重建的按钮。
            var nativeTopLeft = original.TopLeft;
            if (Math.Abs(topLeft.X - original.AppliedTopLeft.X) > 0.01d) nativeTopLeft.X = topLeft.X;
            if (Math.Abs(topLeft.Y - original.AppliedTopLeft.Y) > 0.01d) nativeTopLeft.Y = topLeft.Y;
            _originalContainer = original with { TopLeft = nativeTopLeft };
        }

        foreach (var button in buttons)
        {
            if (!_originalPositions.TryGetValue(button.Kind, out var position)
                || position.Parent != button.Parent.Value)
            {
                _originalPositions[button.Kind] = new OriginalPosition(
                    button.View.Value, button.Parent.Value, GetNativeButtonOrigin(button, root, container));
                position = _originalPositions[button.Kind];
            }
            else if (position.Handle != button.View.Value)
            {
                // 同一个原生父视图替换按钮时，保留既有基准，不能采样含父容器偏移的位置。
                position = position with { Handle = button.View.Value };
                _originalPositions[button.Kind] = position;
            }
            // AppKit 按窗口坐标重排时会抵消父容器偏移，先恢复按钮在容器内的原生基准。
            if (Math.Abs(button.Frame.Origin.X - position.Origin.X) > 0.01d
                || Math.Abs(button.Frame.Origin.Y - position.Origin.Y) > 0.01d)
                button.View.SendMessage(SetFrameOrigin, position.Origin);
        }
        buttons = GetButtons(nsWindow);
        var close = buttons[0];

        // 原生顶边高光随容器下移后会落到标题栏内部；只隐藏绘制边缘的装饰层。
        SetTitleBarDecorationsHidden(container, true);

        var views = GetTitleBarViews(buttons, root);
        if (_nativeResizeObserver?.Observes(views) != true)
        {
            _nativeResizeObserver?.Dispose();
            // 录屏开始/结束会重排原生视图，但不一定触发 NSWindowDidResizeNotification。
            _nativeResizeObserver = new MacOsNativeResizeObserver(nsWindow, OnNativeLayoutChanged, views);
        }

        var currentCenter = ToRoot(close, root);
        var targetX = rootBounds.Origin.X + _left + close.Frame.Size.Width / 2d;
        var fromTop = titleBarHeight / 2d + _verticalOffset;
        var targetY = root.SendMessage<byte>(IsFlipped) != 0
            ? rootBounds.Origin.Y + fromTop
            : rootBounds.Origin.Y + rootBounds.Size.Height - fromTop;
        var dx = targetX - currentCenter.X;
        var dy = targetY - currentCenter.Y;
        var right = buttons.Max(button =>
        {
            var center = ToRoot(button, root);
            return center.X + dx + button.Frame.Size.Width / 2d - rootBounds.Origin.X;
        });

        _originalContainer = _originalContainer.Value with
        {
            AppliedTopLeft = new NativePoint { X = topLeft.X + dx, Y = topLeft.Y + (flipped ? dy : -dy) }
        };

        // 通过父容器统一施加目标偏移，使录屏胶囊、标题栏装饰与红绿灯的位置一致。
        // 保持容器尺寸及内部原生布局，AppKit 显隐按钮时也不会丢失按钮的相对位置。
        if (Math.Abs(dx) > 0.01d || Math.Abs(dy) > 0.01d)
        {
            var frame = ReadRect(container, Frame);
            container.SendMessage(SetFrameOrigin, new NativePoint
            {
                X = frame.Origin.X + dx,
                Y = frame.Origin.Y + dy
            });
        }

        var leadingInset = Math.Max(_minimumLeadingInset, right + ContentSpacing);
        if (_leadingInset != leadingInset)
        {
            _window.ApplyExtendedTitleBarLayout(leadingInset);
            _leadingInset = leadingInset;
        }

        return true;
    }

    private NativePoint GetNativeButtonOrigin(CaptionButton button, ObjCObject root, ObjCObject container)
    {
        var origin = button.Frame.Origin;
        if (_originalContainer is not { } original || original.View.Value != container.Value
            || original.Parent.Value != root.Value)
            return origin;
        var bounds = ReadRect(root, Bounds);
        var frame = ReadRect(container, Frame);
        var nativeOrigin = new NativePoint
        {
            X = bounds.Origin.X + original.TopLeft.X,
            Y = root.SendMessage<byte>(IsFlipped) != 0
                ? bounds.Origin.Y + original.TopLeft.Y
                : bounds.Origin.Y + bounds.Size.Height - original.TopLeft.Y - frame.Size.Height
        };
        var current = root.SendMessage<NativePoint, ObjCObject, NativePoint>(ConvertPointToView, frame.Origin, button.Parent);
        var native = root.SendMessage<NativePoint, ObjCObject, NativePoint>(ConvertPointToView, nativeOrigin, button.Parent);
        return new NativePoint { X = origin.X + current.X - native.X, Y = origin.Y + current.Y - native.Y };
    }

    private void SetTitleBarDecorationsHidden(ObjCObject container, bool hidden)
    {
        var decorationClass = ObjCObject.GetClass("_NSTitlebarDecorationView");
        if (decorationClass.IsNull) return;
        var children = container.SendMessage<ObjCObject>(ObjCSel.FromString("subviews"));
        var count = children.SendMessage<nuint>(ObjCSel.FromString("count"));
        for (nuint i = 0; i < count; i++)
        {
            var child = children.SendMessage<nuint, ObjCObject>(ObjCSel.FromString("objectAtIndex:"), i);
            if (child.SendMessage<ObjCObject, byte>(ObjCSel.FromString("isKindOfClass:"), decorationClass) == 0) continue;
            if (hidden)
            {
                _decorationVisibility.TryAdd(child.Value, child.SendMessage<byte>(ObjCSel.FromString("isHidden")));
                child.SendMessage(ObjCSel.FromString("setHidden:"), (byte)1);
            }
            else if (_decorationVisibility.TryGetValue(child.Value, out var original))
                child.SendMessage(ObjCSel.FromString("setHidden:"), original);
        }
    }

    private void ReleaseContainer(bool restore)
    {
        var observer = _nativeResizeObserver;
        _nativeResizeObserver = null;
        observer?.Dispose();
        if (_originalContainer is not { } original) return;
        _originalContainer = null;
        try
        {
            if (!restore || original.View.SendMessage<ObjCObject>(Superview).Value != original.Parent.Value) return;
            SetTitleBarDecorationsHidden(original.View, false);
            RestoreContainerPosition(original);
        }
        finally
        {
            _decorationVisibility.Clear();
            original.View.SendMessage(Release);
            original.Parent.SendMessage(Release);
        }
    }

    private static void RestoreContainerPosition(OriginalContainerPosition original)
    {
        var bounds = ReadRect(original.Parent, Bounds);
        var frame = ReadRect(original.View, Frame);
        original.View.SendMessage(SetFrameOrigin, new NativePoint
        {
            X = bounds.Origin.X + original.TopLeft.X,
            Y = original.Parent.SendMessage<byte>(IsFlipped) != 0
                ? bounds.Origin.Y + original.TopLeft.Y
                : bounds.Origin.Y + bounds.Size.Height - original.TopLeft.Y - frame.Size.Height
        });
    }

    private ObjCObject GetNativeWindow()
    {
        return _window.TryGetPlatformHandle()?.Handle is { } handle && handle != 0
            ? new ObjCObject(handle)
            : default;
    }

    private static ObjCObject GetTitleBarContainer(ObjCObject view, ObjCObject root)
    {
        // 从系统按钮向上找原生根视图的直接子视图，不依赖 AppKit 私有类名。
        for (var depth = 0; depth < 16 && !view.IsNull && view.Value != root.Value; depth++)
        {
            var parent = view.SendMessage<ObjCObject>(Superview);
            if (parent.Value == root.Value) return view;
            view = parent;
        }

        return default;
    }

    private static List<ObjCObject> GetTitleBarViews(List<CaptionButton> buttons, ObjCObject root)
    {
        Dictionary<nint, ObjCObject> views = [];
        foreach (var button in buttons)
        {
            var view = button.View;
            for (var depth = 0; depth < 16 && !view.IsNull && view.Value != root.Value; depth++)
            {
                views.TryAdd(view.Value, view);
                view = view.SendMessage<ObjCObject>(Superview);
            }
        }
        return views.Values.ToList();
    }

    private void OnNativeLayoutChanged()
    {
        if (IsDisposed || !_unified || _applying) return;
        UpdateLayout();
        // AppKit 可能在通知后继续替换按钮视图；重排结束后复核并更新订阅。
        ScheduleUpdate();
    }

    private static List<CaptionButton> GetButtons(ObjCObject nsWindow)
    {
        List<CaptionButton> buttons = [];
        // NSWindowButton：关闭、最小化、缩放。原生按钮及其父视图均为借用对象。
        for (nuint kind = 0; kind < 3; kind++)
        {
            var button = nsWindow.SendMessage<nuint, ObjCObject>(StandardWindowButton, kind);
            if (button.IsNull) continue;
            var parent = button.SendMessage<ObjCObject>(Superview);
            if (parent.IsNull) continue;
            var frame = ReadRect(button, Frame);
            if (frame.Size.Width <= 0d || frame.Size.Height <= 0d) continue;
            buttons.Add(new CaptionButton(kind, button, parent, frame));
        }

        return buttons;
    }

    private static NativePoint ToRoot(CaptionButton button, ObjCObject root)
    {
        return button.Parent.SendMessage<NativePoint, ObjCObject, NativePoint>(
            ConvertPointToView,
            new NativePoint
            {
                X = button.Frame.Origin.X + button.Frame.Size.Width / 2d,
                Y = button.Frame.Origin.Y + button.Frame.Size.Height / 2d
            },
            root);
    }

    private void OnOpened(object? sender, EventArgs e) => UpdateLayout();
    private void OnScalingChanged(object? sender, EventArgs e) => ScheduleUpdate();

    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowDecorationMarginProperty || e.Property == Window.WindowStateProperty)
            ScheduleUpdate();
    }

    private void OnClosed(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        CancelPendingUpdate();
        _originalPositions.Clear();
        _window.Opened -= OnOpened;
        _window.ScalingChanged -= OnScalingChanged;
        _window.PropertyChanged -= OnPropertyChanged;
        _window.Closed -= OnClosed;
        ReleaseContainer(restore: false);
    }

    private static NativeRect ReadRect(ObjCObject view, ObjCSel selector)
    {
        // x64 的 NSRect 是 32 字节结构体，需要 objc_msgSend_stret；ARM64 使用普通消息调用。
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            return view.SendMessage<NativeRect>(selector);
        ReadRectX64(out var rect, view.Value, selector.Value);
        return rect;
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend_stret", CallingConvention = CallingConvention.Cdecl)]
    private static extern void ReadRectX64(out NativeRect rect, nint receiver, nint selector);

    private readonly record struct CaptionButton(nuint Kind, ObjCObject View, ObjCObject Parent, NativeRect Frame);
    private readonly record struct OriginalPosition(nint Handle, nint Parent, NativePoint Origin);
    private readonly record struct OriginalContainerPosition(
        ObjCObject View, ObjCObject Parent, NativePoint TopLeft, NativePoint AppliedTopLeft);

    // AppKit 的 CGFloat 在 macOS ARM64/x64 上均为 double。类型供消息拦截器生成的代码使用。
    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        public double X;
        public double Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeSize
    {
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativeRect
    {
        public NativePoint Origin;
        public NativeSize Size;
    }
}
