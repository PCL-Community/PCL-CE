using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Utils.Codecs;
using PCL.Core.Utils.OS;
using PCL.Core.Utils.Secret;

namespace PCL;

internal sealed class CrashReportExporter
{
    private const string ReportFolderName = "Report";
    private const string RawOutputFileName = "游戏崩溃前的输出.log";
    private const string LauncherLogFileName = "PCL CE 启动器日志.log";
    private const string EnvironmentFileName = "环境与启动信息.txt";
    private const string ModInfoFileName = "模组列表.txt";
    private static string LaunchScriptFileName => $"启动脚本{LaunchPaths.ScriptExtension}";

    public static void Export(
        CrashAnalysisContext context,
        string targetZipPath,
        IEnumerable<string>? extraFiles)
    {
        var targetFolder = Basics.GetParentPathOrEmpty(targetZipPath);
        Directory.CreateDirectory(targetFolder);

        if (File.Exists(targetZipPath))
            File.Delete(targetZipPath);

        _LogDiagnostics();

        var reportFolder = Path.Combine(context.TempFolder, ReportFolderName);

        if (Directory.Exists(reportFolder))
            CrashFileIo.DeleteDirectory(reportFolder);

        Directory.CreateDirectory(reportFolder);

        try
        {
            foreach (var outputFile in _CollectOutputFiles(context, extraFiles))
                _CopyFileToReport(reportFolder, outputFile);

            _WriteEnvironmentInfo(reportFolder, context.Launch);
            _WriteModInfo(reportFolder, context.Instance);

            ZipFile.CreateFromDirectory(reportFolder, targetZipPath);
        }
        finally
        {
            CrashFileIo.DeleteDirectory(reportFolder);
        }
    }

    private static void _LogDiagnostics()
    {
        try
        {
            var memory = LauncherCommon.GetMemoryInfo();
            var totalMiB = (long)memory.TotalBytes / 1024 / 1024;
            var availableMiB = (long)memory.AvailableBytes / 1024 / 1024;

            var dpiScale = Math.Round(LauncherCommon.Dpi / 96d, 2);
            LogWrapper.Info(
                "Crash",
                $"""
                 [System] Diagnostic Information:
                 OS: {RuntimeInformation.OSDescription}
                 Memory: {availableMiB} MiB / {totalMiB} MiB
                 DPI: {LauncherCommon.Dpi} ({dpiScale * 100}%)
                 MC Folder: {GameFolders.mcFolderSelected ?? "Nothing"}
                 Executable Path: {LauncherPaths.ExecutableDirectory}
                 """);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Crash", "写入诊断信息失败");
        }
    }

    private static void _CopyFileToReport(
        string reportFolder,
        string outputFile)
    {
        if (!File.Exists(outputFile))
            return;

        var fileName = _GetExportFileName(outputFile, out var fileEncoding);

        fileEncoding ??= EncodingDetector.DetectEncoding(CrashFileIo.ReadBytes(outputFile));

        var fileContent = CrashFileIo.ReadText(outputFile, fileEncoding);
        fileContent = _SanitizeFileContent(fileContent, fileName);

        CrashFileIo.WriteText(
            Path.Combine(reportFolder, fileName),
            fileContent,
            fileEncoding);

        LogWrapper.Info("Crash", $"导出文件：{fileName}，编码：{fileEncoding.HeaderName}");
    }

    private static string _GetExportFileName(
        string outputFile,
        out Encoding? fileEncoding)
    {
        fileEncoding = null;

        var fileName = Path.GetFileName(outputFile);

        switch (fileName)
        {
            case var _ when fileName == Path.GetFileName(LaunchPaths.LatestScriptPath):
                return LaunchScriptFileName;

            case "RawOutput.log":
                fileEncoding = Encoding.UTF8;
                return RawOutputFileName;
        }

        var currentLogFile = LogWrapper.CurrentLogger.CurrentLogFiles.LastOrDefault();
        var currentLogFileName = currentLogFile is null ? null : Path.GetFileName(currentLogFile);

        if (currentLogFileName != fileName) return fileName;

        fileEncoding = Encoding.UTF8;
        return LauncherLogFileName;
    }

    private static IReadOnlyList<string> _CollectOutputFiles(
        CrashAnalysisContext context,
        IEnumerable<string>? extraFiles)
    {
        if (extraFiles is not null)
            context.OutputFiles.AddRange(extraFiles);

        return context.OutputFiles;
    }

