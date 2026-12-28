using System;
using System.Runtime.InteropServices;
using PCL.Core.Platform;

namespace PCL.Core.Utils.WinRT;

public static partial class WinRTInterop
{
    // roapi.h
    [AllowNativeImport("获取 WinRT 运行时类的激活工厂。")]
    [LibraryImport("combase.dll")]
    private static unsafe partial int RoGetActivationFactory(IntPtr activatableClassId, Guid* iid, IntPtr* factory);

    [AllowNativeImport("创建 WinRT 运行时类的实例。")]
    [LibraryImport("combase.dll")]
    private static unsafe partial int RoActivateInstance(IntPtr activatableClassId, IntPtr* instance);

    public static unsafe IntPtr ActivateInstance(ReadOnlySpan<char> activatableClassId)
    {
        var instance = IntPtr.Zero;

        fixed (char* pName = activatableClassId)
        {
            HStringHeader header;
            IntPtr hstring;

            Marshal.ThrowExceptionForHR(
                WindowsCreateStringReference(
                    (ushort*)pName,
                    activatableClassId.Length,
                    (IntPtr*)&header,
                    &hstring));

            Marshal.ThrowExceptionForHR(
                RoActivateInstance(
                    hstring,
                    &instance));
        }

        return instance;
    }

    public static unsafe IntPtr GetActivationFactory(ReadOnlySpan<char> activatableClassId, Guid iid)
    {
        var factory = IntPtr.Zero;

        fixed (char* pName = activatableClassId)
        {
            HStringHeader header;
            IntPtr hstring;

            Marshal.ThrowExceptionForHR(
                WindowsCreateStringReference(
                    (ushort*)pName,
                    activatableClassId.Length,
                    (IntPtr*)&header,
                    &hstring));

            Marshal.ThrowExceptionForHR(
                RoGetActivationFactory(
                    hstring,
                    &iid,
                    &factory));
        }

        return factory;
    }
    
    // winstring.h
    [AllowNativeImport("为 WinRT 调用分配 HSTRING。")]
    [LibraryImport("combase.dll")]
    internal static unsafe partial int WindowsCreateString(ushort* sourceString, int length, IntPtr* hstring);

    [AllowNativeImport("为 WinRT 调用创建只读字符串引用。")]
    [LibraryImport("combase.dll")]
    internal static unsafe partial int WindowsCreateStringReference(ushort* sourceString, int length,
        IntPtr* hstringHeader, IntPtr* hstring);

    [AllowNativeImport("释放 WinRT 字符串句柄。")]
    [LibraryImport("combase.dll")]
    internal static unsafe partial int WindowsDeleteString(IntPtr hstring);

    [AllowNativeImport("访问 WinRT 字符串缓冲区。")]
    [LibraryImport("combase.dll")]
    internal static unsafe partial char* WindowsGetStringRawBuffer(IntPtr hstring, uint* length);
    
    // hstring.h
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct HStringHeader
    {
        private fixed byte _data[24];
    }
}