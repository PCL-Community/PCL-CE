using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.Minecraft.Watcher;

namespace PCL.Services;

/// <summary>启动页需要驱动的宿主页面操作。</summary>
public interface ILaunchPageHost
{
    void ShowLaunching();
    void ShowLogin();
    void ClearLaunchLog();
    void AppendLaunchLog(string text);
    void AttachLog(GameSession session);
    void NavigateToDownloadInstall();
    void NavigateToInstanceSelect();
    void NavigateToInstanceSetup(MinecraftInstance instance);
    void BeginAuthProfile(string authServerAddress, ProfileType profileType);
    void RefreshInstanceList();
}
