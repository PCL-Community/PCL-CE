using PCL.Core.App.Localization;
using PCL.UI.Controls;

namespace PCL.Views.Pages.Instance;

/// <summary>
///     实例总览顶部卡片展示的实例条目。
///     结构与实例选择页的版本条目一致（名称、描述、版本标签、图标），仅用于展示，不挂任何操作按钮。
/// </summary>
internal static class InstanceVersionItem
{
    public static MyListItem Create(MinecraftInstance instance)
    {
        var item = new MyListItem
        {
            Title = instance.Name,
            Height = 42d,
            Tag = instance,
            Type = MyListItem.CheckType.Clickable
        };
        var presentation = InstancePresentationService.Describe(instance);
        LocalizedText.TryBind(item, "Info", () => presentation.Description);

        var info = instance.Info;
        var tags = new List<string>
        {
            InstancePresentationService.GetVanillaNameDisplay(info.VanillaName)
        };
        if (info.HasForge)
            tags.Add($"Forge{MinecraftInstanceInfo.FormatVersion(info.Forge)}");
        else if (info.HasNeoForge)
            tags.Add($"NeoForge{MinecraftInstanceInfo.FormatVersion(info.NeoForge)}");
        else if (info.HasCleanroom)
            tags.Add($"Cleanroom{MinecraftInstanceInfo.FormatVersion(info.Cleanroom)}");
        else if (info.HasLabyMod)
            tags.Add($"LabyMod{MinecraftInstanceInfo.FormatVersion(info.LabyMod)}");
        else if (info.HasQuilt)
            tags.Add($"Quilt{MinecraftInstanceInfo.FormatVersion(info.Quilt)}");
        else if (info.HasFabric)
            tags.Add($"Fabric{MinecraftInstanceInfo.FormatVersion(info.Fabric)}");
        if (info.HasLiteLoader)
            tags.Add("LiteLoader");
        if (info.HasOptiFine)
            tags.Add($"OptiFine{MinecraftInstanceInfo.FormatVersion(info.OptiFine)}");
        item.PlainTags = tags;

        try
        {
            item.Logo = presentation.Logo.EndsWith(Path.Combine("PCL", "Logo.png"))
                ? Path.Combine(instance.Directory, "PCL", "Logo.png")
                : presentation.Logo;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                Lang.Text("Select.Instance.Error.IconLoad"),
                LauncherLogLevel.Hint,
                userSummary: Lang.Text("Select.Instance.Error.IconLoad"));
            item.Logo = $"{LauncherPaths.ImageRoot}Blocks/RedstoneBlock.png";
        }

        return item;
    }
}