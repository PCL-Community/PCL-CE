using System;
using System.Management;
using System.Runtime.InteropServices;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PCL.Core.Utils.Exts;
using PCL.Core.Utils.Hash;

namespace PCL.Core.Utils.Secret;

[Obsolete("Use PCL.Core.Utils.Secret.Identify instead")]
public static class IdentifyOld
{
    private const string DefaultRawCode =
        "B09675A9351CBD1FD568056781FE3966DD936CC9B94E51AB5CF67EEB7E74C075";

    private static readonly Lazy<string?> _LazyCpuId = new(_GetCpuId);

    private static readonly Lazy<string> _LazyRawCode =
        new(() => CpuId is null
            ? DefaultRawCode
            : SHA256Provider.Instance.ComputeHash(CpuId).ToHexString().ToUpper());

    private static readonly Lazy<string> _LaunchId = new(_GetLaunchId);

    private static readonly Lazy<string> _LazyEncryptKey =
        new(() => SHA512Provider
            .Instance.ComputeHash(RawCode)
            .ToHexString()
            .Substring(4, 32)
            .ToUpper());

    public static string GetGuid() => Guid.NewGuid().ToString();

    [Obsolete("Use Identify.LaunchId instead")]
    public static string? CpuId => _LazyCpuId.Value;

    [Obsolete("Use Identify.RawCode instead")]
    public static string RawCode => _LazyRawCode.Value;

    [Obsolete("Use Identify.LaunchId instead")]
    public static string LaunchId => _LaunchId.Value;

    [Obsolete("Use Identify.EncryptKey instead")]
    public static string EncryptKey => _LazyEncryptKey.Value;

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsWindows),
        "读取旧版设备标识以兼容现有配置。")]
    private static string? _GetCpuId()
    {
        if (!OperatingSystem.IsWindows()) return Identify.GetNonWindowsFingerprintMaterial();

        try
        {
            using var searcher =
                new ManagementObjectSearcher("SELECT ProcessorId FROM Win32_Processor");
            using var collection = searcher.Get();

            foreach (var item in collection)
            {
                try
                {
                    return item["ProcessorId"]?.ToString();
                }
                catch (ManagementException ex)
                {
                    LogWrapper.Warn("Identify", $"WMI属性读取失败: {ex.Message}");
                }
                finally
                {
                    item.Dispose();
                }
            }

            LogWrapper.Warn("Identify", "未找到有效的CPU ID");
            return null;
        }
        catch (ManagementException ex)
        {
            LogWrapper.Error(ex, "Identify", $"WMI查询失败");
        }
        catch (COMException ex)
        {
            LogWrapper.Error(ex, "Identify", $"COM异常，请确保WMI服务正在运行");
        }
        catch (UnauthorizedAccessException ex)
        {
            LogWrapper.Error(ex, "Identify", "访问被拒绝，请以管理员权限运行");
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Identify", $"意外的系统异常");
        }

        return null;
    }

    public static string GetMachineId(string randomId)
    {
        return SHA512Provider.Instance.ComputeHash($"{randomId}|{CpuId}").ToHexString().ToUpper();
    }

    private static string _GetLaunchId()
    {
        try
        {
            if (string.IsNullOrEmpty(States.System.LaunchUuid))
                States.System.LaunchUuid = GetGuid();
            var hashCode = GetMachineId(States.System.LaunchUuid)
                .Substring(6, 16)
                .Insert(4, "-")
                .Insert(9, "-")
                .Insert(14, "-");
            return hashCode;
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "Identify", "无法获取短识别码");
            return "PCL2-CECE-GOOD-2025";
        }
    }
}