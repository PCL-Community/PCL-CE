namespace PCL.Install.Selection;

/// <summary>筛选适配目标 Minecraft 版本的附属 API 组件文件并格式化展示标题。</summary>
public interface ICompFileCompatibilityFilter
{
    IReadOnlyList<Comp.CompFile> FilterCompatible(
        IEnumerable<Comp.CompFile>? files,
        string? minecraftName);

    bool HasCompatible(IEnumerable<Comp.CompFile>? files, string? minecraftName)
    {
        return FilterCompatible(files, minecraftName).Count > 0;
    }

    Comp.CompFile? FindLatest(IEnumerable<Comp.CompFile>? files, string? minecraftName)
    {
        return FilterCompatible(files, minecraftName).FirstOrDefault();
    }

    string FormatFabricApiTitle(Comp.CompFile file, string? minecraftName);

    string FormatSelectedFabricApi(Comp.CompFile file, string? minecraftName);

    string FormatLegacyFabricApiTitle(Comp.CompFile file);

    string FormatOptiFabricTitle(Comp.CompFile file);
}