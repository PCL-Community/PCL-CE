using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Platform;
using PlainToolkit.ObjectiveC.Runtime;

namespace PCL.Core.Test.Platform;

[TestClass]
[OSCondition(OperatingSystems.OSX)]
[SupportedOSPlatform("macos")]
public sealed class MacOsShortcutServiceTest
{
    [TestMethod]
    public void FindAppBundleAndMetadataBehaveAsExpected()
    {
        var service = new MacOsShortcutService();
        Assert.AreEqual("/Applications/PCL CE.app",
            MacOsShortcutService.FindAppBundle("/Applications/PCL CE.app/Contents/MacOS/PCL.Launcher"));
        Assert.AreEqual("/Applications/PCL CE.app",
            MacOsShortcutService.FindAppBundle("/Applications/PCL CE.app"));
        Assert.IsNull(MacOsShortcutService.FindAppBundle("/tmp/PCL.Launcher"));
        Assert.AreEqual(string.Empty, service.GetPreferredExtension("/Applications/PCL CE.app/Contents/MacOS/PCL.Launcher"));
        Assert.IsNull(service.GetStartMenuPath("PCL CE"));
    }

    [TestMethod]
    public void CreateValidatesTargetAndDestination()
    {
        using var sandbox = new TempSandbox();
        var service = new MacOsShortcutService();

        Assert.ThrowsExactly<PlatformNotSupportedException>(() =>
            service.Create(Path.Combine(sandbox.Root, "PCL CE"), Path.Combine(sandbox.Root, "PCL.Launcher")));

        Assert.ThrowsExactly<DirectoryNotFoundException>(() =>
            service.Create(
                Path.Combine(sandbox.Root, "PCL CE"),
                Path.Combine(sandbox.Root, "Missing.app", "Contents", "MacOS", "PCL.Launcher")));

        var (_, exe, _) = sandbox.CreateDummyAppBundle("PCL CE.app");
        var existingDir = Path.Combine(sandbox.Root, "ExistingFolder");
        Directory.CreateDirectory(existingDir);
        Assert.ThrowsExactly<IOException>(() => service.Create(existingDir, exe));
        Assert.IsTrue(Directory.Exists(existingDir));
    }

    [TestMethod]
    public void CreateWritesResolvableFinderAliasAndHandlesOverwriteAndUnicode()
    {
        using var sandbox = new TempSandbox();
        var (bundle, exe, marker) = sandbox.CreateDummyAppBundle("PCL CE 启动器.app");
        var desktop = Path.Combine(sandbox.Root, "中文桌面 空格");
        Directory.CreateDirectory(desktop);
        var service = new MacOsShortcutService();

        // 1. 新建与覆盖已有替身
        var aliasPath = Path.Combine(desktop, "PCL CE 快捷方式");
        service.Create(aliasPath, exe);
        service.Create(aliasPath, exe);
        AssertAliasResolvesToMarker(aliasPath, marker);

        // 2. 覆盖损坏软链
        var brokenLink = Path.Combine(desktop, "PCL CE Broken");
        File.CreateSymbolicLink(brokenLink, Path.Combine(sandbox.Root, "missing.app"));
        service.Create(brokenLink, exe);
        AssertAliasResolvesToMarker(brokenLink, marker);

        // 3. 覆盖旧版目录软链且不破坏原 .app
        var dirLink = Path.Combine(desktop, "PCL CE DirLink");
        Directory.CreateSymbolicLink(dirLink, bundle);
        service.Create(dirLink, exe);
        Assert.IsTrue(Directory.Exists(bundle));
        AssertAliasResolvesToMarker(dirLink, marker);
    }

    private static void AssertAliasResolvesToMarker(string aliasPath, string expectedMarker)
    {
        Assert.IsTrue(File.Exists(aliasPath));
        Assert.IsNull(new FileInfo(aliasPath).LinkTarget);
        var resolved = ResolveAliasTarget(aliasPath);
        Assert.IsNotNull(resolved);
        Assert.AreEqual(expectedMarker, File.ReadAllText(Path.Combine(resolved, "Contents", "Resources", "marker.txt")));
    }

    private static unsafe string? ResolveAliasTarget(string aliasPath)
    {
        NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
        var pool = ObjCObject.GetClass("NSAutoreleasePool")
            .SendMessage<ObjCObject>(ObjCSel.FromString("alloc"))
            .SendMessage<ObjCObject>(ObjCSel.FromString("init"));
        ObjCString? pathStr = null;
        try
        {
            var nsUrl = ObjCObject.GetClass("NSURL");
            pathStr = ObjCString.FromString(aliasPath);
            var url = nsUrl.SendMessage<ObjCString, byte, ObjCObject>(
                ObjCSel.FromString("fileURLWithPath:isDirectory:"), pathStr.Value, 0);
            nint err = 0;
            var data = nsUrl.SendMessage<ObjCObject, nint, ObjCObject>(
                ObjCSel.FromString("bookmarkDataWithContentsOfURL:error:"), url, (nint)(&err));
            if (data.IsNull) return null;

            byte stale = 0;
            err = 0;
            var target = nsUrl.SendMessage<ObjCObject, nuint, nint, nint, nint, ObjCObject>(
                ObjCSel.FromString("URLByResolvingBookmarkData:options:relativeToURL:bookmarkDataIsStale:error:"),
                data, (1u << 8) | (1u << 9), 0, (nint)(&stale), (nint)(&err));
            if (target.IsNull) return null;

            var pathObj = target.SendMessage<ObjCObject>(ObjCSel.FromString("path"));
            var utf8 = pathObj.IsNull ? 0 : pathObj.SendMessage<nint>(ObjCSel.FromString("UTF8String"));
            return utf8 == 0 ? null : Marshal.PtrToStringUTF8(utf8);
        }
        finally
        {
            if (pathStr is { } p && !p.IsNull) new ObjCObject(p.Value).SendMessage(ObjCSel.FromString("release"));
            if (!pool.IsNull) pool.SendMessage(ObjCSel.FromString("drain"));
        }
    }

    private sealed class TempSandbox : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"pcl-macos-shortcut-{Guid.NewGuid():N}");

        public TempSandbox() => Directory.CreateDirectory(Root);

        public (string BundlePath, string ExecutablePath, string Marker) CreateDummyAppBundle(string appName)
        {
            var bundlePath = Path.Combine(Root, "Apps", appName);
            Directory.CreateDirectory(Path.Combine(bundlePath, "Contents", "MacOS"));
            Directory.CreateDirectory(Path.Combine(bundlePath, "Contents", "Resources"));
            var exe = Path.Combine(bundlePath, "Contents", "MacOS", "PCL.Launcher");
            File.WriteAllText(exe, "#!/bin/sh\nexit 0\n");
            var marker = Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(bundlePath, "Contents", "Resources", "marker.txt"), marker);
            return (bundlePath, exe, marker);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, true); }
            catch { }
        }
    }
}
