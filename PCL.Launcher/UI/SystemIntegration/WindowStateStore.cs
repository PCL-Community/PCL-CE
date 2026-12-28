using Avalonia.Controls;
using Avalonia.Threading;
using PCL.Core.App;

namespace PCL.UI.SystemIntegration;

/// <summary>
///     窗口尺寸持久化：只保存宽高，不保存位置。主窗口始终居中显示，
///     位置持久化会让二次启动偏离屏幕中心甚至落到已拔出的副屏上。
/// </summary>
public sealed class WindowStateStore
{
    private readonly DispatcherTimer _saveTimer;
    private readonly Window _window;
    private bool _normalizing;
    private bool _restoring;
    private bool _saveEnabled;

    public WindowStateStore(Window window)
    {
        _window = window;
        _saveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            if (_window.WindowState != WindowState.Normal) return;
            _normalizing = false;
            Save();
        };

        RestoreSize();

        _window.Opened += (_, _) => NormalizeWindowState();
        _window.Closing += (_, _) => Save(true);
        _window.SizeChanged += (_, _) => ScheduleSave();
        _window.PropertyChanged += (_, e) =>
        {
            if (e.Property != Window.WindowStateProperty) return;
            NormalizeWindowState();
            ScheduleSave();
        };
    }

    private void NormalizeWindowState()
    {
        if (_normalizing || _window.WindowState != WindowState.Maximized)
            return;

        // KWin 可能在确认还原之前重复发送最大化状态，等窗口稳定后再接受下一次请求。
        _normalizing = true;
        DispatcherTimer.RunOnce(
            () =>
        {
            if (_window.WindowState == WindowState.Maximized)
                _window.WindowState = WindowState.Normal;
            ScheduleSave();
        },
            TimeSpan.FromMilliseconds(80));
    }

    public void RestoreSize()
    {
        _restoring = true;
        try
        {
            _window.Width = Math.Max(
                _window.MinWidth > 0 ? _window.MinWidth : 800d,
                States.UI.WindowWidth);
            _window.Height = Math.Max(
                _window.MinHeight > 0 ? _window.MinHeight : 520d,
                States.UI.WindowHeight);
        }
        finally
        {
            _restoring = false;
            _saveEnabled = true;
        }
    }

    private void ScheduleSave()
    {
        if (_restoring || !_saveEnabled) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void Save(bool force = false)
    {
        if (_restoring || (!_saveEnabled && !force)) return;
        if (_window.WindowState != WindowState.Normal) return;

        States.UI.WindowWidth = _window.Width;
        States.UI.WindowHeight = _window.Height;
    }
}