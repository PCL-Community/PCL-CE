namespace PCL.Install.Selection;

/// <summary>基于所选 Minecraft 版本与加载器后缀生成防重名实例名称。</summary>
public sealed class InstanceDefaultNameGenerator : IInstanceDefaultNameGenerator
{
    public string Generate(string? versionName, InstallLoaderSelection selection, string? mcFolder)
    {
        var baseName = (string.IsNullOrEmpty(versionName) ? "Minecraft" : versionName)
            + selection.GetSuffix();
        return GetAvailableName(mcFolder, baseName);
    }

    public static string GetAvailableName(string? mcFolder, string baseName)
    {
        if (string.IsNullOrEmpty(mcFolder))
            return baseName;

        var name = baseName;
        try
        {
            var versionsFolder = Path.Combine(mcFolder, "versions");
            var index = 2;
            while (Directory.Exists(Path.Combine(versionsFolder, name)))
            {
                name = $"{baseName} ({index})";
                index++;
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "生成默认实例名称失败");
        }

        return name;
    }
}