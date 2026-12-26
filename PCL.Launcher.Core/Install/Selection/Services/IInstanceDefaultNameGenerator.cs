namespace PCL.Install.Selection;

/// <summary>生成不与现有版本目录重名的默认实例名称。</summary>
public interface IInstanceDefaultNameGenerator
{
    string Generate(string? versionName, InstallLoaderSelection selection, string? mcFolder);
}
