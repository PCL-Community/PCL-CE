using System.Globalization;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Platform;

namespace PCL.Platform;

internal sealed class LinuxFontProvider(IExternalCommandRunner runner) : IPlatformFontProvider
{
    private readonly Lazy<string?> _desktopFont = new(() => ReadDesktopFont(runner));

    private readonly Lazy<IReadOnlyList<string>> _monospaceFamilies = new(() =>
    {
        var preferred = ReadDesktopFont(runner, true);
        string[] defaults =
        [
            "Liberation Mono",
            "Ubuntu Mono",
            "Adwaita Mono",
            "Source Code Pro",
            "Noto Sans Mono",
            "DejaVu Sans Mono"
        ];
        return string.IsNullOrWhiteSpace(preferred)
            ? defaults
            : [.. defaults.Prepend(preferred).Distinct(StringComparer.OrdinalIgnoreCase)];
    });

    public IReadOnlyList<string> MonospaceFamilies => _monospaceFamilies.Value;

    public IReadOnlyList<string> GetFallbackFamilies(LocalizationFontProfile profile)
    {
        return GetFallbackFamilies(profile, _desktopFont.Value);
    }

    internal static IReadOnlyList<string> GetFallbackFamilies(
        LocalizationFontProfile profile,
        string? desktop)
    {
        var families = new List<string>();
        if (!string.IsNullOrWhiteSpace(desktop) && MatchesLanguage(desktop, profile))
        {
            families.Add(desktop);
            desktop = null;
        }

        string[] regional = profile switch
        {
            LocalizationFontProfile.SimplifiedChinese =>
            [
                "Noto Sans CJK SC",
                "Source Han Sans SC",
                "Noto Sans SC",
                "WenQuanYi Micro Hei"
            ],
            LocalizationFontProfile.TraditionalChinese =>
            [
                "Noto Sans CJK TC",
                "Source Han Sans TC",
                "Noto Sans TC"
            ],
            LocalizationFontProfile.Japanese =>
            [
                "Noto Sans CJK JP",
                "Source Han Sans",
                "Noto Sans JP"
            ],
            LocalizationFontProfile.Korean =>
            [
                "Noto Sans CJK KR",
                "Source Han Sans K",
                "Noto Sans KR"
            ],
            _ => []
        };
        families.AddRange(regional);
        if (!string.IsNullOrWhiteSpace(desktop))
            families.Add(desktop);

        families.AddRange(["Noto Sans", "DejaVu Sans"]);
        if (profile != LocalizationFontProfile.SimplifiedChinese)
            families.AddRange(["Noto Sans CJK SC", "Source Han Sans SC"]);

        return families;
    }

    private static bool MatchesLanguage(string family, LocalizationFontProfile profile)
    {
        if (profile is LocalizationFontProfile.English or LocalizationFontProfile.Other)
            return true;

        var region = family.ToUpperInvariant() switch
        {
            "MICROSOFT YAHEI"
                or "MICROSOFT YAHEI UI"
                or "微软雅黑"
                or "思源黑体"
                => "SC",
            "MICROSOFT JHENGHEI"
                or "MICROSOFT JHENGHEI UI"
                or "微軟正黑體"
                or "思源黑體"
                => "TC",
            "SOURCE HAN SANS"
                or "源ノ角ゴシック"
                or "YU GOTHIC UI"
                => "JP",
            "MALGUN GOTHIC"
                or "본고딕"
                => "KR",
            var name
                => name[(name.LastIndexOf(' ') + 1)..]
        };
        return region switch
        {
            "SC" or "CN" or "GB"
                => profile == LocalizationFontProfile.SimplifiedChinese,
            "TC" or "TW" or "HK"
                => profile == LocalizationFontProfile.TraditionalChinese,
            "JP"
                => profile == LocalizationFontProfile.Japanese,
            "KR" or "K"
                => profile == LocalizationFontProfile.Korean,
            _ => true
        };
    }

    private static string? ReadDesktopFont(IExternalCommandRunner runner, bool monospace = false)
    {
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")
            ?? Environment.GetEnvironmentVariable("XDG_SESSION_DESKTOP")
            ?? Environment.GetEnvironmentVariable("DESKTOP_SESSION")
            ?? string.Empty;
        try
        {
            if (desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase)
                || desktop.Contains("Plasma", StringComparison.OrdinalIgnoreCase))
                return ReadPlasmaFont(monospace);

            if (desktop.Contains("GNOME", StringComparison.OrdinalIgnoreCase)
                || desktop.Contains("Unity", StringComparison.OrdinalIgnoreCase))
            {
                var result = runner
                    .RunAsync(
                        "gsettings",
                        [
                            "get",
                            "org.gnome.desktop.interface",
                            monospace
                                ? "monospace-font-name"
                                : "font-name"
                        ],
                        TimeSpan.FromMilliseconds(500))
                    .GetAwaiter()
                    .GetResult();
                if (result.Succeeded)
                    return ParseGnomeFont(result.StandardOutput);
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Debug("UI", $"无法读取桌面字体：{ex.Message}");
        }

        return null;
    }

    private static string? ReadPlasmaFont(bool monospace)
    {
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(config))
            config = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config");
        var path = Path.Combine(config, "kdeglobals");
        return !File.Exists(path)
            ? null
            : ParsePlasmaFont(File.ReadLines(path), monospace);
    }

    internal static string? ParsePlasmaFont(IEnumerable<string> lines, bool monospace = false)
    {
        var key = monospace ? "fixed" : "font";
        var general = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
                general = line == "[General]";
            if (!general)
                continue;
            var separator = line.IndexOf('=');
            if (separator > 0 && line[..separator].TrimEnd() == key)
                return line[(separator + 1)..].Split(',', 2)[0].Trim();
        }

        return null;
    }

    internal static string ParseGnomeFont(string value)
    {
        var family = value.Trim().Trim('\'', '"').Trim();
        var space = family.LastIndexOf(' ');
        if (space < 0)
            return family;
        var size = family[(space + 1)..];
        if (size.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            size = size[..^2];
        if (double.TryParse(
                size,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out _))
            family = family[..space].TrimEnd();

        while ((space = family.LastIndexOf(' ')) > 0
               && family[(space + 1)..] is
                   "Regular"
                   or "Normal"
                   or "Book"
                   or "Medium"
                   or "SemiBold"
                   or "Bold"
                   or "Light"
                   or "Italic"
                   or "Oblique")
            family = family[..space].TrimEnd();
        return family;
    }
}