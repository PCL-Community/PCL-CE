using System;
using System.IO;
using PCL.Core.Platform;

namespace PCL.Core.Minecraft.Launch;

public enum LaunchProcessReturnValues
{
    Aborted = -1,
    Success = 0,
    Fail = 1,
    Exception = 2,
    Timeout = 3,
    Cancel = 4,
    TaskDone = 5
}

public static class GpuPreferenceCommand
{
    public const string Option = "--gpu";

    public static bool IsRequested(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return Array.IndexOf(args, Option) >= 0;
    }

    public static int? TryExecute(string[] args, IGpuPreferenceService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        return IsRequested(args) ? Execute(args, service) : null;
    }

    public static int Execute(string[] args, IGpuPreferenceService service)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(service);

        var index = Array.IndexOf(args, Option);
        if (index < 0)
            return (int)LaunchProcessReturnValues.Fail;

        var (validArgs, javaPath, prefer) = args.AsSpan(index) switch
        {
            [_, var rawPath]
                => (true, rawPath.Trim('"'), true),

            [_, var rawPath, var rawPrefer, ..] when _TryParsePreference(rawPrefer, out var p)
                => (true, rawPath.Trim('"'), p),

            _ => (false, string.Empty, true)
        };

        if (!validArgs)
        {
            Console.Error.WriteLine("--gpu 参数无效：需要 --gpu <javaPath> [0|1]");
            return (int)LaunchProcessReturnValues.Fail;
        }

        if (!Path.IsPathFullyQualified(javaPath) || !File.Exists(javaPath))
        {
            Console.Error.WriteLine($"--gpu 指定的 Java 路径无效：{javaPath}");
            return (int)LaunchProcessReturnValues.Fail;
        }

        try
        {
            if (!service.IsSupported)
            {
                Console.Error.WriteLine("当前平台不支持 GPU 偏好设置");
                return (int)LaunchProcessReturnValues.Fail;
            }

            service.Set(javaPath, prefer);
            return (int)LaunchProcessReturnValues.TaskDone;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"设置 GPU 偏好失败：{ex.Message}");
            return (int)LaunchProcessReturnValues.Fail;
        }
    }

    private static bool _TryParsePreference(string rawValue, out bool prefer)
    {
        (var valid, prefer) = rawValue.AsSpan().Trim() switch
        {
            var s when
                s is "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase)
                => (true, true),

            var s when
                s is "0" || s.Equals("false", StringComparison.OrdinalIgnoreCase)
                => (true, false),

            _ => (false, true)
        };
        return valid;
    }
}