    private static string _SanitizeFileContent(
        string fileContent,
        string fileName)
    {
        var tokenMask = fileName == LaunchScriptFileName ? 'F' : '*';

        fileContent = LaunchLogFilter.FilterAccessToken(fileContent, tokenMask);
        return LaunchLogFilter.FilterUserName(fileContent, '*');
    }

    private static void _WriteEnvironmentInfo(string reportFolder, CrashLaunchInfo? launch)
    {
        var launcherLog = CrashText.BeforeFirst(
            CrashText.AfterLast(
                _ReadReportFile(reportFolder, LauncherLogFileName),
                "[Launch] ~ 基础参数 ~"),
            "开始 Minecraft 日志监控");

        var launchScript = _ReadReportFile(reportFolder, LaunchScriptFileName);

        var envInfo = new StringBuilder();

        _AppendLauncherInfo(envInfo);
        _AppendProfileInfo(envInfo, launcherLog, launch);
        _AppendInstanceInfo(envInfo, launcherLog, launchScript, launch);
        _AppendEnvironmentInfo(envInfo, launcherLog, launch);

        CrashFileIo.WriteText(
            Path.Combine(reportFolder, EnvironmentFileName),
            _SanitizeFileContent(envInfo.ToString(), EnvironmentFileName),
            Encoding.UTF8);
    }

    private static void _AppendLauncherInfo(StringBuilder builder)
    {
        builder.AppendLine(
            Lang.Text("Crash.Report.Environment.LauncherVersion", Basics.VersionName));
        builder.AppendLine(Lang.Text("Crash.Report.Environment.LauncherId", Identify.LauncherId));
        builder.AppendLine();
    }

