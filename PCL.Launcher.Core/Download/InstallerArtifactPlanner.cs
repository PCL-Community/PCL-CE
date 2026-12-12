using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.Minecraft.Launch;
using PCL.Core.Utils.OS;
using PCL.Network;

namespace PCL;

/// <summary>安装器需要的附加运行库：Authlib-Injector、Mesa Loader 和 LabyMod。</summary>
public static class InstallerArtifactPlanner
{
    public static bool ShouldIgnoreFileCheck(MinecraftInstance instance)
    {
        return Config.Instance.DisableAssetVerifyV2[instance.Directory]
            || Config.Instance.AssetVerifySolutionV1[instance.Directory] == 2;
    }

    public static void Add(MinecraftInstance instance, List<DownloadFile> result)
    {
        if (GetAuthlibInjectorFile() is { } authlib)
            result.Add(authlib);
        if (GetMesaLoaderFile(instance) is { } mesa)
            result.Add(mesa);
        if (instance.Info.HasLabyMod)
            AddLabyModFiles(result, instance);
    }

    private static DownloadFile? GetAuthlibInjectorFile()
    {
        var target = Path.Combine(LaunchPaths.PureAsciiDirectory, "authlib-injector.jar");
        try
        {
            var info = (JsonObject)LauncherCommon.GetJson(
                NetFacade.NetGetCodeByLoader(
                    [
                        "https://authlib-injector.yushi.moe/artifact/latest.json",
                        "https://bmclapi2.bangbang93.com/mirrors/authlib-injector/artifact/latest.json"
                    ],
                    isJson: true));
            var sha256 = info["checksums"]?["sha256"]?.ToString() ?? "";
            var checker = new FileChecker(hash: sha256);
            if (checker.Check(target) is null) return null;

            var url = (info["download_url"]?.ToString() ?? "").Replace(
                "bmclapi2.bangbang93.com/mirrors/authlib-injector",
                "authlib-injector.yushi.moe");
            return new DownloadFile(
                [
                    url,
                    url.Replace(
                        "authlib-injector.yushi.moe",
                        "bmclapi2.bangbang93.com/mirrors/authlib-injector")
                ],
                target,
                checker);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "获取 Authlib-Injector 下载信息失败");
            return null;
        }
    }

    private static DownloadFile? GetMesaLoaderFile(MinecraftInstance instance)
    {
        var target = Path.Combine(
            LaunchPaths.PureAsciiDirectory,
            "mesa-loader-windows",
            JvmArgumentBuilder.MesaLoaderWindowsVersion,
            "Loader.jar");
        var renderer = Config.Instance.Renderer[instance.Directory] - 1;
        if (renderer == -1) renderer = Config.Launch.Renderer;
        if (renderer == 0 || File.Exists(target)) return null;

        var arch = SystemInfo.Is32BitSystem ? "x86"
            : SystemInfo.IsArm64System ? "arm64"
            : "x64";
        var url = "https://mirrors.cloud.tencent.com/nexus/repository/maven-public/"
            + $"org/glavo/mesa-loader-windows/{JvmArgumentBuilder.MesaLoaderWindowsVersion}/"
            + $"mesa-loader-windows-{JvmArgumentBuilder.MesaLoaderWindowsVersion}-{arch}.jar";
        return new DownloadFile([url], target);
    }

    private static void AddLabyModFiles(List<DownloadFile> result, MinecraftInstance instance)
    {
        if (instance.WorkingDirectory == instance.Directory)
        {
            var link = Path.Combine(instance.Directory, "labymod-neo");
            var target = Path.Combine(instance.GameDirectory, "labymod-neo");
            try
            {
                if (Directory.Exists(link)) Directory.Delete(link, true);
                Files.CreateSymbolicLink(link, target);
            }
            catch (Exception ex)
            {
                LauncherCommon.Log(ex, "创建 LabyMod 符号链接失败");
            }
        }

        try
        {
            var channel = instance.Json["labymod_data"]?["channelType"]?.ToString() ?? "";
            var manifest = (JsonObject)NetFacade.NetGetCodeByRequestRetry(
                $"https://releases.r2.labymod.net/api/v1/manifest/{channel}/latest.json",
                isJson: true);
            var assets = manifest["assets"] as JsonObject ?? [];
            var commit = manifest["commitReference"]?.ToString() ?? "";
            foreach (var (name, value) in assets)
            {
                var sha1 = value?.ToString() ?? "";
                var path = Path.GetFullPath(
                    Path.Combine(
                        instance.GameDirectory,
                        "labymod-neo",
                        "assets",
                        $"{name}.jar"));
                if (!Files.IsPathWithinDirectory(path, instance.GameDirectory)) continue;
                var checker = new FileChecker(hash: sha1);
                if (checker.Check(path) is null) continue;
                result.Add(
                    new DownloadFile(
                        [
                            "https://releases.r2.labymod.net/api/v1/download/assets/labymod4/"
                            + $"{channel}/{commit}/{name}/{sha1}.jar"
                        ],
                        path,
                        checker));
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(ex, "获取 LabyMod 信息失败，跳过检查");
        }
    }
}