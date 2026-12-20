using System.Text;
using McModInfo.Parser;

namespace PCL;

public sealed record LocalCompReportEntry(
    string FileName,
    string ResourceName,
    string Version,
    string ReleaseTime,
    string ModId,
    string ProjectId,
    long FileSize,
    string FilePath,
    JarNode? JarTree = null,
    bool IsComplete = true);

public static class LocalCompReportFormatter
{
    public static string FormatTxt(IEnumerable<LocalCompReportEntry> entries)
    {
        var builder = new StringBuilder();
        foreach (var entry in entries)
        {
            var rootLabel = entry.JarTree is { } root ? FormatLabel(root) : string.Empty;
            if (!entry.IsComplete)
                rootLabel = string.IsNullOrEmpty(rootLabel) ? "[Incomplete]" : rootLabel + " [Incomplete]";
            builder.AppendLine(string.IsNullOrEmpty(rootLabel)
                ? entry.FileName
                : $"{entry.FileName} - {rootLabel}");
            if (entry.JarTree is { } tree)
                AppendNested(builder, tree, 1);
        }
        return builder.ToString();
    }

    public static string FormatCsv(IEnumerable<LocalCompReportEntry> entries)
    {
        var builder = new StringBuilder();
        builder.AppendLine("文件名,资源名称,资源版本,此版本更新时间,Mod ID,对应平台工程 ID,文件大小（字节）,文件路径,内嵌摘要");
        foreach (var entry in entries)
        {
            var summary = entry.JarTree is { } tree
                ? string.Join(Environment.NewLine, (tree.Problems.Count == 0 ? tree.Descendants() : tree.DescendantsAndSelf()).Select(FormatNested))
                : string.Empty;
            if (!entry.IsComplete)
                summary = string.IsNullOrEmpty(summary) ? "[Incomplete]" : "[Incomplete]" + Environment.NewLine + summary;
            var fields = new[]
            {
                entry.FileName,
                entry.ResourceName,
                entry.Version,
                entry.ReleaseTime,
                entry.ModId,
                entry.ProjectId,
                entry.FileSize.ToString(),
                entry.FilePath,
                summary
            };
            builder.AppendLine(string.Join(',', fields.Select(LocalCompFileOperations.CsvEscape)));
        }
        return builder.ToString();
    }

    private static void AppendNested(StringBuilder builder, JarNode parent, int depth)
    {
        foreach (var nested in parent.NestedJars)
        {
            builder.Append(' ', depth * 2).Append("- ").AppendLine(FormatNested(nested));
            AppendNested(builder, nested, depth + 1);
        }
    }

    private static string FormatNested(JarNode jar)
    {
        var label = FormatLabel(jar);
        var source = LocalModParser.FormatJarInJarSource(jar.Source);
        return jar.FullPath
            + (string.IsNullOrEmpty(label) ? string.Empty : $" - {label}")
            + (string.IsNullOrEmpty(source) ? string.Empty : $" [{source}]");
    }

    private static string FormatLabel(JarNode jar)
    {
        var label = jar.Mods.Count == 0
            ? jar.Artifact?.ToString() ?? string.Empty
            : string.Join(", ", jar.Mods.Select(mod =>
            {
                var name = string.IsNullOrWhiteSpace(mod.Name) ? mod.Id : $"{mod.Name} ({mod.Id})";
                return string.IsNullOrWhiteSpace(mod.Version) ? name : $"{name} {mod.Version}";
            }));
        if (jar.Problems.Count == 0)
            return label;
        var problems = "[Problems: " + string.Join("; ", jar.Problems.Select(problem =>
            $"{problem.Kind} (entry: {problem.EntryPath})")) + "]";
        return string.IsNullOrEmpty(label) ? problems : $"{label} {problems}";
    }
}
