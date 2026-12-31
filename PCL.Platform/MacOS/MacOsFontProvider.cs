using System.Runtime.InteropServices;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Platform;
using PlainToolkit.ObjectiveC.Runtime;

namespace PCL.Platform;

internal sealed class MacOsFontProvider : IPlatformFontProvider
{
    private static readonly Lazy<string?> SystemFont = new(ReadSystemFont);

    public IReadOnlyList<string> MonospaceFamilies =>
    [
        "Menlo",
        "SF Mono",
        "Monaco",
        "Courier"
    ];

    public IReadOnlyList<string> GetFallbackFamilies(LocalizationFontProfile profile)
    {
        string[] regional = profile switch
        {
            LocalizationFontProfile.SimplifiedChinese =>
            [
                "PingFang SC",
                "Hiragino Sans GB",
                "Heiti SC"
            ],
            LocalizationFontProfile.TraditionalChinese =>
            [
                "PingFang TC",
                "Heiti TC"
            ],
            LocalizationFontProfile.Japanese =>
            [
                "Hiragino Sans",
                "Hiragino Kaku Gothic ProN"
            ],
            LocalizationFontProfile.Korean =>
            [
                "Apple SD Gothic Neo"
            ],
            _ => []
        };
        var families = new List<string>(regional);
        if (SystemFont.Value is { Length: > 0 } system)
            families.Add(system);
        families.AddRange(["SF Pro Text", "SF Pro", "Helvetica Neue"]);
        if (profile != LocalizationFontProfile.SimplifiedChinese)
            families.Add("PingFang SC");
        return families;
    }

    private static string? ReadSystemFont()
    {
        if (!OperatingSystem.IsMacOS()) return null;

        try
        {
            NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
            var pool = ObjCObject
                .GetClass("NSAutoreleasePool")
                .SendMessage<ObjCObject>(ObjCSel.FromString("new"));
            try
            {
                var font = ObjCObject
                    .GetClass("NSFont")
                    .SendMessage<double, ObjCObject>(ObjCSel.FromString("systemFontOfSize:"), 0d);
                if (font.IsNull) return null;
                var family = font.SendMessage<ObjCObject>(ObjCSel.FromString("familyName"));
                if (family.IsNull) return null;
                return Marshal.PtrToStringUTF8(
                    family.SendMessage<nint>(ObjCSel.FromString("UTF8String")));
            }
            finally
            {
                if (!pool.IsNull) pool.SendMessage(ObjCSel.FromString("drain"));
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Debug("UI", $"无法读取 macOS 系统字体：{ex.Message}");
            return null;
        }
    }
}