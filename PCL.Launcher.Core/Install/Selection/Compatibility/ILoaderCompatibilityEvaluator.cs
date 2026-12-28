namespace PCL.Install.Selection;

/// <summary>加载器互斥冲突、OptiFine 兼容矩阵与安装警告的纯评估接口。</summary>
public interface ILoaderCompatibilityEvaluator
{
    string? GetMainLoaderConflict(InstallLoaderKind kind, InstallLoaderSelection selection);

    bool IsOptiFineCompatibleWithForge(
        GameDownload.DlOptiFineListEntry optiFine,
        GameDownload.DlForgeVersionEntry forge);

    bool IsOptiFineCompatibleWithNeoForge(
        GameDownload.DlOptiFineListEntry optiFine,
        GameDownload.DlNeoForgeListEntry neoForge);

    InstallLoaderWarningState EvaluateWarnings(
        string? minecraftName,
        InstallLoaderSelection selection);

    IReadOnlyList<string> FormatWarnings(InstallLoaderWarningState flags);
}
