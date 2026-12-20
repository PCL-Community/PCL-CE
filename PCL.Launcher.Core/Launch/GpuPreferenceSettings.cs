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
            if (!capabilities.SupportsGpuPreference)
                return false;

            var item = Config.Launch.SetGpuPreferenceConfig;
            var isDefault = item.IsDefault();
            var storedValue = !isDefault && item.GetValue();
            return Resolve(
                storedValue,
                isDefault,
                capabilities.SupportsGpuPreference,
                capabilities.GpuPreferenceEnabledByDefault);
        }
    }

    public static void Set(bool value)
    {
        Config.Launch.SetGpuPreferenceConfig.SetValue(value, forceNewValue: true);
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