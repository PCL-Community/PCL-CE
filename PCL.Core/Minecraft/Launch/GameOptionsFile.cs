using System;
using System.IO;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Minecraft.Instance;

namespace PCL.Core.Minecraft.Launch;

/// <summary>写入启动前的 options.txt 设置。</summary>
public static class GameOptionsFile
{
    public static void Apply(MinecraftInstance instance, ILaunchSettings settings)
    {
        var path = Path.Combine(instance.WorkingDirectory, "options.txt");
        if (!File.Exists(path))
        {
            var yosbr = Path.Combine(instance.WorkingDirectory, "config", "yosbr", "options.txt");
            if (File.Exists(yosbr))
            {
                Ini.Write(yosbr, "lang", "none");
                path = yosbr;
            }
        }

        if (settings.AutoChangeLanguage)
            _ApplyLanguage(instance, path);

        switch (settings.GameWindowMode)
        {
            case GameWindowSizeMode.Fullscreen:
                Ini.Write(path, "fullscreen", "true");
                break;
            case GameWindowSizeMode.Default:
                break;
            default:
                Ini.Write(path, "fullscreen", "false");
                break;
        }
    }

    private static void _ApplyLanguage(MinecraftInstance instance, string path)
    {
        var current = Ini.Read(path, "lang", "none");
        var useDefault = string.Equals(current, "none", StringComparison.OrdinalIgnoreCase)
            || !Directory.Exists(Path.Combine(instance.WorkingDirectory, "saves"));

        if (ResolveLanguage(
                current,
                useDefault,
                instance.ReleaseTime,
                instance.Info.VanillaName) is var required
            && current != required)
        {
            Ini.Write(path, "lang", "-");
            Ini.Write(path, "lang", required);
        }

        if (!useDefault)
            return;

        switch (LocalizationService.CurrentLanguage.FontProfile)
        {
            case LocalizationFontProfile.Japanese:
                Ini.Write(path, "forceUnicodeFont", "true");
                Ini.Write(path, "japaneseGlyphVariants", "true");
                break;

            case LocalizationFontProfile.SimplifiedChinese
                or LocalizationFontProfile.TraditionalChinese
                or LocalizationFontProfile.Korean:
                Ini.Write(path, "forceUnicodeFont", "true");
                break;
        }
    }

    public static string ResolveLanguage(
        string? current,
        bool useLauncherLanguage,
        DateTime releaseTime,
        string? vanillaName)
    {
        return (releaseTime, vanillaName ?? string.Empty) switch
        {
            ({ Year: > 2000 } dt, _) when dt <= new DateTime(2011, 11, 18)
                => "none",

            (_, { Length: > 0 } ver) when MinecraftVersionComparer.CompareVersionGe(ver, "13w16a")
                && MinecraftVersionComparer.CompareVersionGe("13w23b", ver)
                => "en_US",

            _ => NormalizeLanguageCode(
                useLauncherLanguage
                    ? LocalizationService.CurrentLanguage.CultureName
                    : current,
                releaseTime >= new DateTime(2012, 1, 12)
                && releaseTime <= new DateTime(2016, 6, 8))
        };
    }

    public static string NormalizeLanguageCode(string? code, bool legacyRegionCase)
    {
        var normalized = string.IsNullOrWhiteSpace(code)
            ? "none"
            : code.Replace('-', '_').Trim();
        if (string.Equals(normalized, "none", StringComparison.OrdinalIgnoreCase))
            return "none";

        var parts = normalized.Split('_', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            return normalized.ToLowerInvariant();

        var language = parts[0].ToLowerInvariant();
        var region = legacyRegionCase
            ? parts[1].ToUpperInvariant()
            : parts[1].ToLowerInvariant();
        return $"{language}_{region}";
    }
}