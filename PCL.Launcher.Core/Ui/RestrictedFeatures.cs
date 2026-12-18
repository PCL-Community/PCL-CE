using PCL.Core.Logging;
using PCL.Core.Platform;

/// <summary>区域限制功能判定。</summary>
public interface IRestrictedFeatures
{
    bool IsRestricted { get; }
    bool Check(string feature);
    void ThrowIfRestricted(string feature);
}

public static class RestrictedFeatures
{
    public static IRestrictedFeatures? Current =>
        ApplicationRuntime.GetService<IRestrictedFeatures>();

    public static bool IsRestricted
    {
        get
        {
            try
            {
                return Current?.IsRestricted ?? true;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "RegionPolicy", "区域限制服务异常，已按受限处理");
                return true;
            }
        }
    }

    public static bool Check(string feature)
    {
        try
        {
            if (Current is { } current) return current.Check(feature);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "RegionPolicy", $"区域限制服务异常，已拒绝功能 {feature}");
            return false;
        }

        LogWrapper.Warn("RegionPolicy", $"区域限制服务缺失，已拒绝功能 {feature}");
        return false;
    }

    public static void ThrowIfRestricted(string feature)
    {
        Current?.ThrowIfRestricted(feature);
    }
}