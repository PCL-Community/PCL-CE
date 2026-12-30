using PCL.Core.App.Localization;
using PCL.Core.Platform;

namespace PCL.Platform;

internal sealed class WindowsFontProvider : IPlatformFontProvider
{
    public string BannerFontName => "Bahnschrift";

    public IReadOnlyList<string> MonospaceFamilies =>
    [
        "Consolas",
        "Cascadia Mono",
        "Courier New"
    ];

    public IReadOnlyList<string> GetFallbackFamilies(LocalizationFontProfile profile)
    {
        return profile switch
        {
            LocalizationFontProfile.SimplifiedChinese =>
            [
                "Microsoft YaHei UI",
                "Segoe UI"
            ],
            LocalizationFontProfile.TraditionalChinese =>
            [
                "Microsoft JhengHei UI",
                "Microsoft YaHei UI",
                "Segoe UI"
            ],
            LocalizationFontProfile.Japanese =>
            [
                "Yu Gothic UI",
                "Microsoft YaHei UI",
                "Segoe UI"
            ],
            LocalizationFontProfile.Korean =>
            [
                "Malgun Gothic",
                "Microsoft YaHei UI",
                "Segoe UI"
            ],
            _ =>
            [
                "Segoe UI",
                "Microsoft YaHei UI"
            ]
        };
    }
}