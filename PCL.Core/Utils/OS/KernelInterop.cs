using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using PCL.Core.Platform;

namespace PCL.Core.Utils.OS;

public static partial class KernelInterop
{
    /// <summary>
    ///     获取当前线程的 Win32 Thread ID。若无特殊情况请用 <see cref="Thread.ManagedThreadId" /> 而不是这个方法。
    /// </summary>
    public static uint CurrentNativeThreadId => _GetCurrentThreadId();

    private static void _ThrowLastWin32Error(int? errorCode = null)
    {
        throw new Win32Exception(errorCode ?? Marshal.GetLastWin32Error());
    }

    /// <summary>
    ///     直接结束当前进程。若无特殊情况请使用 <see cref="PCL.Core.App.IoC.Lifecycle.Shutdown" />
    /// </summary>
    /// <param name="statusCode">退出状态码 (返回值)</param>
    public static void ExitProcess(int statusCode = 0)
    {
        _ExitProcess((uint)statusCode);
    }

    /// <summary>
    ///     获取指定命名管道当前连接的客户端进程 ID
    /// </summary>
    /// <param name="pipeHandle">命名管道句柄</param>
    /// <returns>获取到的进程 ID</returns>
    public static uint GetNamedPipeClientProcessId(IntPtr pipeHandle)
    {
        if (!_GetNamedPipeClientProcessId(pipeHandle, out var clientProcessId))
            _ThrowLastWin32Error();
        return clientProcessId;
    }

    /// <summary>
    ///     获取仅包含性能核（P-core）的逻辑处理器数量。
    ///     在不支持 EfficiencyClass（旧 OS 或非混合架构）时，会退回到 Environment.ProcessorCount。
    /// </summary>
    public static int GetPerformanceLogicalProcessorCount()
    {
        var cores = QueryProcessorCoreRelationships();
        if (cores.Count == 0)
            // 不支持 EfficiencyClass
            return Environment.ProcessorCount;

        // 原理：性能核的 EfficiencyClass 一定比能效核大
        var maxEff = cores.Max(c => c.EfficiencyClass);

        // 统计所有效率等级为 maxEff 的核心的掩码位数
        return cores
            .Where(c => c.EfficiencyClass == maxEff)
            .Sum(c => CountSetBits(c.Mask));

        static int CountSetBits(ulong v)
        {
            var cnt = 0;
            while (v != 0)
            {
                cnt += (int)(v & 1);
                v >>= 1;
            }

            return cnt;
        }
    }

    /// <summary>
    ///     枚举 RelationProcessorCore 返回的所有物理核心关系信息
    /// </summary>
    public static List<ProcessorCore> QueryProcessorCoreRelationships()
    {
        uint returnedLength = 0;

        // 第一次调用仅为了获取所需缓冲区大小
        if (!_GetLogicalProcessorInformationEx(
                LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore,
                IntPtr.Zero,
                ref returnedLength)
            && Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        var list = new List<ProcessorCore>();
        var buffer = Marshal.AllocHGlobal((int)returnedLength);
        try
        {
            if (!_GetLogicalProcessorInformationEx(
                    LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore,
                    buffer,
                    ref returnedLength))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var ptr = buffer;
            var end = IntPtr.Add(buffer, (int)returnedLength);

            // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX 头部：Relationship (4 字节) + Size (4 字节)
            const int headerSize = sizeof(uint) + sizeof(uint);
            // GROUP_AFFINITY 大小 = KAFFINITY (平台指针大小) + WORD Group + WORD[3] Reserved
            var groupAffinitySize = IntPtr.Size + 8;

            while (ptr.ToInt64() < end.ToInt64())
            {
                var relationship = (uint)Marshal.ReadInt32(ptr);
                var size = (uint)Marshal.ReadInt32(ptr, sizeof(uint));

                if (relationship == (uint)LOGICAL_PROCESSOR_RELATIONSHIP.RelationProcessorCore)
                {
                    // PROCESSOR_RELATIONSHIP 结构：
                    // Flags                BYTE @ offset 8
                    // EfficiencyClass      BYTE @ offset 9
                    // Reserved[20]         BYTE[20]
                    // GroupCount           WORD @ offset 30
                    // GroupMask[ANYSIZE]   GROUP_AFFINITY 从 offset 32 开始

                    var efficiencyClass = Marshal.ReadByte(ptr, headerSize + 1);
                    var groupCount = (ushort)Marshal.ReadInt16(ptr, headerSize + 2 + 20);
                    var maskBase = IntPtr.Add(ptr, headerSize + 2 + 20 + sizeof(ushort));

                    for (var i = 0; i < groupCount; i++)
                    {
                        var affinityPtr = IntPtr.Add(maskBase, i * groupAffinitySize);
                        // 只读取 Mask 部分，统计位数
                        var mask = IntPtr.Size == 8
                            ? (ulong)Marshal.ReadInt64(affinityPtr)
                            : (uint)Marshal.ReadInt32(affinityPtr);
                        list.Add(new ProcessorCore(efficiencyClass, mask));
                    }
                }

                // 移动到下一个记录
                ptr = IntPtr.Add(ptr, (int)size);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return list;
    }

    /// <summary>
    ///     获取系统可用物理内存 (<c>ullAvailPhys</c>) 的字节数
    /// </summary>
    public static ulong GetAvailablePhysicalMemoryBytes()
    {
        return GetPhysicalMemoryBytes().Available;
    }

    /// <summary>
    ///     获取系统可用物理内存 (<c>ullAvailPhys</c>) 和总物理内存 (<c>ullTotalPhys</c>) 的字节数
    /// </summary>
    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "选择读取物理内存信息的系统接口。")]
    [AllowPlatformApi(typeof(OperatingSystem), nameof(OperatingSystem.IsLinux), "选择读取物理内存信息的系统接口。")]
    [AllowPlatformApi(typeof(OperatingSystem), nameof(OperatingSystem.IsMacOS), "选择读取物理内存信息的系统接口。")]
    public static (ulong Total, ulong Available) GetPhysicalMemoryBytes()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = CreateStatus();
            if (!GlobalMemoryStatusEx(ref status)) _ThrowLastWin32Error();
            return (status.ullTotalPhys, status.ullAvailPhys);
        }

