using PCL.Core.App.Localization;
using PCL.Core.Minecraft.Java;
using PCL.Core.Utils;

namespace PCL;

public static partial class GameLaunch
{
    public static JavaEntry? mcLaunchJavaSelected;

    private static void McLaunchJava(Loading.LoaderTask<int, int> task)
    {
        var range = _GetMinecraftJavaVersionRange();
        var recommendedComponent = _ApplyRecommendedJavaVersion(ref range);
        _ApplyModLoaderJavaRange(ref range);
        var compatibleJavaMajorsSet = _ApplyJsonJavaRequirements(ref range);

        lock (JavaRuntime.JavaLock)
        {
            _SelectOrDownloadJava(
                task,
                range.Min,
                range.Max,
                compatibleJavaMajorsSet,
                recommendedComponent);
        }
    }

    private static JavaVersionRange _GetMinecraftJavaVersionRange()
    {
        var info = InstanceList.McMcInstanceSelected!.Info;
        if (!info.HasValidVanillaName)
            return JavaVersionRange.Unrestricted;

        var range = McJavaVersionPolicy.GetVanillaRange(info.VanillaName);
        if (LauncherCommon.ModeDebug)
            LauncherCommon.Log(
                $"[Launch] [Debug] MC {info.VanillaName} 原版 Java 需求：最低 {range.Min}，最高 {range.Max}");
        return range;
    }

    private static string? _ApplyRecommendedJavaVersion(ref JavaVersionRange range)
    {
        var instance = InstanceList.McMcInstanceSelected!;
        var recommendedCode =
            instance.JsonObject?["javaVersion"]?["majorVersion"]?.ToObject<int>()
            ?? instance.JsonVersion?["java_version"]?.ToObject<int>()
            ?? 0;

        if (recommendedCode < 22)
            return null;

        McLaunchLog($"Mojang 要求至少使用 Java {recommendedCode}");
        range = range.WithMin(McJavaVersionPolicy.MinMajor(recommendedCode));
        var recommendedComponent =
            instance.JsonObject?["javaVersion"]?["component"]?.ToString()
            ?? instance.JsonVersion?["java_component"]?.ToString();
        return string.IsNullOrEmpty(recommendedComponent) ? null : recommendedComponent;
    }

    private static void _ApplyModLoaderJavaRange(ref JavaVersionRange range)
    {
        var info = InstanceList.McMcInstanceSelected!.Info;
        var vanillaName = info.HasValidVanillaName ? info.VanillaName : null;

        if (info.HasOptiFine)
            range = McJavaVersionPolicy.ApplyOptiFineRange(range, vanillaName);

        if (info.HasForge)
            range = McJavaVersionPolicy.ApplyForgeRange(
                range,
                vanillaName,
                info.Forge,
                info.HasOptiFine);

        if (info.HasCleanroom)
        {
            range = McJavaVersionPolicy.ApplyCleanroomRange(range, info.Cleanroom, out var parsed);
            if (!parsed)
                LauncherCommon.Log(
                    $"[Launch] 无法解析 Cleanroom 版本号，跳过 Java 版本限制：{info.Cleanroom ?? "null"}",
                    LauncherLogLevel.Debug);
        }

        if (info.HasFabric)
            range = McJavaVersionPolicy.ApplyFabricRange(range, vanillaName);

        if (info.HasLiteLoader)
            range = McJavaVersionPolicy.ApplyLiteLoaderRange(range, vanillaName);

        if (info.HasLabyMod)
            range = McJavaVersionPolicy.ApplyLabyModRange(range);
    }

    private static IReadOnlySet<int>? _ApplyJsonJavaRequirements(ref JavaVersionRange range)
    {
        var instance = InstanceList.McMcInstanceSelected!;
        _ApplyJsonJavaVersionRequirement(instance, ref range);
        return _ApplyCompatibleJavaMajors(instance, ref range);
    }

    private static void _ApplyJsonJavaVersionRequirement(
        McInstance instance,
        ref JavaVersionRange range)
    {
        var javaVersionNode = instance.JsonObject["javaVersion"];
        if (javaVersionNode is null)
            return;

        var majorVersion = LauncherText.Val(javaVersionNode["majorVersion"]?.ToString() ?? "");
        if (LauncherCommon.ModeDebug)
            LauncherCommon.Log($"[Launch] [Debug] JSON 中参数要求至少 Java {majorVersion}");

        var roundedMajor = (int)Math.Round(majorVersion);
        if (roundedMajor <= 0)
            return;

        range = range.WithMin(McJavaVersionPolicy.MinMajor(roundedMajor)).EnsureValidUpperBound();
    }

    private static IReadOnlySet<int>? _ApplyCompatibleJavaMajors(
        McInstance instance,
        ref JavaVersionRange range)
    {
        if (instance.JsonObject["compatibleJavaMajors"] is not JsonArray compatibleMajors
            || compatibleMajors.Count == 0)
            return null;

        var majors = compatibleMajors
            .Select(major => (int)Math.Round(LauncherText.Val(major?.ToString() ?? "")))
            .Where(major => major > 0)
            .Distinct()
            .OrderBy(major => major)
            .ToList();
        if (majors.Count == 0)
            return null;

        var compatibleRange = new JavaVersionRange(
            McJavaVersionPolicy.MinMajor(majors.Min()),
            McJavaVersionPolicy.MaxMajor(majors.Max()));
        if (LauncherCommon.ModeDebug)
            LauncherCommon.Log(
                $"[Launch] [Debug] JSON 中要求的兼容 Java 主版本：{string.Join(", ", majors)}");

        var intersect = range.WithMin(compatibleRange.Min).WithMax(compatibleRange.Max);
        range = JavaManager.NormalizeVersion(intersect.Max) < JavaManager.NormalizeVersion(intersect.Min)
            ? compatibleRange
            : intersect;
        return majors.ToHashSet();
    }

