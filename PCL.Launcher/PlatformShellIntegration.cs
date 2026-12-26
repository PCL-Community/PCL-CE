using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Navigation;
using PCL.Views;
using PlainToolkit.ObjectiveC.Runtime;

namespace PCL;

internal interface IPlatformShellIntegration
{
    /// <summary>主窗口的打开 / 关闭动画是否由系统原生播放。</summary>
    bool UsesNativeWindowAnimation => false;

    void OnFrameworkInitialized(Application application);
    void OnWindowCreating(Window window) { }
    void OnWindowCreated(Window window);

    void BeginMoveDrag(Window window, PointerPressedEventArgs e)
    {
        window.BeginMoveDrag(e);
    }
}

internal sealed class WindowsShellIntegration : IPlatformShellIntegration
{
    private const uint WmWindowPosChanged = 0x0047;

    public void OnFrameworkInitialized(Application application)
    {
    }

    public void OnWindowCreating(Window window)
    {
        window.WindowDecorations = WindowDecorations.Full;
        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = 0d;
        WindowDrawnDecorations.SetTitleBarDecorations(window, TitleBarDecorations.None);
        window.CanMaximize = false;

        PixelRect region = default;
        Win32Properties.AddWndProcHookCallback(window, (hwnd, message, wParam, lParam, ref handled) =>
        {
            if (message == WmWindowPosChanged) ClipToClient(hwnd, ref region);
            return 0;
        });
    }

