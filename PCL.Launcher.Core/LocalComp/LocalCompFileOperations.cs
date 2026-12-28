using PCL.Core.Platform;

namespace PCL;

/// <summary>本地资源/数据包页共用的文件操作。页面只保留自身特有的展示与流程。</summary>
public static class LocalCompFileOperations
{
    public static string GetEntryPath(LocalComp.LocalCompFile entry)
    {
        return entry.IsFolder ? entry.ActualPath : entry.path;
    }

    public static string CsvEscape(string? value)
    {
        value ??= string.Empty;
        return value.Contains(',')
            || value.Contains('"')
            || value.Contains('\r')
            || value.Contains('\n')
                ? $"\"{value.Replace("\"", "\"\"")}\""
                : value;
    }

    public static long GetSafeSize(LocalComp.LocalCompFile entry)
    {
        try
        {
            return entry.IsFolder ? 0L : new FileInfo(GetEntryPath(entry)).Length;
        }
        catch
        {
            return 0L;
        }
    }

    public static DateTime GetSafeCreationTime(LocalComp.LocalCompFile entry)
    {
        try
        {
            return entry.IsFolder
                ? Directory.GetCreationTime(GetEntryPath(entry))
                : File.GetCreationTime(GetEntryPath(entry));
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    public static void DeleteFileToRecycleBin(string path)
    {
        if (!File.Exists(path))
            return;
        if (ApplicationRuntime.Current.Platform.RecycleBin.IsSupported(path)
            && ApplicationRuntime.Current.Platform.RecycleBin.Move(path, out _)
            == RecycleBinOutcome.Moved)
            return;
        File.Delete(path);
    }

    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 删除失败不应阻断页面刷新。
        }
    }

    public static IReadOnlyList<string> GetSelectedShareIds(
        IEnumerable<LocalComp.LocalCompFile> entries,
        IReadOnlyCollection<string> selected,
        Func<LocalComp.LocalCompFile, string> keySelector)
    {
        return
        [
            .. entries
                .Where(entry => selected.Contains(keySelector(entry)) && entry.Comp is not null)
                .Select(entry => entry.Comp!.Id)
        ];
    }

    public static List<Comp.CompProject> GetSelectedProjects(
        IEnumerable<LocalComp.LocalCompFile> entries,
        IReadOnlyCollection<string> selected,
        Func<LocalComp.LocalCompFile, string> keySelector)
    {
        return
        [
            .. entries
                .Where(entry => selected.Contains(keySelector(entry)) && entry.Comp is not null)
                .Select(entry => entry.Comp!)
        ];
    }

    public sealed class ReplacementBatch(
        IReadOnlyList<(LocalComp.LocalCompFile Entry, string DownloadPath, string TargetPath)>
            replacements)
    {
        private int _claimed;

        public int Apply(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _claimed, 1) != 0) return 0;
            var replaced = 0;
            try
            {
                foreach (var (entry, downloadPath, targetPath) in replacements)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!File.Exists(downloadPath))
                        throw new FileNotFoundException(null, downloadPath);
                    var folder = Path.GetDirectoryName(targetPath)!;
                    CompLocalUpdateRegistry.Begin(folder);
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (File.Exists(targetPath))
                            DeleteFileToRecycleBin(targetPath);
                        Directory.CreateDirectory(folder);
                        File.Move(downloadPath, targetPath, true);
                        replaced++;
                        DeletePrevious(entry.path, targetPath);
                        DeletePrevious($"{entry.path}.disabled", targetPath);
                        DeletePrevious($"{entry.path}.old", targetPath);
                    }
                    finally
                    {
                        CompLocalUpdateRegistry.End(folder);
                    }
                }

                return replaced;
            }
            catch
            {
                RemoveDownloads();
                throw;
            }
        }

        public void Discard()
        {
            if (Interlocked.Exchange(ref _claimed, 1) == 0)
                _ = Task.Run(RemoveDownloads);
        }

        private void RemoveDownloads()
        {
            foreach (var replacement in replacements)
                TryDeleteFile(replacement.DownloadPath);
        }

        private static void DeletePrevious(string path, string target)
        {
            if (!string.Equals(path, target, StringComparison.OrdinalIgnoreCase))
                DeleteFileToRecycleBin(path);
        }
    }
}