    private static void _SelectOrDownloadJava(
        Loading.LoaderTask<int, int> task,
        Version minVer,
        Version maxVer,
        IReadOnlySet<int>? compatibleJavaMajorsSet,
        string? recommendedComponent)
    {
        _LogJavaRequirement(minVer, maxVer, compatibleJavaMajorsSet);
        mcLaunchJavaSelected = _TrySelectJava(minVer, maxVer, compatibleJavaMajorsSet);
        if (task.IsAborted)
            return;
        if (mcLaunchJavaSelected is not null)
        {
            _LogSelectedJava();
            return;
        }

        if (task.IsAborted)
            return;
        McLaunchLog("无合适的 Java，需要确认是否自动下载");

        var javaCode = _GetJavaDownloadCode(minVer, maxVer, compatibleJavaMajorsSet);
        if (!JavaRuntime.JavaDownloadConfirm($"Java {javaCode}"))
            throw new CancelledException();

        _DownloadJava(task, recommendedComponent ?? javaCode);

        mcLaunchJavaSelected = _TrySelectJava(minVer, maxVer, compatibleJavaMajorsSet);
        if (task.IsAborted)
            return;
        if (mcLaunchJavaSelected is not null)
        {
            _LogSelectedJava();
            return;
        }

        if (LauncherUi.Interaction is { } interaction)
        {
            interaction.ShowHint(Lang.Text("Minecraft.Launch.Error.NoJava"), NotificationType.Error);
            throw new UserAlreadyNotifiedException();
        }

        throw new Exception(Lang.Text("Minecraft.Launch.Error.NoJava"));
    }

    private static void _LogJavaRequirement(
        Version minVer,
        Version maxVer,
        IReadOnlySet<int>? compatibleJavaMajorsSet)
    {
        McLaunchLog(
            $"Java 版本需求：最低 {minVer}，最高 {maxVer}{(compatibleJavaMajorsSet is null
                ? ""
                : $"，兼容主版本：{string.Join(", ",
                    compatibleJavaMajorsSet.OrderBy(major => major))}")}");
    }

    private static JavaEntry? _TrySelectJava(
        Version minVer,
        Version maxVer,
        IReadOnlySet<int>? compatibleJavaMajorsSet)
    {
        return JavaRuntime.JavaSelect(
            minVer,
            maxVer,
            InstanceList.McMcInstanceSelected,
            false,
            compatibleJavaMajorsSet);
    }

    private static void _LogSelectedJava()
    {
        McLaunchLog($"选择的 Java：{mcLaunchJavaSelected}");
    }

    private static string _GetJavaDownloadCode(
        Version minVer,
        Version maxVer,
        IReadOnlySet<int>? compatibleJavaMajorsSet)
    {
        var normalizedMin = JavaManager.NormalizeVersion(minVer);
        var normalizedMax = JavaManager.NormalizeVersion(maxVer);
        var compatibleDownloadMajor = compatibleJavaMajorsSet
            ?.Where(major =>
            {
                var majorMinVer = JavaManager.NormalizeVersion(McJavaVersionPolicy.MinMajor(major));
                var majorMaxVer = JavaManager.NormalizeVersion(McJavaVersionPolicy.MaxMajor(major));
                return majorMaxVer >= normalizedMin && majorMinVer <= normalizedMax;
            })
            .OrderBy(major => major)
            .FirstOrDefault();

        if (compatibleDownloadMajor > 0)
            return compatibleDownloadMajor.Value.ToString();

        if (normalizedMin.Major >= 9)
            return normalizedMin.Major.ToString();

        if (normalizedMax < JavaManager.NormalizeVersion(McJavaVersionPolicy.Java8Min))
        {
            LaunchUi.ShowMessageBox(
                InstanceList.McMcInstanceSelected!.Info.HasForge
                    ? Lang.Text("Minecraft.Launch.Java.NeedLegacyJavaFixerOrJava7")
                    : Lang.Text("Minecraft.Launch.Java.NeedJava7"),
                Lang.Text("Minecraft.Launch.Java.NotFound.Title"));
            throw new UserAlreadyNotifiedException();
        }

        var java8U140 = JavaManager.NormalizeVersion(new Version(1, 8, 0, 140));
        var java8U321 = JavaManager.NormalizeVersion(McJavaVersionPolicy.Java8U321);
        if (normalizedMin > java8U140 && normalizedMax < java8U321)
        {
            LaunchUi.ShowMessageBox(
                Lang.Text("Minecraft.Launch.Java.NeedJava8U141ToU320"),
                Lang.Text("Minecraft.Launch.Java.NotFound.Title"));
            throw new UserAlreadyNotifiedException();
        }

        if (normalizedMin > java8U140)
        {
            LaunchUi.ShowMessageBox(
                Lang.Text("Minecraft.Launch.Java.NeedJava8U141OrLater"),
                Lang.Text("Minecraft.Launch.Java.NotFound.Title"));
            throw new UserAlreadyNotifiedException();
        }

        return 8.ToString();
    }

    private static void _DownloadJava(Loading.LoaderTask<int, int> task, string javaComponent)
    {
        var javaLoader = JavaRuntime.GetJavaDownloadLoader();
        try
        {
            javaLoader.Start(javaComponent, true);
            while (javaLoader.State == LoadState.Loading && !task.IsAborted)
            {
                task.Progress = javaLoader.Progress;
                Thread.Sleep(10);
            }
        }
        finally
        {
            javaLoader.Abort();
        }
    }
}
