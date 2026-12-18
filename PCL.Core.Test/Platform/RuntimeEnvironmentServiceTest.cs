using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Platform;
using PCL.Platform;

namespace PCL.Core.Test.Platform;

[TestClass]
public sealed class RuntimeEnvironmentServiceTest
{
    private static readonly string _TempExe = Path.Combine(
        Path.GetTempPath(),
        "PCL",
        "PCL.Launcher.exe");

    [TestMethod]
    public void WindowsDetectsTempFolder()
    {
        var service = new WindowsRuntimeEnvironmentService();

        Assert.Contains(
            RuntimeEnvironmentIssue.TempFolder,
            service.GetIssues(_TempExe).ToList());
        Assert.Contains(
            RuntimeEnvironmentIssue.TempFolder,
            service
                .GetIssues(@"D:\Users\Steve\AppData\Local\Temp\Rar$EXa0.123\PCL.Launcher.exe")
                .ToList());
    }

    [TestMethod]
    public void WindowsDetectsSocialSoftwareFolder()
    {
        var service = new WindowsRuntimeEnvironmentService();

        foreach (
            var path in new[]
            {
                @"C:\Users\Steve\Documents\WeChat Files\wxid_abc\FileStorage\File\PCL.Launcher.exe",
                @"C:\Users\Steve\Documents\xwechat_files\wxid_abc\msg\file\PCL.Launcher.exe",
                @"C:\Users\Steve\Documents\Tencent Files\12345\FileRecv\PCL.Launcher.exe"
            })
            Assert.Contains(
                RuntimeEnvironmentIssue.SocialSoftwareFolder,
                service.GetIssues(path).ToList());
    }

    [TestMethod]
    public void WindowsIgnoresNormalFolder()
    {
        var service = new WindowsRuntimeEnvironmentService();

        foreach (
            var path in new[]
            {
                @"D:\Games\PCL\PCL.Launcher.exe",
                @"D:\Games\Tencent Files Backup\PCL.Launcher.exe",
                @"D:\Games\my_wechat_files_old\PCL.Launcher.exe"
            })
        {
            var issues = service.GetIssues(path).ToList();
            Assert.DoesNotContain(RuntimeEnvironmentIssue.TempFolder, issues);
            Assert.DoesNotContain(RuntimeEnvironmentIssue.SocialSoftwareFolder, issues);
        }
    }

    [TestMethod]
    public void LinuxDetectsTempFolder()
    {
        var service = new LinuxRuntimeEnvironmentService();
        Assert.Contains(
            RuntimeEnvironmentIssue.TempFolder,
            service.GetIssues(_TempExe).ToList());
        Assert.DoesNotContain(
            RuntimeEnvironmentIssue.TempFolder,
            service.GetIssues("/opt/pcl-ce/PCL.Launcher").ToList());
    }

    [TestMethod]
    public void MacOsIgnoresTempFolderForTranslocatedApp()
    {
        var service = new MacOsRuntimeEnvironmentService();
        var translocated = Path.GetTempPath()
            + "x/AppTranslocation/0A1B2C3D/d/PCL CE.app/Contents/MacOS/PCL.Launcher";

        Assert.Contains(
            RuntimeEnvironmentIssue.TempFolder,
            service.GetIssues(_TempExe).ToList());
        Assert.DoesNotContain(
            RuntimeEnvironmentIssue.TempFolder,
            service.GetIssues(translocated).ToList());
    }
}