using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Java.Scanner;
using PCL.Core.Platform;

namespace PCL.Platform;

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