        if (OperatingSystem.IsLinux())
            return _ReadLinuxMemory();

        if (OperatingSystem.IsMacOS())
            return _ReadMacMemory();

        return (0UL, 0UL);
    }

    /// <summary>
    ///     获取以百分比表示的系统内存占用 (范围 0.0 ~ 100.0)
    /// </summary>
    [AllowPlatformApi(typeof(OperatingSystem), nameof(OperatingSystem.IsWindows), "选择读取内存负载的系统接口。")]
    public static double GetMemoryLoadPercent()
    {
        if (OperatingSystem.IsWindows())
        {
            var status = CreateStatus();
            if (!GlobalMemoryStatusEx(ref status)) _ThrowLastWin32Error();
            return status.dwMemoryLoad;
        }

        var (total, available) = GetPhysicalMemoryBytes();
        return total == 0UL ? 0d : Math.Clamp((total - available) * 100d / total, 0d, 100d);
    }

    private static (ulong Total, ulong Available) _ReadLinuxMemory()
    {
        try
        {
            var total = 0UL;
            var available = 0UL;
            var free = 0UL;
            var buffers = 0UL;
            var cached = 0UL;

            foreach (var line in File.ReadLines("/proc/meminfo"))
            {
                var separator = line.IndexOf(':');
                if (separator <= 0) continue;

                var key = line[..separator];
                var valueText = line[(separator + 1)..].Trim().Split(' ')[0];
                if (!ulong.TryParse(
                        valueText,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var value))
                    continue;

                value *= 1024UL;
                switch (key)
                {
                    case "MemTotal": total = value; break;
                    case "MemAvailable": available = value; break;
                    case "MemFree": free = value; break;
                    case "Buffers": buffers = value; break;
                    case "Cached": cached = value; break;
                }
            }

            if (available == 0UL)
                available = free + buffers + cached;
            return (total, Math.Min(available, total));
        }
        catch
        {
            return (0UL, 0UL);
        }
    }

    private static (ulong Total, ulong Available) _ReadMacMemory()
    {
        try
        {
            nuint totalLength = sizeof(ulong);
            if (_SysctlByName("hw.memsize", out var total, ref totalLength, nint.Zero, 0) != 0
                || total == 0)
                return (0UL, 0UL);

            var stats = new MacVmStatistics();
            uint count = (uint)(Marshal.SizeOf<MacVmStatistics>() / sizeof(uint));
            var host = _MachHostSelf();
            int result;
            try
            {
                result = _HostStatistics(host, HostVmInfo, ref stats, ref count);
            }
            finally
            {
                _MachPortDeallocate(_MachTaskSelf(), host);
            }

            if (result != 0 || count < 15)
                return (0UL, 0UL);
            var pages = (ulong)stats.FreeCount + stats.InactiveCount;
            var available = Math.Min(total, pages * (ulong)Environment.SystemPageSize);
            return (total, available);
        }
        catch
        {
            return (0UL, 0UL);
        }
    }

    private const int HostVmInfo = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct MacVmStatistics
    {
        public uint FreeCount;
        public uint ActiveCount;
        public uint InactiveCount;
        public uint WireCount;
        public uint ZeroFillCount;
        public uint Reactivations;
        public uint PageIns;
        public uint PageOuts;
        public uint Faults;
        public uint CowFaults;
        public uint Lookups;
        public uint Hits;
        public uint PurgeableCount;
        public uint Purges;
        public uint SpeculativeCount;
    }

    /// <summary>
    ///     为当前进程新建终端窗口。<br />
    ///     若进程已拥有终端窗口，该方法将无任何作用。若有需要，可在调用前使用
    ///     <see cref="GetConsoleWindow" /> 来确认进程是否存在关联的终端窗口。
    /// </summary>
    public static void AllocateConsole()
    {
        if (_AllocConsole()) return;
        var lastError = Marshal.GetLastWin32Error();
        if (lastError != ERROR_ACCESS_DENIED) _ThrowLastWin32Error(lastError);
    }

    /// <summary>
    ///     释放当前进程的终端窗口。<br />
    ///     若进程不存在关联的终端窗口，该方法将无任何作用。
    /// </summary>
    public static void FreeConsole()
    {
        _FreeConsole();
    }

    /// <summary>
    ///     获取当前进程关联的终端窗口句柄。
    /// </summary>
    /// <returns>代表终端窗口的 HWND，若当前进程无关联的终端窗口，则该值为 <see cref="nint.Zero" /></returns>
    public static nint GetConsoleWindow()
    {
        return _GetConsoleWindow();
    }

    /// <summary>
    ///     仅承载 EfficiencyClass 和 Mask 的简单 CPU 核心信息
    /// </summary>
    public sealed record ProcessorCore(byte EfficiencyClass, ulong Mask);
    // ReSharper disable InconsistentNaming, UnusedMember.Local

    [AllowNativeImport("获取内核线程 ID 以关联系统线程。")]
    [LibraryImport("kernel32.dll", EntryPoint = "GetCurrentThreadId", SetLastError = true)]
    private static partial uint _GetCurrentThreadId();

    [AllowNativeImport("通过 Windows 内核结束进程。")]
    [LibraryImport("kernel32.dll", EntryPoint = "ExitProcess", SetLastError = false)]
    private static partial void _ExitProcess(uint statusCode);

    [AllowNativeImport("验证命名管道客户端的进程身份。")]
    [LibraryImport("kernel32.dll", EntryPoint = "GetNamedPipeClientProcessId", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool _GetNamedPipeClientProcessId(
        IntPtr pipeHandle,
        out uint clientProcessId);

    [AllowNativeImport("查询 Windows 处理器拓扑。")]
    [LibraryImport(
        "kernel32.dll",
        EntryPoint = "GetLogicalProcessorInformationEx",
        SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool _GetLogicalProcessorInformationEx(
        LOGICAL_PROCESSOR_RELATIONSHIP relationshipType,
        IntPtr buffer,
        ref uint returnLength);

    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    private enum LOGICAL_PROCESSOR_RELATIONSHIP : uint
    {
        RelationProcessorCore = 0,
        RelationNumaNode = 1,
        RelationCache = 2,
        RelationProcessorPackage = 3,
        RelationGroup = 4,
        RelationAll = 0xffff
    }

    private static MEMORYSTATUSEX CreateStatus()
    {
        return new MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
        };
    }

    [AllowNativeImport("读取 Windows 物理内存状态。")]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    private const int ERROR_ACCESS_DENIED = 5;

    [AllowNativeImport("查询 macOS 内核提供的系统参数。")]
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int _SysctlByName(
        string name,
        out ulong oldValue,
        ref nuint oldValueLength,
        nint newValue,
        nuint newValueLength);

    [AllowNativeImport("获取查询 macOS 主机统计所需的端口。")]
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "mach_host_self")]
    private static partial uint _MachHostSelf();

    [AllowNativeImport("获取释放 Mach 端口所需的任务句柄。")]
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "mach_task_self")]
    private static partial uint _MachTaskSelf();

    [AllowNativeImport("读取 macOS 虚拟内存统计。")]
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "host_statistics")]
    private static partial int _HostStatistics(
        uint host,
        int flavor,
        ref MacVmStatistics statistics,
        ref uint count);

    [AllowNativeImport("释放主机统计使用的 Mach 端口。")]
    [LibraryImport("/usr/lib/libSystem.B.dylib", EntryPoint = "mach_port_deallocate")]
    private static partial int _MachPortDeallocate(uint task, uint name);

    [AllowNativeImport("为 Windows 图形应用创建调试控制台。")]
    [LibraryImport("kernel32.dll", EntryPoint = "AllocConsole")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool _AllocConsole();

    [AllowNativeImport("解除当前进程与调试控制台的关联。")]
    [LibraryImport("kernel32.dll", EntryPoint = "FreeConsole")]
    private static partial void _FreeConsole();

    [AllowNativeImport("查询当前进程的控制台窗口句柄。")]
    [LibraryImport("kernel32.dll", EntryPoint = "GetConsoleWindow")]
    private static partial nint _GetConsoleWindow();

    [AllowNativeImport("读取 Windows 系统 ANSI 代码页。")]
    [LibraryImport("kernel32.dll")]
    internal static partial uint GetACP();

    // ReSharper restore InconsistentNaming, UnusedMember.Local
}
