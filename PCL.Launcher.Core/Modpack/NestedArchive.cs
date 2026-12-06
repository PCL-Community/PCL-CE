using System.IO.Compression;
using PCL.Core.IO;
using static PCL.Loading;

namespace PCL;

public static partial class Modpack
{
    /// <summary>提取带启动器的压缩包中的整合包文件</summary>
    private static string? _ExtractNestedModpack(ZipArchive archive, out string? tempFolder)
    {
        tempFolder = null;
        var entry = archive.GetEntry("modpack.zip")
            ?? archive.GetEntry("modpack.mrpack")
            ?? archive.Entries.FirstOrDefault(candidate =>
                candidate.FullName.Split('/').Length == 2
                && candidate.Name is "modpack.zip" or "modpack.mrpack");
        if (entry is null)
            return null;

        tempFolder = LauncherCommon.GetTempFolder("Nested Modpack");
        var nestedFile = Path.Combine(tempFolder, entry.Name);
        entry.ExtractToFile(nestedFile);
        LauncherCommon.Log($"[ModPack] 安装压缩包内的整合包：{entry.FullName}");
        return nestedFile;
    }

    private static void _CleanupNestedModpackAfterInstall(
        LoaderCombo<string> loader,
        string tempFolder)
    {
        var cleanupStarted = 0;
        loader.OnStateChangedThread += (_, state, _) => CleanupIfFinished(state);
        loader.hasOnStateChangedThread = true;
        CleanupIfFinished(loader.State);
        return;

        void CleanupIfFinished(LoadState state)
        {
            if (state is not (LoadState.Finished or LoadState.Failed or LoadState.Aborted)
                || Interlocked.Exchange(ref cleanupStarted, 1) != 0)
                return;

            _ = _DeleteNestedModpackTempAsync(tempFolder);
        }
    }

    private static async Task _DeleteNestedModpackTempAsync(string tempFolder)
    {
        for (var attempt = 0; ; attempt++)
            try
            {
                Directories.DeleteDirectory(tempFolder);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 3)
            {
                await Task.Delay((attempt + 1) * 500).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, "清理内层整合包临时文件失败", LauncherLogLevel.Developer);
                return;
            }
    }
}
