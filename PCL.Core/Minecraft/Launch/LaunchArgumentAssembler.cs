using System.Collections.Generic;
using System.Linq;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Java;

namespace PCL.Core.Minecraft.Launch;

public sealed record LaunchArgumentSet(
    IReadOnlyList<string> Jvm,
    IReadOnlyList<string> Game,
    IReadOnlyList<string> All,
    IReadOnlyDictionary<string, string> Replacements);

/// <summary>组装 JVM、游戏参数并完成占位符替换。</summary>
public sealed class LaunchArgumentAssembler(LaunchResourceProvisioner? resources = null)
{
    private readonly LaunchResourceProvisioner _resources =
        resources ?? new LaunchResourceProvisioner();

    public LaunchArgumentSet Build(
        MinecraftInstance instance,
        LaunchCredential credential,
        LaunchRequest request,
        GameFilePlan plan,
        JavaEntry java,
        NativesExtractor natives,
        ILaunchSettings settings)
    {
        var gameBuilder = new GameArgumentBuilder(
            instance,
            credential,
            request,
            plan.Libraries,
            plan.ClientJar,
            java,
            natives,
            settings);
        var jvm = new JvmArgumentBuilder(
            instance,
            credential,
            plan.Libraries,
            java,
            natives,
            _resources,
            settings).Build();
        var game = gameBuilder.Build();
        var replacements = gameBuilder.BuildReplacements();
        var all = new ArgumentSubstitutor(replacements)
            .Replace(jvm.Concat(game))
            .ToList();
        return new LaunchArgumentSet(jvm, game, all, replacements);
    }
}