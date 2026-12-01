using System;
using PCL.Core.IO;

namespace PCL.Core.Updates;

public enum UpdateCapability
{
    SelfApply,
    PackageManager,
    Manual
}

public sealed record UpdatePolicy(
    UpdateCapability Capability,
    string InstallButtonKey)
{
    public bool SupportsInAppUpdate => Capability == UpdateCapability.SelfApply;

    public static UpdatePolicy Create(UpdateTarget target)
    {
        return target.PackageKind switch
        {
            UpdatePackageKind.Deb when target.Os == UpdateOs.Linux
                => new UpdatePolicy(
                    UpdateCapability.PackageManager,
                    "Setup.Update.PackageManager"),

            UpdatePackageKind.Rpm when target.Os == UpdateOs.Linux
                => new UpdatePolicy(
                    UpdateCapability.PackageManager,
                    "Setup.Update.PackageManager"),

            UpdatePackageKind.Portable when target.Os != UpdateOs.MacOs
                && UpdateSources.HasSource(target)
                && Directories.CanWrite(AppContext.BaseDirectory)
                => new UpdatePolicy(
                    UpdateCapability.SelfApply,
                    "Setup.Update.Install"),

            // TODO: macOS Sparkle 接入后，为 UpdatePackageKind.MacOsApp 增加独立能力。
            _ => new UpdatePolicy(
                UpdateCapability.Manual,
                "Setup.Update.OpenDownload")
        };
    }
}