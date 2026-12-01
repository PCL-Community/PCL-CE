using System;
using System.Diagnostics;
using PCL.Core.Logging;

namespace PCL.Core.App.IoC;

partial class Lifecycle
{
    private static void _RunCurrentExecutable(string? arguments)
    {
        if (_requestRestartLauncher is null)
        {
            LogWrapper.Warn("Update", "重启服务未注册，无法自动重启");
            return;
        }

        try
        {
            _requestRestartLauncher.Relaunch(arguments);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Update", "重启启动器失败");
        }
    }

    private static void _KillCurrentProcess()
    {
        Process.GetCurrentProcess().Kill(true);
    }
}