using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PlainToolkit.ObjectiveC.Runtime;

namespace PCL.Platform;

[SupportedOSPlatform("macos")]
public sealed class MacOsShortcutService : IShortcutService
{
    private const nuint BookmarkCreationSuitableForBookmarkFile = 1u << 10;

    private static readonly ObjCSel Alloc = ObjCSel.FromString("alloc");
    private static readonly ObjCSel Init = ObjCSel.FromString("init");
    private static readonly ObjCSel Drain = ObjCSel.FromString("drain");
    private static readonly ObjCSel Release = ObjCSel.FromString("release");
    private static readonly ObjCSel FileUrlWithPathIsDirectory = ObjCSel.FromString("fileURLWithPath:isDirectory:");
    private static readonly ObjCSel BookmarkDataWithOptions =
        ObjCSel.FromString("bookmarkDataWithOptions:includingResourceValuesForKeys:relativeToURL:error:");
    private static readonly ObjCSel WriteBookmarkData = ObjCSel.FromString("writeBookmarkData:toURL:options:error:");
    private static readonly ObjCSel LocalizedDescription = ObjCSel.FromString("localizedDescription");
    private static readonly ObjCSel Utf8String = ObjCSel.FromString("UTF8String");
    private static bool _frameworksLoaded;

    public string GetPreferredExtension(string target) => string.Empty;

    public string GetDesktopPath(string fileName) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), fileName);

    public string? GetStartMenuPath(string fileName) => null;

    public void Create(
        string shortcutPath,
        string target,
        string? arguments = null,
        string? workingDirectory = null,
        string? description = null,
        string? icon = null)
    {
        if (string.IsNullOrWhiteSpace(shortcutPath))
            throw new ArgumentException("shortcutPath 不能为空", nameof(shortcutPath));
        if (string.IsNullOrWhiteSpace(target))
            throw new ArgumentException("targetFilePath 不能为空", nameof(target));

        var appBundle = FindAppBundle(target)
            ?? throw new PlatformNotSupportedException("仅支持为 macOS .app 应用包创建快捷方式。");
        if (!Directory.Exists(appBundle))
            throw new DirectoryNotFoundException($"找不到 macOS 应用包：{appBundle}");

        var fullShortcutPath = Path.GetFullPath(shortcutPath);
        var destinationDirectory = Path.GetDirectoryName(fullShortcutPath)
            ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(Path.GetFileName(fullShortcutPath)))
            fullShortcutPath = Path.Combine(destinationDirectory, "PCL CE");

        Directory.CreateDirectory(destinationDirectory);
        if (new FileInfo(fullShortcutPath).LinkTarget is not null || File.Exists(fullShortcutPath))
            File.Delete(fullShortcutPath);
        else if (Directory.Exists(fullShortcutPath))
            throw new IOException($"目标路径已存在同名目录：{fullShortcutPath}");

        if (!TryCreateFinderAlias(fullShortcutPath, appBundle, out var error))
        {
            throw new IOException(string.IsNullOrWhiteSpace(error)
                ? $"创建 macOS 快捷方式失败：{fullShortcutPath}"
                : $"创建 macOS 快捷方式失败：{error}");
        }

        LogWrapper.Info("Files", $"已创建 macOS 应用快捷方式：{fullShortcutPath}");
    }

    public static string? FindAppBundle(string target)
    {
        try
        {
            var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
            if (fullPath.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                return fullPath;

            var directory = new DirectoryInfo(Path.GetDirectoryName(fullPath)!);
            while (directory is not null)
            {
                if (directory.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        catch
        {
            // 路径异常时按非 .app 包处理
        }

        return null;
    }

    private static unsafe bool TryCreateFinderAlias(string aliasPath, string appBundlePath, out string? error)
    {
        if (!_frameworksLoaded)
        {
            NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
            _frameworksLoaded = true;
        }

        error = null;
        var pool = ObjCObject.GetClass("NSAutoreleasePool").SendMessage<ObjCObject>(Alloc).SendMessage<ObjCObject>(Init);
        ObjCString? bundleStr = null;
        ObjCString? aliasStr = null;
        try
        {
            var nsUrl = ObjCObject.GetClass("NSURL");
            bundleStr = ObjCString.FromString(appBundlePath);
            aliasStr = ObjCString.FromString(aliasPath);

            var bundleUrl = nsUrl.SendMessage<ObjCString, byte, ObjCObject>(FileUrlWithPathIsDirectory, bundleStr.Value, 1);
            var aliasUrl = nsUrl.SendMessage<ObjCString, byte, ObjCObject>(FileUrlWithPathIsDirectory, aliasStr.Value, 0);
            if (bundleUrl.IsNull || aliasUrl.IsNull)
                return false;

            nint errorPtr = 0;
            var data = bundleUrl.SendMessage<nuint, nint, nint, nint, ObjCObject>(
                BookmarkDataWithOptions, BookmarkCreationSuitableForBookmarkFile, 0, 0, (nint)(&errorPtr));
            if (data.IsNull)
            {
                error = ReadError(errorPtr);
                return false;
            }

            errorPtr = 0;
            if (nsUrl.SendMessage<ObjCObject, ObjCObject, nuint, nint, byte>(
                    WriteBookmarkData, data, aliasUrl, 0, (nint)(&errorPtr)) == 0)
            {
                error = ReadError(errorPtr);
                return false;
            }

            return true;
        }
        finally
        {
            if (bundleStr is { } b && !b.IsNull) new ObjCObject(b.Value).SendMessage(Release);
            if (aliasStr is { } a && !a.IsNull) new ObjCObject(a.Value).SendMessage(Release);
            if (!pool.IsNull) pool.SendMessage(Drain);
        }
    }

    private static string? ReadError(nint errorPtr)
    {
        if (errorPtr == 0) return null;
        var desc = new ObjCObject(errorPtr).SendMessage<ObjCObject>(LocalizedDescription);
        if (desc.IsNull) return null;
        var utf8 = desc.SendMessage<nint>(Utf8String);
        return utf8 == 0 ? null : Marshal.PtrToStringUTF8(utf8);
    }
}