    private static void _AppendProfileInfo(
        StringBuilder builder,
        string launcherLog,
        CrashLaunchInfo? launch)
    {
        builder.AppendLine(Lang.Text("Crash.Report.Environment.ProfileSection"));
        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.ProfileName",
                launch is null ? _ExtractLauncherValue(launcherLog, "玩家用户名：") : "***",
                launch?.AuthenticationType ?? _ExtractLauncherValue(launcherLog, "验证方式：")));
        builder.AppendLine();
    }

    private static void _AppendInstanceInfo(
        StringBuilder builder,
        string launcherLog,
        string launchScript,
        CrashLaunchInfo? launch)
    {
        builder.AppendLine(Lang.Text("Crash.Report.Environment.InstanceSection"));
        if (launch?.ExitCode is { } code)
            builder.AppendLine(Lang.Text("Watcher.ProcessExited", code));

        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.SelectedJava",
                launch?.Java ?? _ExtractLauncherValue(launcherLog, "Java 信息：")));

        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.Log4j2NoLookups",
                !launchScript.Contains(
                    "-Dlog4j2.formatMsgNoLookups=false",
                    StringComparison.OrdinalIgnoreCase)));

        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.MinecraftFolder",
                launch?.GameDirectory ?? _ExtractLauncherValue(launcherLog, "MC 文件夹：")));

        builder.AppendLine();
    }

    private static void _AppendEnvironmentInfo(
        StringBuilder builder,
        string launcherLog,
        CrashLaunchInfo? launch)
    {
        builder.AppendLine(Lang.Text("Crash.Report.Environment.EnvironmentSection"));

        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.OperatingSystem",
                SystemInfo.OSInfo,
                !SystemInfo.Is32BitSystem,
                SystemInfo.IsArm64System));

        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.Cpu",
                HardwareInfo.CpuName));

        builder.AppendLine(
            Lang.Text(
                "Crash.Report.Environment.MemoryAllocation",
                launch?.MaxHeapArgument ?? _ExtractLauncherValue(launcherLog, "分配的内存："),
                Lang.Number(HardwareInfo.SystemMemorySize / 1024d, "N2"),
                Lang.Number(HardwareInfo.SystemMemorySize, "N0")));

        for (var i = 0; i < HardwareInfo.Gpus.Count; i++)
        {
            var gpu = HardwareInfo.Gpus[i];

            builder.AppendLine(
                Lang.Text(
                    "Crash.Report.Environment.Gpu",
                    i,
                    gpu.Name,
                    _FormatGpuMemory(gpu.Memory),
                    gpu.DriverVersion));
        }
    }

    private static string _ExtractLauncherValue(
        string launcherLog,
        string key)
    {
        return CrashText
            .Between(launcherLog, key, "[")
            .TrimEnd('[')
            .Trim();
    }

    private static string _FormatGpuMemory(long memory)
    {
        return memory >= 4095L
            ? ">= " + memory
            : memory.ToString();
    }

    private static string _ReadReportFile(
        string reportFolder,
        string fileName)
    {
        var filePath = Path.Combine(reportFolder, fileName);

        return File.Exists(filePath)
            ? CrashFileIo.ReadText(filePath)
            : "";
    }

    private static void _WriteModInfo(string reportFolder, MinecraftInstance? instance)
    {
        if (instance is null)
            return;

        try
        {
            var modsFolderName = LocalComp.GetPathNameByCompType(Comp.CompType.Mod);
            var modsFolder = instance.Info.HasLabyMod
                ? Path.Combine(
                    instance.WorkingDirectory,
                    "labymod-neo",
                    "fabric",
                    instance.Info.VanillaName,
                    modsFolderName)
                : Path.Combine(instance.WorkingDirectory, modsFolderName);

            if (!Directory.Exists(modsFolder))
                return;

            var scanFolders = new List<string>
            {
                modsFolder
            };
            if (instance.Info.HasForge && instance.Info.Drop < 130)
            {
                var versionSubFolder = Path.Combine(modsFolder, instance.Info.VanillaName);
                if (Directory.Exists(versionSubFolder))
                    scanFolders.Add(versionSubFolder);
            }

            var modFilePaths = scanFolders
                .SelectMany(Directory.GetFiles)
                .Where(static path => LocalComp.LocalCompFile.IsModFile(path)
                    && !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)
                    && !path.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            var parseResults = modFilePaths.Length == 0
                ? []
                : LocalModParser.ParseManyAsync(modFilePaths)
                    .GetAwaiter()
                    .GetResult();

            var activeMods = new List<LocalComp.LocalCompFile>(modFilePaths.Length);
            for (var i = 0; i < modFilePaths.Length; i++)
            {
                var mod = new LocalComp.LocalCompFile(modFilePaths[i]);
                mod.ApplyParseResult(parseResults[i]);
                if (mod.State == LocalComp.LocalCompFile.LocalFileStatus.Fine)
                    activeMods.Add(mod);
            }

            activeMods =
            [
                .. activeMods
                    .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            ];

            var sb = new StringBuilder();
            sb.AppendLine(Lang.Text("Crash.Report.ModList.Section"));
            sb.AppendLine(Lang.Text("Crash.Report.ModList.Directory", modsFolder));
            sb.AppendLine("|-> mods");
            foreach (var mod in activeMods)
            {
                var line = "|  |-> " + (mod.Name ?? mod.FileName);
                var version = _CleanVersion(mod.Version);
                if (!string.IsNullOrWhiteSpace(version))
                    line += $" ({version})";
                if (mod.Name != mod.FileName)
                    line += $" [{mod.FileName}]";
                sb.AppendLine(line);

                if (mod.JarTree is not { NestedJars.Count: > 0 })
                    continue;

                foreach (var nested in mod.JarTree.Descendants())
                {
                    var indent = "|  " + new string(' ', nested.Depth * 2);
                    var nestedName = nested.Mods.Count > 0
                        ? string.Join(", ", nested.Mods.Select(static m =>
                            string.IsNullOrWhiteSpace(m.Name) ? m.Id : $"{m.Name} ({m.Id})"))
                        : nested.Artifact?.ToString() ?? Path.GetFileName(nested.Path);
                    var nestedVersion = nested.Mods.Count > 0
                        ? _CleanVersion(nested.Mods[0].Version)
                        : nested.Artifact?.Version;
                    var sourceTag = LocalModParser.FormatJarInJarSource(nested.Source);

                    var nestedLine = $"{indent}|-> {nestedName}";
                    if (!string.IsNullOrWhiteSpace(nestedVersion))
                        nestedLine += $" ({nestedVersion})";
                    if (!string.IsNullOrEmpty(sourceTag))
                        nestedLine += $" [JiJ:{sourceTag}]";
                    sb.AppendLine(nestedLine);
                }
            }

            CrashFileIo.WriteText(
                Path.Combine(reportFolder, ModInfoFileName),
                sb.ToString(),
                Encoding.UTF8);
            LogWrapper.Info("Crash", "已导出模组列表");
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Crash", "导出模组信息失败");
        }
    }

    private static string? _CleanVersion(string? version)
    {
        return string.IsNullOrEmpty(version) || version.Contains("${") ? null : version;
    }
}
