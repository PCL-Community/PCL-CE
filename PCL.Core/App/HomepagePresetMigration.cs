using System;
using PCL.Core.App.Configuration;

namespace PCL.Core.App;

public static class HomepagePresetMigration
{
    private static readonly string[] _LegacyIds =
    [
        "trivia",
        "echo-cave",
        "minecraft-news",
        "daily-modpack",
        "minecraft-skin",
        "open-bmclapi",
        "pcl-manual",
        "magazine",
        "github-dashboard",
        "minecraft-update-summary",
        "news-today",
        "minecraft-knowledge",
        "modpack-recommendation",
        "bangumi",
        "pcl-announcement",
        "minecraft-official-feed"
    ];

    internal static string FromLegacy(int index)
    {
        return (uint)index < _LegacyIds.Length ? _LegacyIds[index] : $"unknown:{index}";
    }

    public static int? ToLegacy(string id)
    {
        var index = Array.IndexOf(_LegacyIds, id);
        return index >= 0 ? index : null;
    }

    [RegisterConfigEvent]
    public static ConfigEventRegistry LegacyPresetChanged =>
        new(
            Config.Preference.Homepage.LegacyPresetConfig,
            trigger: ConfigEvent.Init | ConfigEvent.Set,
            handler: e =>
            {
                var home = Config.Preference.Homepage;
                if (e.Event == ConfigEvent.Init)
                {
                    if (!home.SelectedPresetIdConfig.IsDefault()) return;
                    if (home.LegacyPresetConfig.IsDefault() && home.Type != 3) return;
                }

                home.SelectedPresetId = FromLegacy((int)e.NewValue!);
            });
}