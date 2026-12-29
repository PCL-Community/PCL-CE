using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Java.Scanner;
using PCL.Core.Platform;
using PCL.Core.Utils.OS;

namespace PCL.Platform;

[SupportedOSPlatform("windows")]
public sealed class WindowsJavaPlatformInfo : IJavaPlatformInfo
{
    public string JavaExecutableName => "java.exe";
    public string? JavawExecutableName => "javaw.exe";
    public string JstackExecutableName => "jstack.exe";

    public string JavaRuntimePlatformKey =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? "windows-arm64"
            : Environment.Is64BitOperatingSystem
                ? "windows-x64"
                : "windows-x86";

    public bool SupportsJavaw => true;
    public bool SupportsJavaLaunchWrapper => !SystemInfo.IsArm64System;

    public void MakeExecutable(string path)
    {
    }

    public IJavaParser CreateParser()
    {
        return new WindowsJavaParser();
    }

    public IJavaScanner[] CreateScanners()
    {
        return
        [
            new RegistryJavaScanner(),
            new DefaultPathsScanner(),
            new PathEnvironmentScanner(),
            new MicrosoftStoreJavaScanner(),
            new WindowsWhereCommandScanner()
        ];
    }
}