    private static void ClipToClient(nint hwnd, ref PixelRect region)
    {
        var info = new WindowInfo { Size = (uint)Marshal.SizeOf<WindowInfo>() };
        if (GetWindowInfo(hwnd, ref info) == 0) return;

        var next = new PixelRect(info.ClientLeft - info.WindowLeft, info.ClientTop - info.WindowTop,
            info.ClientRight - info.ClientLeft, info.ClientBottom - info.ClientTop);
        if (next == region || next.Width <= 0 || next.Height <= 0) return;

        region = next;
        SetWindowRgn(hwnd, CreateRectRgn(next.X, next.Y, next.Right, next.Bottom), 1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowInfo
    {
        public uint Size;
        public int WindowLeft, WindowTop, WindowRight, WindowBottom;
        public int ClientLeft, ClientTop, ClientRight, ClientBottom;
        public uint Style, ExtendedStyle, Status, BorderWidth, BorderHeight;
        public ushort WindowType, CreatorVersion;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowInfo(nint hwnd, ref WindowInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowRgn(nint hwnd, nint region, int redraw);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    public void OnWindowCreated(Window window)
    {
    }
}

internal sealed class LinuxShellIntegration : IPlatformShellIntegration
{
    public void OnFrameworkInitialized(Application application)
    {
    }

    public void OnWindowCreated(Window window)
    {
    }

    public void BeginMoveDrag(Window window, PointerPressedEventArgs e)
    {
        // KWin 会忽略 CanMaximize。原生拖动期间固定窗口尺寸，避免拖到顶边时触发最大化。
        var min = new Size(window.MinWidth, window.MinHeight);
        var max = new Size(window.MaxWidth, window.MaxHeight);
        var size = window.ClientSize;
        window.MaxWidth = window.MinWidth = size.Width;
        window.MaxHeight = window.MinHeight = size.Height;
        window.PointerEntered += Restore;
        window.PointerReleased += Restore;
        window.Deactivated += Restore;
        try
        {
            window.BeginMoveDrag(e);
        }
        catch
        {
            Restore(window, EventArgs.Empty);
            throw;
        }

        return;

        void Restore(object? sender, EventArgs args)
        {
            window.PointerEntered -= Restore;
            window.PointerReleased -= Restore;
            window.Deactivated -= Restore;
            window.MinWidth = min.Width;
            window.MinHeight = min.Height;
            window.MaxWidth = max.Width;
            window.MaxHeight = max.Height;
        }
    }
}

internal sealed class MacOsShellIntegration : IPlatformShellIntegration
{
    private static readonly ObjCSel Alloc = ObjCSel.FromString("alloc");

    private static readonly ObjCSel InitWithBytesLength =
        ObjCSel.FromString("initWithBytes:length:");

    private static readonly ObjCSel InitWithData = ObjCSel.FromString("initWithData:");
    private static readonly ObjCSel Release = ObjCSel.FromString("release");

    private static readonly ObjCSel SharedApplication =
        ObjCSel.FromString("sharedApplication");

    private static readonly ObjCSel SetApplicationIconImage =
        ObjCSel.FromString("setApplicationIconImage:");

    private static readonly ObjCSel _Hide = ObjCSel.FromString("hide:");
    private static readonly ObjCSel _HideOtherApplications = ObjCSel.FromString("hideOtherApplications:");
    private static readonly ObjCSel _UnhideAllApplications = ObjCSel.FromString("unhideAllApplications:");

    private static readonly ObjCSel _InitWithIdentifier = ObjCSel.FromString("initWithIdentifier:");
    private static readonly ObjCSel _SetAnimationBehavior = ObjCSel.FromString("setAnimationBehavior:");
    private static readonly ObjCSel _SetOpaque = ObjCSel.FromString("setOpaque:");
    private static readonly ObjCSel _SetToolbar = ObjCSel.FromString("setToolbar:");
    private static readonly ObjCSel _SetToolbarStyle = ObjCSel.FromString("setToolbarStyle:");
    private static readonly ObjCSel _SetTitlebarSeparatorStyle = ObjCSel.FromString("setTitlebarSeparatorStyle:");

    private const nint DocumentWindowAnimationBehavior = 3;
    private const nint AutomaticToolbarStyle = 0;
    private const nint UnifiedCompactToolbarStyle = 4;
    private const nint AutomaticTitlebarSeparator = 0;
    private const nint NoTitlebarSeparator = 1;
    private const double UnifiedTitleBarHeight = 50d;
    private const double UnifiedTitleBarLeadingInset = 74d;
    // 单位为逻辑点：关闭按钮的左边距，以及按钮组相对标题栏垂直居中的偏移（向下为正）。
    private const double UnifiedCaptionButtonsLeft = 18d;
    private const double UnifiedCaptionButtonsVerticalOffset = 0d;

    private static bool _frameworksLoaded;

    public bool UsesNativeWindowAnimation => true;

    public void OnFrameworkInitialized(Application application)
    {
        ApplyDockIcon();
    }

    public void OnWindowCreating(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is { } handle && handle != 0)
        {
            var nsWindow = new ObjCObject(handle);
            nsWindow.SendMessage(_SetAnimationBehavior, DocumentWindowAnimationBehavior);
            if (window is MainWindow)
                ObserveMainWindowOpaque(window, nsWindow);
        }
        if (window is MainWindow mainWindow)
        {
            mainWindow.UseSystemWindowChrome();
            var captionButtons = new MacOsCaptionButtonLayout(
                mainWindow,
                UnifiedCaptionButtonsLeft,
                UnifiedCaptionButtonsVerticalOffset,
                UnifiedTitleBarLeadingInset);
            _ApplyTitleBarStyle(mainWindow, captionButtons);
            var observer = new ConfigObserver(
                ConfigEvent.Update,
                _ => Dispatcher.UIThread.Post(() => _ApplyTitleBarStyle(mainWindow, captionButtons)));
            Config.Preference.MacTitleBarStyleConfig.Observe(observer);
            mainWindow.Closed += (_, _) => Config.Preference.MacTitleBarStyleConfig.Unobserve(observer);
        }
    }

    private static void ObserveMainWindowOpaque(Window window, ObjCObject nsWindow)
    {
        var closed = false;
        void Apply()
        {
            if (!closed)
                nsWindow.SendMessage(_SetOpaque, Config.Preference.Background.PlainOnly ? (byte)0 : (byte)1);
        }

        Apply();
        var observer = new ConfigObserver(ConfigEvent.Update, _ => Dispatcher.UIThread.Post(Apply));
        Config.Preference.Background.PlainOnlyConfig.Observe(observer);
        window.Closed += (_, _) =>
        {
            closed = true;
            Config.Preference.Background.PlainOnlyConfig.Unobserve(observer);
        };
    }

    public void OnWindowCreated(Window window)
    {
        _AttachMenus(window);
    }

    private static void _ApplyTitleBarStyle(MainWindow window, MacOsCaptionButtonLayout captionButtons)
    {
        if (captionButtons.IsDisposed) return;
        var unified = Config.Preference.MacTitleBarStyle >= 1;
        captionButtons.PrepareForStyleChange(unified);
        var height = window.Height;
        window.ExtendClientAreaToDecorationsHint = unified;
        if (unified)
        {
            _AttachUnifiedToolbar(window);
            // 先设为 0 再应用目标高度，让 Avalonia 在挂载工具栏后重新计算标题栏布局。
            window.ExtendClientAreaTitleBarHeightHint = 0d;
            window.ExtendClientAreaTitleBarHeightHint = UnifiedTitleBarHeight;
        }
        else
        {
            _ResetTitleBarStyles(window);
        }

        window.Height = height;
        window.ApplyExtendedTitleBarLayout(unified ? UnifiedTitleBarLeadingInset : 0d);
        captionButtons.UpdateLayout();
    }

    private static void _AttachUnifiedToolbar(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } handle || handle == 0) return;
        EnsureFrameworks();

        var nsWindow = new ObjCObject(handle);
        var identifier = ObjCString.FromString("PCL.TitleBar");
        try
        {
            var toolbar = ObjCObject
                .GetClass("NSToolbar")
                .SendMessage<ObjCObject>(Alloc)
                .SendMessage<nint, ObjCObject>(_InitWithIdentifier, identifier.Value);
            nsWindow.SendMessage(_SetToolbar, toolbar);
            toolbar.SendMessage(Release);
        }
        finally
        {
            if (!identifier.IsNull) new ObjCObject(identifier.Value).SendMessage(Release);
        }

        nsWindow.SendMessage(_SetToolbarStyle, UnifiedCompactToolbarStyle);
        nsWindow.SendMessage(_SetTitlebarSeparatorStyle, NoTitlebarSeparator);
    }

    private static void _ResetTitleBarStyles(Window window)
    {
        if (window.TryGetPlatformHandle()?.Handle is not { } handle || handle == 0) return;
        EnsureFrameworks();

        var nsWindow = new ObjCObject(handle);
        nsWindow.SendMessage(_SetToolbarStyle, AutomaticToolbarStyle);
        nsWindow.SendMessage(_SetTitlebarSeparatorStyle, AutomaticTitlebarSeparator);
    }

    private static void _AttachMenus(Window window)
    {
        if (Application.Current is not { } application
            || NativeMenu.GetMenu(application) is not { Items.Count: 0 } appMenu)
            return;

        appMenu.Add(
            _CreateMenuItem(
                "Main.Menu.About",
                () => _ShowPage(window, () => PageRouter.Navigate(PageIds.Setup, SubPageIds.SetupAbout))));
        appMenu.Add(new NativeMenuItemSeparator());
        appMenu.Add(
            _CreateMenuItem(
                "Main.Menu.Settings",
                () => _ShowPage(window, () => PageRouter.Navigate(PageIds.Setup)),
                new KeyGesture(Key.OemComma, KeyModifiers.Meta)));
        appMenu.Add(new NativeMenuItemSeparator());
        appMenu.Add(
            _CreateMenuItem(
                "Main.Menu.Hide",
                () => _SendToApplication(_Hide),
                new KeyGesture(Key.H, KeyModifiers.Meta)));
        appMenu.Add(
            _CreateMenuItem(
                "Main.Menu.HideOthers",
                () => _SendToApplication(_HideOtherApplications),
                new KeyGesture(Key.H, KeyModifiers.Meta | KeyModifiers.Alt)));
        appMenu.Add(_CreateMenuItem("Main.Menu.ShowAll", () => _SendToApplication(_UnhideAllApplications)));
        appMenu.Add(new NativeMenuItemSeparator());
        appMenu.Add(
            _CreateMenuItem(
                "Main.Menu.Quit",
                () => (application.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown(),
                new KeyGesture(Key.Q, KeyModifiers.Meta)));

        var windowMenu = new NativeMenu();
        windowMenu.Add(
            _CreateMenuItem(
                "Main.Menu.Minimize",
                () => window.WindowState = WindowState.Minimized,
                new KeyGesture(Key.M, KeyModifiers.Meta)));
        windowMenu.Add(
            _CreateMenuItem("Main.Menu.CloseWindow", window.Close, new KeyGesture(Key.W, KeyModifiers.Meta)));

        var windowMenuItem = new NativeMenuItem { Menu = windowMenu };
        windowMenuItem.SetLocalizedValue(NativeMenuItem.HeaderProperty, "Main.Menu.Window");
        var menuBar = new NativeMenu();
        menuBar.Add(windowMenuItem);
        NativeMenu.SetMenu(window, menuBar);
    }

    private static NativeMenuItem _CreateMenuItem(string key, Action action, KeyGesture? gesture = null)
    {
        var item = new NativeMenuItem { Gesture = gesture };
        item.SetLocalizedValue(NativeMenuItem.HeaderProperty, key);
        item.Click += (_, _) => action();
        return item;
    }

    private static void _ShowPage(Window window, Action navigate)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        navigate();
    }

    private static void _SendToApplication(ObjCSel selector)
    {
        EnsureFrameworks();
        ObjCObject
            .GetClass("NSApplication")
            .SendMessage<ObjCObject>(SharedApplication)
            .SendMessage(selector, default(ObjCObject));
    }

    private static void ApplyDockIcon()
    {
        EnsureFrameworks();

        using var stream = AssetLoader.Open(
            new Uri("avares://PCL.Launcher/Assets/Images/icon-mac.png"));
        var icon = new byte[stream.Length];
        stream.ReadExactly(icon);

        var pinned = GCHandle.Alloc(icon, GCHandleType.Pinned);
        var data = default(ObjCObject);
        var image = default(ObjCObject);
        try
        {
            data = ObjCObject
                .GetClass("NSData")
                .SendMessage<ObjCObject>(Alloc)
                .SendMessage<nint, nuint, ObjCObject>(
                    InitWithBytesLength,
                    pinned.AddrOfPinnedObject(),
                    (nuint)icon.Length);

            image = ObjCObject
                .GetClass("NSImage")
                .SendMessage<ObjCObject>(Alloc)
                .SendMessage<ObjCObject, ObjCObject>(InitWithData, data);

            data.SendMessage(Release);
            data = default;

            ObjCObject
                .GetClass("NSApplication")
                .SendMessage<ObjCObject>(SharedApplication)
                .SendMessage(SetApplicationIconImage, image);
        }
        finally
        {
            if (!data.IsNull) data.SendMessage(Release);
            if (!image.IsNull) image.SendMessage(Release);
            pinned.Free();
        }
    }

    private static void EnsureFrameworks()
    {
        if (_frameworksLoaded) return;

        NativeLibrary.Load(
            "/System/Library/Frameworks/Foundation.framework/Foundation");
        NativeLibrary.Load(
            "/System/Library/Frameworks/AppKit.framework/AppKit");
        _frameworksLoaded = true;
    }
}
