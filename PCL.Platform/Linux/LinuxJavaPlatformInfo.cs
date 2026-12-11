using System.Runtime.Versioning;
using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Java.Scanner;
using PCL.Core.Platform;

namespace PCL.Platform;

[SupportedOSPlatform("linux")]
public sealed class LinuxJavaPlatformInfo : IJavaPlatformInfo
{
    public string JavaExecutableName => "java";
    public string? JavawExecutableName => null;
    public string JstackExecutableName => "jstack";

    public string JavaRuntimePlatformKey =>
        Environment.Is64BitOperatingSystem
            ? "linux"
            : "linux-i386";

    public bool SupportsJavaw => false;
    public bool SupportsJavaLaunchWrapper => false;

    public void MakeExecutable(string path)
    {
        if (!File.Exists(path)) return;
        var mode = File.GetUnixFileMode(path);
        File.SetUnixFileMode(
            path,
            mode
            | UnixFileMode.UserExecute
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherExecute);
    }

    public IJavaParser CreateParser()
    {
        return new PosixJavaParser();
    }

    public IJavaScanner[] CreateScanners()
    {
        return
        [
            new PathEnvironmentScanner(),
            new LinuxJavaScanner()
        ];
    }
}