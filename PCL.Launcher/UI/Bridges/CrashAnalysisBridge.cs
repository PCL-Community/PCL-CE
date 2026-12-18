namespace PCL.UI.Bridges;

/// <summary>崩溃分析：收集日志、分析原因并弹出真实结果弹窗，可导出错误报告。</summary>
public sealed class CrashAnalysisBridge : ICrashAnalysisService
{
    public void Analyze(
        int pid,
        MinecraftInstance version,
        CrashLaunchInfo launch,
        IReadOnlyList<string> logs,
        IReadOnlyList<string> outputPaths)
    {
        var runner = new CrashRunner(pid);
        runner.Collect(version.WorkingDirectory, [.. logs], launch);
        runner.Prepare();
        runner.Analyze(version);
        _ = runner.OutputAsync(false, [.. outputPaths]);
    }
}