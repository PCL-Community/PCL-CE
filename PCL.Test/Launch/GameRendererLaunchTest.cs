using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Platform;

namespace PCL.Test;

[TestClass]
public sealed class GameRendererLaunchTest
{
    private static readonly IReadOnlyList<GameRenderer> LinuxRenderers =
    [
        GameRenderer.Default,
        GameRenderer.Llvmpipe,
        GameRenderer.Zink
    ];

    [TestMethod]
    public void InstanceFollowsGlobalWhenValueIsZero()
    {
        Assert.AreEqual(
            GameRenderer.Zink,
            GameRendererLaunch.Resolve(
                (int)GameRenderer.Zink,
                0,
                LinuxRenderers));
    }

    [TestMethod]
    public void InstanceValueOverridesGlobal()
    {
        Assert.AreEqual(
            GameRenderer.Llvmpipe,
            GameRendererLaunch.Resolve(
                (int)GameRenderer.Zink,
                (int)GameRenderer.Llvmpipe + 1,
                LinuxRenderers));
    }

    [TestMethod]
    public void UnsupportedRendererFallsBackToDefault()
    {
        Assert.AreEqual(
            GameRenderer.Default,
            GameRendererLaunch.Resolve(
                (int)GameRenderer.Zink,
                (int)GameRenderer.D3D12 + 1,
                LinuxRenderers));
    }

    [TestMethod]
    public void InvalidValueFallsBackToDefault()
    {
        Assert.AreEqual(
            GameRenderer.Default,
            GameRendererLaunch.Normalize(99, LinuxRenderers));
    }

    [TestMethod]
    [DoNotParallelize]
    public void LaunchUsesRendererSnapshotForMatchingInstance()
    {
        var instance = new MinecraftInstance(
            Path.Combine(Path.GetTempPath(), $"PCLCE_Renderer_{Guid.NewGuid():N}"));
        GameRendererLaunch.BeginLaunch(GameRenderer.Zink, instance);
        try
        {
            Assert.AreEqual(GameRenderer.Zink, GameRendererLaunch.Resolve(instance));
        }
        finally
        {
            GameRendererLaunch.EndLaunch();
        }
    }
}