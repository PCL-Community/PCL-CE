using PCL.Core.ApiV3;
using PCL.Core.App.Localization;

namespace PCL.Core.UI.Game;

public enum LobbyConfigurationState
{
    Loading,
    Ready,
    Disabled,
    Failed,
    UpdateRequired
}

public readonly record struct LobbyNotice(
    LobbyConfigurationState Configuration,
    LobbyHealthSnapshot? Health)
{
    public bool CanJoin =>
        Configuration == LobbyConfigurationState.Ready && Health is { BlocksLobbyUsage: false };

    public bool IsConnecting =>
        Health?.BlocksLobbyUsage != true
        && (Configuration == LobbyConfigurationState.Loading
            || (Configuration == LobbyConfigurationState.Ready && Health is null));

    public string Message =>
        (Configuration, Health) switch
        {
            (LobbyConfigurationState.UpdateRequired, _)
                => Lang.Text("Tools.GameLink.Error.UpdateRequired"),
            (_, { State: LobbyHealthState.Maintenance })
                => Lang.Text("Tools.GameLink.LobbyStatus.Maintenance"),
            (_, { State: LobbyHealthState.Unavailable })
                or (LobbyConfigurationState.Disabled, _)
                => Lang.Text("Tools.GameLink.LobbyStatus.Unavailable"),
            (LobbyConfigurationState.Failed, _)
                => Lang.Text("Tools.GameLink.LobbyStatus.ConnectFailed"),
            _
                when IsConnecting
                => Lang.Text("Tools.GameLink.Loading.ConnectingServer"),
            (_, { State: LobbyHealthState.Degraded })
                => Lang.Text("Tools.GameLink.LobbyStatus.Degraded"),
            (_, { RefreshFailed: true })
                => Lang.Text("Tools.GameLink.LobbyStatus.RefreshFailed"),
            _
                => string.Empty
        };

    public string? Details
    {
        get
        {
            if (Health is not { } health
                || Configuration == LobbyConfigurationState.UpdateRequired
                || (!health.BlocksLobbyUsage
                    && (health.State != LobbyHealthState.Degraded || !CanJoin)))
                return null;

            var services = health
                .AffectedServices
                .Where(s => health.State switch
                {
                    LobbyHealthState.Maintenance => s.Critical && s.Status == "maintenance",
                    LobbyHealthState.Unavailable => s.Critical && s.Status == "unavailable",
                    _ => s.Status != "unknown"
                })
                .Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .Select(s => s.Name.Trim())
                .Distinct()
                .ToArray();
            var details = new List<string>();
            if (services.Length > 0)
            {
                var separator = Lang.Culture.TwoLetterISOLanguageName is "zh" or "ja" or "lzh"
                    ? "、"
                    : ", ";
                details.Add(
                    Lang.Text(
                        "Tools.GameLink.LobbyStatus.Affected",
                        string.Join(separator, services)));
            }

            if (!string.IsNullOrWhiteSpace(health.DegradedReason))
                details.Add(
                    health.DegradedReason == "heartbeat_timeout"
                        ? Lang.Text("Tools.GameLink.LobbyStatus.Timeout")
                        : health.DegradedReason.Trim());
            if (health.RefreshFailed)
                details.Add(Lang.Text("Tools.GameLink.LobbyStatus.RefreshFailed"));
            return details.Count == 0 ? null : string.Join("\n", details);
        }
    }
}