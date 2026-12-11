using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Java.UserPreference;
using PCL.Core.Minecraft.Launch;

namespace PCL;

/// <summary>从全局配置读取 Java 选择偏好的应用层服务。</summary>
public static class JavaPreferenceService
{
    public static JavaPreference GetInstancePreference(MinecraftInstance instance)
    {
        return JavaSelector.GetInstancePreference(Config.Instance.SelectedJava[instance.Directory]);
    }

    public static bool IsGameSet64BitJava(JavaManager manager, MinecraftInstance? instance = null)
    {
        if (instance is not null)
            switch (GetInstancePreference(instance))
            {
                case ExistingJava existing:
                {
                    var java = manager.AddOrGet(existing.JavaExePath);
                    return java?.Installation.Is64Bit == true;
                }
                
                case UseRelativePath relative:
                {
                    var path = Path.GetFullPath(
                        Path.Combine(
                            Basics.ExecutableDirectory,
                            relative.RelativePath));
                    if (Files.IsPathWithinDirectory(path, Basics.ExecutableDirectory))
                    {
                        var java = manager.Get(path);
                        return java?.Installation.Is64Bit == true;
                    }

                    break;
                }
            }

        var globalPath = Config.Launch.SelectedJava;
        if (!string.IsNullOrWhiteSpace(globalPath))
        {
            var java = manager.AddOrGet(globalPath.Trim());
            if (java is not null)
                return java.Installation.Is64Bit;
        }

        return manager.Existing64BitJava();
    }
}