using PCL.Core.App;
using PCL.Core.App.Localization;

namespace PCL;

public sealed record InstancePresentation(
    string Description,
    string Logo,
    bool IsLogoCustom);

/// <summary>实例列表和实例页使用的描述与图标展示。</summary>
public static class InstancePresentationService
{
    public static InstancePresentation Describe(MinecraftInstance instance)
    {
        var directory = instance.Directory;
        var relativeLogo = Path.Combine("PCL", "Logo.png");
        var customLogoExists = File.Exists(Path.Combine(directory, relativeLogo));

        var (logo, isLogoCustom) = (
                customLogoExists,
                States.Instance.IsLogoCustom[directory],
                States.Instance.LogoPath[directory]) switch
            {
                (true, _, _)
                    => (relativeLogo, States.Instance.IsLogoCustom[directory] = true),
                (false, true, var saved) when
                    saved.EndsWith(relativeLogo, StringComparison.OrdinalIgnoreCase)
                    => (string.Empty, States.Instance.IsLogoCustom[directory] = false),
                (false, var custom, var saved)
                    => (saved, custom)
            };

        if (logo is not { Length: > 0 } || !isLogoCustom)
            logo = DefaultLogo(instance.State);

        var customDesc = States.Instance.CustomInfo[directory];
        return new InstancePresentation(
            customDesc is { Length: > 0 }
                ? customDesc
                : DefaultDescription(instance),
            logo,
            isLogoCustom);
    }

    public static string GetVanillaNameDisplay(string? vanillaName)
    {
        return vanillaName is not { Length: > 0 } or MinecraftInstanceInfo.UnknownVanillaName
            ? Lang.Text("Minecraft.Version.Unknown")
            : vanillaName;
    }

    public static string DefaultDescription(MinecraftInstance instance)
    {
        if (instance.State is MinecraftInstanceState.Error)
            return DescribeError(instance);

        var info = instance.Info;
        var modLoaderInfo = string.Concat(
            (string[])
            [
                .. info.HasForge
                    ? (string[])[$", Forge{MinecraftInstanceInfo.FormatVersion(info.Forge)}"]
                    : [],
                .. info.HasNeoForge
                    ? (string[])[$", NeoForge{MinecraftInstanceInfo.FormatVersion(info.NeoForge)}"]
                    : [],
                .. info.HasCleanroom
                    ? (string[])
                    [$", Cleanroom{MinecraftInstanceInfo.FormatVersion(info.Cleanroom)}"]
                    : [],
                .. info.HasLabyMod
                    ? (string[])[$", LabyMod{MinecraftInstanceInfo.FormatVersion(info.LabyMod)}"]
                    : [],
                .. info.HasFabric
                    ? (string[])[$", Fabric{MinecraftInstanceInfo.FormatVersion(info.Fabric)}"]
                    : [],
                .. info.HasQuilt
                    ? (string[])[$", Quilt{MinecraftInstanceInfo.FormatVersion(info.Quilt)}"]
                    : [],
                .. info.HasLegacyFabric
                    ? (string[])
                    [$", Legacy Fabric{MinecraftInstanceInfo.FormatVersion(info.LegacyFabric)}"]
                    : [],
                .. info.HasOptiFine
                    ? (string[])
                    [$", OptiFine{MinecraftInstanceInfo.FormatVersion(info.OptiFine, true)}"]
                    : [],
                .. info.HasLiteLoader
                    ? (string[])[", LiteLoader"]
                    : []
            ]);

        var description = (instance.State, info) switch
        {
            (MinecraftInstanceState.Old, _)
                => Lang.Text("Select.Instance.Description.Old"),

            (MinecraftInstanceState.Fool, { VanillaName: var name })
                => Lang.Text("Select.Instance.Description.AprilFools", name),

            (MinecraftInstanceState.Snapshot, { Reliable: false })
                => Lang.Text("Select.Instance.Description.Snapshot.Unknown"),

            (MinecraftInstanceState.Snapshot, { VanillaName: var name })
                => Lang.Text(
                    "Select.Instance.Description.Snapshot",
                    name.Replace("-snapshot", string.Empty)),

            (MinecraftInstanceState.Original
                or MinecraftInstanceState.Forge
                or MinecraftInstanceState.NeoForge
                or MinecraftInstanceState.Fabric
                or MinecraftInstanceState.OptiFine
                or MinecraftInstanceState.LiteLoader
                or MinecraftInstanceState.LabyMod, { VanillaName: var name })
                when name.Contains("pre", StringComparison.OrdinalIgnoreCase)
                => Lang.Text("Select.Instance.Description.PreRelease", name),

            (MinecraftInstanceState.Original
                or MinecraftInstanceState.Forge
                or MinecraftInstanceState.NeoForge
                or MinecraftInstanceState.Fabric
                or MinecraftInstanceState.OptiFine
                or MinecraftInstanceState.LiteLoader
                or MinecraftInstanceState.LabyMod, { VanillaName: var name })
                when name.Contains("rc", StringComparison.OrdinalIgnoreCase)
                => Lang.Text("Select.Instance.Description.ReleaseCandidate", name),

            (MinecraftInstanceState.Original
                or MinecraftInstanceState.Forge
                or MinecraftInstanceState.NeoForge
                or MinecraftInstanceState.Fabric
                or MinecraftInstanceState.OptiFine
                or MinecraftInstanceState.LiteLoader
                or MinecraftInstanceState.LabyMod, { VanillaName: var name })
                when name.Contains("experimental", StringComparison.OrdinalIgnoreCase)
                => Lang.Text("Select.Instance.Description.ExperimentalSnapshot", name),

            (_, { Reliable: true, VanillaName: var name })
                => Lang.Text("Select.Instance.Description.Release", name),

            _ => Lang.Text("Select.Instance.Description.Release.Unknown")
        };

        return $"{description}{modLoaderInfo}".Replace('_', '-');
    }

