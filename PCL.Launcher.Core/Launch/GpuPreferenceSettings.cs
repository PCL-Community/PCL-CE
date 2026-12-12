using PCL.Core.App;
using PCL.Core.Platform;

namespace PCL;

/// <summary>解析 GPU 偏好在当前平台上的有效值。</summary>
internal static class GpuPreferenceSettings
{
    public static bool IsEnabled
    {
        get
        {
            var capabilities = ApplicationRuntime.Current.Platform.Capabilities;
            return Resolve(
                Config.Launch.SetGpuPreference,
                Config.Launch.SetGpuPreferenceConfig.IsDefault(),
                capabilities.SupportsGpuPreference,
                capabilities.GpuPreferenceEnabledByDefault);
        }
    }

    internal static bool Resolve(
        bool storedValue,
        bool isDefault,
        bool supported,
        bool enabledByDefault)
    {
        if (!supported) return false;
        return isDefault ? enabledByDefault : storedValue;
    }
}