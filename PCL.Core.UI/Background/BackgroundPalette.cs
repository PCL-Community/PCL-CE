using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.UI.Theme;
using PCL.Core.UI.Theming;

namespace PCL.Core.UI.Background;

/// <summary>背景颜色和主题画刷的刷新逻辑；彩色渐变与纯色背景在深浅色切换时交给过渡动画从当前颜色接续。</summary>
public static class BackgroundPalette
{
    /// <summary>按当前主题刷新背景颜色。</summary>
    /// <param name="formPan">承载背景的面板。</param>
    /// <param name="animate">
    ///     为 <see langword="true" /> 且当前背景已是彩色渐变或纯色画刷时，从此刻的颜色平滑过渡到目标主题色；
    ///     <see langword="false" /> 或无法动画时直接写入终态。
    /// </param>
    public static void RefreshColor(Panel formPan, bool animate = false)
    {
        try
        {
            if (Config.Preference.Background.PlainOnly)
            {
                BackgroundSolidTransition.Cancel();
                BackgroundGradientTransition.Cancel();
                formPan.Background = Brushes.Transparent;
                return;
            }

            if (!Config.Preference.Background.BackgroundColorful)
            {
                BackgroundGradientTransition.Cancel();
                var solid = FindThemeBrush("ColorBrushBackground") ?? Brushes.Transparent;
                if (animate && BackgroundSolidTransition.TryStart(formPan, solid))
                    return;

                BackgroundSolidTransition.Cancel();
                formPan.Background = solid;
                return;
            }

            var brush = CreateColorfulBrush();
            if (animate && BackgroundGradientTransition.TryStart(formPan, brush))
            {
                BackgroundSolidTransition.Cancel();
                return;
            }

            BackgroundSolidTransition.Cancel();
            BackgroundGradientTransition.Cancel();
            formPan.Background = brush;
        }
        catch (Exception ex)
        {
            BackgroundSolidTransition.Cancel();
            BackgroundGradientTransition.Cancel();
            formPan.Background = Brushes.Transparent;
            LogWrapper.Warn("UI", $"刷新背景颜色失败：{ex.Message}");
        }
    }

    private static LinearGradientBrush CreateColorfulBrush()
    {
        var tone = ThemeService.CurrentTone;
        var (hue, _, _, _) = ThemeService.GetCurrentThemeArgs();
        var darkLight = ThemeService.IsDarkMode ? 0.2d : 1d;
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.9d, 0d, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.1d, 1d, RelativeUnit.Relative)
        };
        brush.GradientStops.Add(
            new GradientStop(
                OklabColor
                    .FromLch(0.84d * darkLight, tone.C5, hue - 15d)
                    .ToAvaloniaColor(),
                -0.1d));
        brush.GradientStops.Add(
            new GradientStop(
                OklabColor
                    .FromLch(0.96d * darkLight, tone.C7, hue)
                    .ToAvaloniaColor(),
                0.4d));
        brush.GradientStops.Add(
            new GradientStop(
                OklabColor
                    .FromLch(0.84d * darkLight, tone.C5, hue + 15d)
                    .ToAvaloniaColor(),
                1.1d));
        return brush;
    }

    private static IBrush? FindThemeBrush(string key)
    {
        return Application.Current is { } app
            && app.TryFindResource(key, out var resource)
                ? resource as IBrush
                : null;
    }
}
