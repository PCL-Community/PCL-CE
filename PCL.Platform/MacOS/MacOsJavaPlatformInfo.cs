using System.Runtime.InteropServices;
using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Java.Scanner;
using PCL.Core.Platform;

namespace PCL.Platform;

public sealed class MacOsJavaPlatformInfo : IJavaPlatformInfo
{
    public string JavaExecutableName => "java";
    public string? JavawExecutableName => null;
    public string JstackExecutableName => "jstack";

    public string JavaRuntimePlatformKey =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "mac-os-arm64"
            : "mac-os";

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
            new MacOsJavaScanner()
        ];
    }
}