    private static string DescribeError(MinecraftInstance instance)
    {
        return instance.Error switch
        {
            MinecraftInstanceError.NotFound
                => Lang.Text("Select.Instance.Description.NotFound", instance.Name),
            MinecraftInstanceError.NoPermission
                => Lang.Text("Select.Instance.Description.NoPermission"),
            MinecraftInstanceError.InvalidJson
                => instance.ErrorMessage
                ?? Lang.Text("Select.Instance.Description.ReportUnknownError"),
            MinecraftInstanceError.UnknownVersion
                => Lang.Text("Minecraft.Error.VersionNumberFetchFailed", instance.Name),
            MinecraftInstanceError.MissingInherit
                => Lang.Text("Select.Instance.Description.NeedInherit", instance.ErrorMessage),
            MinecraftInstanceError.Unknown
                => instance.ErrorMessage is { Length: > 0 } msg
                    ? $"{Lang.Text("Select.Instance.Description.UnknownError")}: {msg}"
                    : Lang.Text("Select.Instance.Description.UnknownError"),
            _ => Lang.Text("Select.Instance.Description.ReportUnknownError")
        };
    }

    private static string DefaultLogo(MinecraftInstanceState state)
    {
        return Basics.GetAppImageRootUri()
            + state switch
            {
                MinecraftInstanceState.Snapshot => "Blocks/CommandBlock.png",
                MinecraftInstanceState.Old => "Blocks/CobbleStone.png",
                MinecraftInstanceState.Forge => "Blocks/Anvil.png",
                MinecraftInstanceState.NeoForge => "Blocks/NeoForge.png",
                MinecraftInstanceState.Cleanroom => "Blocks/Cleanroom.png",
                MinecraftInstanceState.Fabric
                    or MinecraftInstanceState.LegacyFabric => "Blocks/Fabric.png",
                MinecraftInstanceState.Quilt => "Blocks/Quilt.png",
                MinecraftInstanceState.OptiFine => "Blocks/GrassPath.png",
                MinecraftInstanceState.LiteLoader => "Blocks/Egg.png",
                MinecraftInstanceState.Fool => "Blocks/GoldBlock.png",
                MinecraftInstanceState.LabyMod => "Blocks/LabyMod.png",
                MinecraftInstanceState.Original => "Blocks/Grass.png",
                _ => "Blocks/RedstoneBlock.png"
            };
    }
}