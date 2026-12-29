using PCL.Core.IO;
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
        private const string BackupPrefix = ".pcl-";

        private readonly TaskCompletionSource _finished =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _claimed;

        public int ReplacedCount { get; private set; }

        public string? RollbackError { get; private set; }

        internal static bool IsBackupFolder(ReadOnlySpan<char> name)
        {
            return name.Length == BackupPrefix.Length + 32
                && name.StartsWith(BackupPrefix, StringComparison.Ordinal)
                && Guid.TryParseExact(name[BackupPrefix.Length..], "N", out _);
        }

        public int Apply(CancellationToken cancellationToken)
        {
            if (Interlocked.Exchange(ref _claimed, 1) != 0) return 0;
            try
            {
                ReplacedCount = ApplyCore(cancellationToken);
                return ReplacedCount;
            }
            finally
            {
                _finished.TrySetResult();
            }
        }

        private int ApplyCore(CancellationToken cancellationToken)
        {
            var backups = new List<(string Original, string Backup)>();
            var backupFolders = new HashSet<string>(StringComparer.Ordinal);
            var backupName = $"{BackupPrefix}{Guid.NewGuid():N}";
            var committed = false;
            var installed = new HashSet<string>(replacements.Count, StringComparer.Ordinal);
            try
            {
                foreach (var (entry, downloadPath, targetPath) in replacements)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!File.Exists(downloadPath))
                        throw new FileNotFoundException(null, downloadPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                    Backup(entry.path);
                    Backup($"{entry.path}.disabled");
                    Backup($"{entry.path}.old");
                    Backup(targetPath);
                }

                foreach (var (_, downloadPath, targetPath) in replacements)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (installed.Contains(targetPath)
                        && Files.GetFileSha256(downloadPath) is { Length: > 0 } hash
                        && hash == Files.GetFileSha256(targetPath))
                    {
                        File.Delete(downloadPath);
                        continue;
                    }

                    File.Move(downloadPath, targetPath);
                    installed.Add(targetPath);
                }

                cancellationToken.ThrowIfCancellationRequested();
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    foreach (var path in installed)
                        try
                        {
                            File.Delete(path);
                        }
                        catch (Exception ex)
                        {
                            RollbackError ??= ex.Message;
                            LauncherCommon.Log(ex, $"撤销替换文件 {path} 失败");
                        }

                    RemoveDownloads();
                }

                foreach (var (original, backup) in backups)
                    try
                    {
                        if (committed)
                            DeleteFileToRecycleBin(backup);
                        else
                            File.Move(backup, original);
                    }
                    catch (Exception ex)
                    {
                        if (!committed)
                            RollbackError = $"{ex.Message}{Environment.NewLine}{backup}";
                        LauncherCommon.Log(ex, $"处理 {original} 的备份 {backup} 失败");
                    }

                foreach (var folder in backupFolders)
                    try
                    {
                        Directory.Delete(folder);
                    }
                    catch (Exception ex)
                    {
                        LauncherCommon.Log(ex, $"清理备份目录 {folder} 失败");
                    }
            }

            return replacements.Count;

            void Backup(string path)
            {
                if (!File.Exists(path)) return;
                var folder = Path.Combine(Path.GetDirectoryName(path)!, backupName);
                if (backupFolders.Add(folder))
                    Directory.CreateDirectory(folder);
                var backup = Path.Combine(folder, Path.GetFileName(path));
                File.Move(path, backup);
                backups.Add((path, backup));
            }
        }

        public Task DiscardAsync()
        {
            if (Interlocked.Exchange(ref _claimed, 1) == 0)
                _ = Task.Run(() =>
                {
                    try
                    {
                        RemoveDownloads();
                    }
                    finally
                    {
                        _finished.TrySetResult();
                    }
                });
            return _finished.Task;
        }

        private void RemoveDownloads()
        {
            foreach (var replacement in replacements)
                TryDeleteFile(replacement.DownloadPath);
        }
    }
}