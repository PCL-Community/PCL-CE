using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using PCL.Core.App;
using PCL.Core.App.IoC;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.UI.Dialogs;
using PCL.Core.Updates;
using PCL.Network;
using SineEaseInOut = Avalonia.Animation.Easings.SineEaseInOut;

namespace PCL.Views.Shell;

internal sealed class ExitFlow
{
    private const string ExitAnimationKey = "MainWindow Exit";

    private const int NativeCloseAnimationMilliseconds = 400;
    private readonly Action _finishStartupAnimation;

    private readonly Window _window;
    private bool _allowClose;

    private bool _running;
    private bool _shutdownStarted;

    public ExitFlow(Window window, Action finishStartupAnimation)
    {
        _window = window;
        _finishStartupAnimation = finishStartupAnimation;
        window.Closing += OnClosing;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose) return;
        if (e.CloseReason == WindowCloseReason.OSShutdown)
        {
            var cancellation = UpdateManager.CancelNativeUpdateAsync();
            if (cancellation.IsCompletedSuccessfully) return;
            e.Cancel = true;
            await cancellation;
            _allowClose = true;
            _window.Close();
            return;
        }

        e.Cancel = true;
        if (_running) return;
        _running = true;

        try
        {
            if (!await ConfirmDownloadingTasksAsync())
            {
                _running = false;
                return;
            }

            if (UpdateManager.IsDownloading)
                await UpdateManager.CancelNativeUpdateAsync();
            _finishStartupAnimation();
            LogWrapper.Info("UI", "收到关闭指令");
            if (OperatingSystem.IsWindows())
            {
                _window.IsHitTestVisible = false;
                await PlayCompositedExitAsync();
                FinishCustomExit();
            }
            else
            {
                PlayExitAnimation();
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "退出流程出错，直接关闭程序");
            FinishCustomExit();
        }
    }

    private static async Task<bool> ConfirmDownloadingTasksAsync()
    {
        if (!NetFacade.HasDownloadingTask()) return true;

        var result = await DialogService.Instance.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Common.Dialog.Title"),
                Content = Lang.Text("Main.Exit.HasDownloadingTask"),
                Buttons = DialogButtons.OkCancel
            });
        if (result.Button != 1) return false;

        Basics.RunInNewThread(
            () =>
            {
                LogWrapper.Info("UI", "正在强行停止任务");
                foreach (var task in Loading.loaderTaskbar.ToList()) task.Abort();
            },
            "ExitAbortTasks");
        return true;
    }

    private async Task PlayCompositedExitAsync()
    {
        var duration = AnimationService.ScaleDuration(TimeSpan.FromMilliseconds(180));
        if (duration == TimeSpan.Zero
            || !_window.IsVisible
            || _window.WindowState == WindowState.Minimized
            || _window.Content is not Control { IsLoaded: true } root
            || ElementComposition.GetElementVisual(root) is not { } visual)
            return;

        // 复用已绘制的实时缓存，退场由合成线程驱动，不依赖 UI 帧或隐藏后的回调。
        var compositor = visual.Compositor;

        visual.CenterPoint = new Vector3D(root.Bounds.Width / 2d, root.Bounds.Height / 2d, 0d);
        var scale = compositor.CreateVector3DKeyFrameAnimation();
        scale.InsertKeyFrame(0f, new Vector3D(1d, 1d, 1d));
        scale.InsertKeyFrame(1f, new Vector3D(0.88d, 0.88d, 1d));
        Start(nameof(CompositionVisual.Scale), scale);

        var slide = compositor.CreateVector3DKeyFrameAnimation();
        slide.InsertKeyFrame(0f, default);
        slide.InsertKeyFrame(1f, new Vector3D(0d, 18d, 0d), new QuadraticEaseOut());
        Start(nameof(CompositionVisual.Translation), slide);

        var tilt = compositor.CreateScalarKeyFrameAnimation();
        tilt.InsertKeyFrame(0f, 0f);
        tilt.InsertKeyFrame(1f, (float)(0.6d * Math.PI / 180d), new SineEaseInOut());
        Start(nameof(CompositionVisual.RotationAngle), tilt);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(40f / 180f, (float)root.Opacity);
        fade.InsertKeyFrame(1f, 0f, new QuadraticEaseOut());
        Start(nameof(CompositionVisual.Opacity), fade);

        await compositor
            .RequestCompositionBatchCommitAsync()
            .Rendered.WaitAsync(TimeSpan.FromMilliseconds(200));
        await Task.Delay(duration);
        return;

        void Start(string property, KeyFrameAnimation animation)
        {
            animation.Duration = duration;
            animation.StopBehavior = AnimationStopBehavior.SetToFinalValue;
            visual.StartAnimation(property, animation);
        }
    }

    private void PlayExitAnimation()
    {
        if (PlatformStartup.Shell.UsesNativeWindowAnimation)
        {
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)
                ?.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _window.Closed += async (_, _) =>
            {
                await Task.Delay(NativeCloseAnimationMilliseconds);
                ShutdownApplication();
            };
            _allowClose = true;
            _window.Close();
            return;
        }

        _window.IsHitTestVisible = false;
        if (_window.Content is not Control root || AnimationService.IsInstant || !root.IsLoaded)
        {
            ShutdownApplication();
            return;
        }

        root.RenderTransformOrigin = RelativePoint.Center;
        var scale = new ScaleTransform(1d, 1d);
        var translate = new TranslateTransform();
        var rotate = new RotateTransform();
        var group = new TransformGroup();
        group.Children.Add(rotate);
        group.Children.Add(translate);
        group.Children.Add(scale);
        root.RenderTransform = group;

        AnimationService.Run(
            new List<IAnimation>
            {
                new OpacityAnimation(
                    root,
                    -root.Opacity,
                    140,
                    40,
                    new FluentEaseOut(EasePower.Weak)),
                new DoubleAnimation(
                    value =>
                    {
                        scale.ScaleX += value;
                        scale.ScaleY += value;
                    },
                    0.88d - scale.ScaleX,
                    180),
                new DoubleAnimation(
                    value => translate.Y += value,
                    20d - translate.Y,
                    180,
                    0,
                    new FluentEaseOut(EasePower.Weak)),
                new DoubleAnimation(
                    value => rotate.Angle += value,
                    0.6d - rotate.Angle,
                    180,
                    0,
                    new FluentEaseInOut(EasePower.Weak)),
                new ActionAnimation(FinishCustomExit, true)
            },
            ExitAnimationKey);
    }

    private void FinishCustomExit()
    {
        try
        {
            if (_window.IsVisible) _window.Hide();
        }
        finally
        {
            ShutdownApplication();
        }
    }

    private async void ShutdownApplication()
    {
        if (_shutdownStarted) return;
        _shutdownStarted = true;
        _allowClose = true;
        if (UpdateManager.IsUpdateWaitingRestart)
            try
            {
                await UpdateManager.ApplyPendingUpdateAndExitAsync(false, false);
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "UI", "退出时启动更新程序失败");
            }

        await UpdateManager.CancelNativeUpdateAsync();
        try
        {
            if (Lifecycle.CurrentState >= LifecycleState.Running)
            {
                Lifecycle.Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "调用生命周期关闭失败，改用强制退出");
        }

        if (Application.Current?.ApplicationLifetime
            is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            Environment.Exit(0);
    }
}