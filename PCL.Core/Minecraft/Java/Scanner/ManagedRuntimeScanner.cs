using System;
using System.Collections.Generic;
using System.IO;
using PCL.Core.Logging;

namespace PCL.Core.Minecraft.Java.Scanner;

internal sealed class ManagedRuntimeScanner(string root, string executableName) : IJavaScanner
{
    public void Scan(ICollection<string> results)
    {
        if (!Directory.Exists(root)) return;
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MaxRecursionDepth = 5,
                AttributesToSkip = FileAttributes.ReparsePoint
            };
            foreach (var path in Directory.EnumerateFiles(root, executableName, options))
                if (Path.GetFileName(Path.GetDirectoryName(path)) == "bin")
                    results.Add(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWrapper.Warn(ex, "Java", $"扫描 Java 运行时目录失败：{root}");
        }
    }
}