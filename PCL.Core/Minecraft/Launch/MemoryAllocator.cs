using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using PCL.Core.Minecraft.Instance;

namespace PCL.Core.Minecraft.Launch;

/// <summary>按全局/实例内存方案计算游戏分配内存。</summary>
public static class MemoryAllocator
{
    private const double BytesPerGigabyte = 1024d * 1024d * 1024d;

    private sealed record ModCount(string Path, DateTime LastWrite, int Count, long Timestamp);

    private static readonly ConditionalWeakTable<MinecraftInstance, ModCount> _PreviewCounts = new();

    public static double GetAutoRamPreview(MinecraftInstance? instance)
    {
        return Math.Round(_GetAutoRam(instance, true), 1);
    }

    public static double GetRam(
        MinecraftInstance? instance,
        bool? is32BitJava,
        ILaunchSettings settings)
    {
        var ram = settings.MemorySolution switch
        {
            2 => _GetGlobalRam(instance, settings),
            1 => _GetRamFromTick(settings.CustomMemorySize),
            _ => _GetAutoRam(instance)
        };

        return Math.Round(
            Math.Clamp(
                ram,
                0.5d,
                is32BitJava is true
                    ? 1d
                    : double.PositiveInfinity),
            1);
    }

    public static double? GetInitialRam(
        MinecraftInstance? instance,
        bool? is32BitJava,
        ILaunchSettings settings)
    {
        return settings switch
        {
            { LockMemory: true }
                => null,

            _ when _HasCustomXms(instance, settings)
                => null,

            {
                    MemorySolution: 2,
                    MemoryAllocationMode: 1,
                    GlobalInitialMemorySize: > 0 and var tick
                }
                => Math.Min(_GetRamFromTick(tick), GetRam(instance, is32BitJava, settings)),

            {
                    MemorySolution: 1,
                    CustomInitialMemorySize: > 0 and var tick
                }
                => Math.Min(_GetRamFromTick(tick), GetRam(instance, is32BitJava, settings)),

            _ => null
        };
    }

    private static double _GetGlobalRam(MinecraftInstance? instance, ILaunchSettings settings)
    {
        return settings.MemoryAllocationMode == 0
            ? _GetAutoRam(instance)
            : _GetRamFromTick(settings.GlobalMemorySize);
    }

    private static double _GetAutoRam(MinecraftInstance? instance, bool preview = false)
    {
        var available = Math.Round(
                GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / BytesPerGigabyte * 10)
            / 10;
        double minimum;
        double target1;
        double target2;
        double target3;

        if (instance?.Moddable == true)
        {
            var modCount = _GetModCount(instance, preview);
            minimum = 0.5d + modCount / 150d;
            target1 = 1.5d + modCount / 90d;
            target2 = 2.7d + modCount / 50d;
            target3 = 4.5d + modCount / 25d;
        }
        else if (instance?.Info.HasOptiFine == true)
        {
            minimum = 0.5d;
            target1 = 1.5d;
            target2 = 3d;
            target3 = 5d;
        }
        else
        {
            minimum = 0.5d;
            target1 = 1.5d;
            target2 = 2.5d;
            target3 = 4d;
        }

        var result = 0d;
        var stages = new[]
        {
            (Delta: target1, Ratio: 1d),
            (Delta: target2 - target1, Ratio: 0.7d),
            (Delta: target3 - target2, Ratio: 0.4d),
            (Delta: target3, Ratio: 0.15d)
        };
        foreach (var (delta, ratio) in stages)
        {
            result += Math.Min(available * ratio, delta);
            available -= delta / ratio;
            if (available < 0.1d) break;
        }

        return Math.Max(result, minimum);
    }

    private static int _GetModCount(MinecraftInstance instance, bool preview)
    {
        try
        {
            var directory = new DirectoryInfo(Path.Combine(instance.WorkingDirectory, "mods"));
            if (!directory.Exists)
            {
                _PreviewCounts.Remove(instance);
                return 0;
            }

            if (preview && _PreviewCounts.TryGetValue(instance, out var previous)
                && previous.Path == directory.FullName
                && previous.LastWrite == directory.LastWriteTimeUtc
                && Stopwatch.GetElapsedTime(previous.Timestamp) < TimeSpan.FromSeconds(5))
                return previous.Count;

            var count = directory.EnumerateFiles().Count();
            if (preview)
                _PreviewCounts.AddOrUpdate(
                    instance,
                    new ModCount(
                        directory.FullName,
                        directory.LastWriteTimeUtc,
                        count,
                        Stopwatch.GetTimestamp()));
            return count;
        }
        catch
        {
            return 0;
        }
    }

    private static bool _HasCustomXms(MinecraftInstance? instance, ILaunchSettings settings)
    {
        return !string.IsNullOrEmpty(settings.JvmArgs)
            && settings.JvmArgs.Contains("-Xms", StringComparison.OrdinalIgnoreCase);
    }

    private static double _GetRamFromTick(int value)
    {
        return value switch
        {
            <= 12 => value * 0.1d + 0.3d,
            <= 25 => (value - 12) * 0.5d + 1.5d,
            <= 33 => value - 25 + 8d,
            _ => (value - 33) * 2d + 16d
        };
    }
}