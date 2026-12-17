using System.IO.Compression;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.IO;
using PCL.Core.Platform;
using PCL.Core.Utils.OS;

namespace PCL;

public static partial class GameLaunch
{
    /// <summary>各平台需要解压的 Natives 动态库后缀。Windows 仅解压 .dll，其余平台还需 .so 与 .dylib。</summary>
    private static IReadOnlyList<string> NativeLibraryExtensions =>
        ApplicationRuntime.Current.Platform.Capabilities.NativeLibraryExtensions;

    private static void McLaunchNatives(Loading.LoaderTask<List<Libraries.McLibToken>, int> loader)
    {
        using var target = new ExtractionDirectory(GetNativesFolder());

        McLaunchLog("正在解压 Natives 文件");
        var existFiles = new List<string>();
        foreach (var native in loader.input!.Where(native => native.IsNatives))
            _ExtractNativeArchive(native, target, existFiles);

        _CleanupStaleNatives(target, existFiles);
    }

    private static void _ExtractNativeArchive(
        Libraries.McLibToken native,
        ExtractionDirectory target,
        List<string> existFiles)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(new FileStream(native.LocalPath, FileMode.Open));
        }
        catch (InvalidDataException ex)
        {
            LauncherCommon.Log(ex, $"打开 Natives 文件失败（{native.LocalPath}）");
            File.Delete(native.LocalPath);
            throw new Exception(
                Lang.Text("Minecraft.Launch.Error.NativesCorrupted", native.LocalPath));
        }

        using (zip)
        {
            foreach (var entry in zip.Entries)
            {
                var fileName = entry.FullName;
                if (!NativeLibraryExtensions.Any(extension => fileName.EndsWithF(extension, true)))
                    continue;

                var filePath = target.GetPath(fileName);
                existFiles.Add(filePath);
                var originalFile = new FileInfo(filePath);
                if (originalFile.Exists && originalFile.Length == entry.Length)
                {
                    if (LauncherCommon.ModeDebug)
                        McLaunchLog($"无需解压：{filePath}");
                    continue;
                }

                using var stream = entry.Open();
                try
                {
                    using var output = target.CreateFile(fileName);
                    stream.CopyTo(output);
                }
                catch (UnauthorizedAccessException ex) when (originalFile.Exists)
                {
                    McLaunchLog($"无法替换正在使用的动态库：{filePath}，{ex.Message}");
                    break;
                }
                McLaunchLog($"已解压：{filePath}");
            }
        }
    }

    private static void _CleanupStaleNatives(ExtractionDirectory target, List<string> existFiles)
    {
        foreach (var fileName in Directory.GetFiles(target.FullName))
        {
            if (existFiles.Contains(fileName))
                continue;
            try
            {
                McLaunchLog($"删除：{fileName}");
                target.DeleteFile(Path.GetFileName(fileName));
            }
            catch (UnauthorizedAccessException ex)
            {
                McLaunchLog("删除多余文件访问被拒绝，跳过删除步骤");
                McLaunchLog($"实际的错误信息：{ex}");
                return;
            }
        }
    }

    /// <summary>获取 Natives 文件夹路径，不以路径分隔符结尾。</summary>
    private static string GetNativesFolder()
    {
        var instance = InstanceList.McMcInstanceSelected!;
        var result = Path.Combine(instance.PathInstance, $"{instance.Name}-natives");
        if (SystemInfo.IsGBKEncoding || result.IsAscii())
            return result;

        result = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".minecraft",
            "bin",
            "natives");
        return result.IsAscii()
            ? result
            : ApplicationRuntime
                .GetService<IPlatformPathService>()
                ?.GetFallbackNativesDirectory()
            ?? Path.Combine(Paths.Temp, "natives");
    }
}