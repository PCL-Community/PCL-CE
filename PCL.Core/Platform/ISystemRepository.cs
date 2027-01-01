using System.Threading;
using System.Threading.Tasks;
using PCL.Core.ApiV3;

namespace PCL.Core.Platform;

public enum RepositoryAction
{
    Unknown,
    Unavailable,
    ManagedExternally,
    Configure,
    SwitchChannel,
    Refresh,
    Current,
    Install,
    Restart
}

public sealed record SystemRepositoryStatus(
    RepositoryAction Action,
    string? ActiveChannel = null,
    string? InstalledVersion = null,
    string? Command = null,
    bool MayDowngrade = false);

public interface ISystemRepository
{
    Task<SystemRepositoryStatus> InspectAsync(
        string packageFormat,
        RepositoryPackage? package,
        bool runningCurrentVersion,
        CancellationToken cancellationToken);
}