using System;
using System.Drawing;
using System.IO;
using System.Runtime.Versioning;
using PCL.Core.App;

namespace PCL.Core.Utils;

[SupportedOSPlatform("windows")]
public static class WindowsIconHelper
{
    public static string GetIconPath()
    {
        var paths = Path.Combine(Paths.Temp, "icon.png");
        if (!File.Exists(paths)) _CreateIcon();

        return paths;
    }

    private static void _CreateIcon()
    {
        using var icon = Icon.ExtractAssociatedIcon(Basics.ExecutablePath)
            ?? throw new InvalidOperationException("无法提取程序图标。");
        using var bitmap = icon.ToBitmap();
        bitmap.Save(Path.Combine(Paths.Temp, "icon.png"));
    }
}