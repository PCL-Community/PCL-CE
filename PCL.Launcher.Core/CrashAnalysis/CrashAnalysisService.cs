using PCL.Core.Platform;

namespace PCL;

public sealed record CrashLaunchInfo(
    DateTime StartedAt,
    string AuthenticationType,
    string Java,
    string GameDirectory,
    string MaxHeapArgument,
    int? ExitCode);

/// <summary>崩溃分析服务，由 UI 程序集提供具体的 CrashAnalyzer 实现。</summary>
public interface ICrashAnalysisService
{
    void Analyze(
        int pid,
        MinecraftInstance version,
        CrashLaunchInfo launch,
        IReadOnlyList<string> logs,
        IReadOnlyList<string> outputPaths);
}

public static class CrashAnalysisService
{
    public static ICrashAnalysisService? Current =>
        ApplicationRuntime.GetService<ICrashAnalysisService>();
}