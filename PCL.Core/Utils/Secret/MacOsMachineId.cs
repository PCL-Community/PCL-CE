using System;
using System.Runtime.InteropServices;
using System.Text;
using PCL.Core.Platform;

namespace PCL.Core.Utils.Secret;

/// <summary>Reads the macOS platform UUID without starting an external process.</summary>
internal static unsafe class MacOsMachineId
{
    private const uint Utf8Encoding = 0x08000100;
    private const int BufferSize = 128;

    [AllowPlatformApi(
        typeof(OperatingSystem),
        nameof(OperatingSystem.IsMacOS),
        "仅在 macOS 上读取 IOPlatformUUID。")]
    public static bool TryGetIoPlatformUuid(out string? uuid)
    {
        uuid = null;
        if (!OperatingSystem.IsMacOS()) return false;

        nint key = 0;
        nint value = 0;
        uint service = 0;
        try
        {
            fixed (byte* serviceName = "IOPlatformExpertDevice"u8)
            {
                var matching = IOServiceMatching(serviceName);
                if (matching == 0) return false;
                service = IOServiceGetMatchingService(0, matching);
            }

            if (service == 0) return false;

            fixed (byte* keyName = "IOPlatformUUID"u8)
            {
                key = CFStringCreateWithBytes(
                    0,
                    keyName,
                    "IOPlatformUUID"u8.Length,
                    Utf8Encoding,
                    0);
            }

            if (key == 0) return false;
            value = IORegistryEntryCreateCFProperty(service, key, 0, 0);
            if (value == 0 || CFGetTypeID(value) != (nuint)CFStringGetTypeID()) return false;

            var buffer = new byte[BufferSize];
            fixed (byte* bufferPtr = buffer)
            {
                if (CFStringGetCString(value, bufferPtr, buffer.Length, Utf8Encoding) == 0)
                    return false;
            }

            var length = Array.IndexOf(buffer, (byte)0);
            if (length <= 0) return false;
            uuid = Encoding.UTF8.GetString(buffer, 0, length).Trim();
            return uuid.Length > 0;
        }
        catch (Exception ex) when (
            ex is DllNotFoundException
                or EntryPointNotFoundException
                or BadImageFormatException
                or TypeInitializationException)
        {
            return false;
        }
        finally
        {
            if (value != 0) CFRelease(value);
            if (key != 0) CFRelease(key);
            if (service != 0) _ = IOObjectRelease(service);
        }
    }

    [AllowNativeImport("创建 IOKit 平台设备匹配条件。")]
    [DllImport(
        "/System/Library/Frameworks/IOKit.framework/IOKit")]
    private static extern nint IOServiceMatching(byte* name);

    [AllowNativeImport("定位记录设备标识的 IOKit 服务。")]
    [DllImport(
        "/System/Library/Frameworks/IOKit.framework/IOKit")]
    private static extern uint IOServiceGetMatchingService(uint mainPort, nint matching);

    [AllowNativeImport("读取设备注册表中的平台标识。")]
    [DllImport(
        "/System/Library/Frameworks/IOKit.framework/IOKit")]
    private static extern nint IORegistryEntryCreateCFProperty(
        uint entry,
        nint key,
        nint allocator,
        uint options);

    [AllowNativeImport("释放 IOKit 服务引用。")]
    [DllImport(
        "/System/Library/Frameworks/IOKit.framework/IOKit")]
    private static extern int IOObjectRelease(uint obj);

    [AllowNativeImport("构造设备属性查询所需的字符串键。")]
    [DllImport(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern nint CFStringCreateWithBytes(
        nint allocator,
        byte* bytes,
        nint length,
        uint encoding,
        byte isExternalRepresentation);

    [AllowNativeImport("将设备标识转换为 UTF-8 字节。")]
    [DllImport(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern byte CFStringGetCString(
        nint value,
        byte* buffer,
        nint bufferSize,
        uint encoding);

    [AllowNativeImport("取得系统字符串的类型标识。")]
    [DllImport(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern nint CFStringGetTypeID();

    [AllowNativeImport("校验设备标识的原生对象类型。")]
    [DllImport(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern nuint CFGetTypeID(nint value);

    [AllowNativeImport("释放查询设备标识时创建的 Core Foundation 对象。")]
    [DllImport(
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(nint value);
}