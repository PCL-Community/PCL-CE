using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Java.Scanner;

namespace PCL.Core.Platform;

public interface IJavaPlatformInfo
{
    string JavaExecutableName { get; }
    string? JavawExecutableName { get; }
    bool SupportsJavaw { get; }
    bool SupportsJavaLaunchWrapper { get; }
    string JstackExecutableName { get; }
    string JavaRuntimePlatformKey { get; }
    void MakeExecutable(string path);
    IJavaParser CreateParser();
    IJavaScanner[] CreateScanners();
}