using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Platform;
using PCL.Platform;

namespace PCL.Core.Test.Platform;

[TestClass]
public sealed class LaunchEnvironmentTest
{
    private static readonly string[] GraphicsEnvironmentKeys =
    [
        "DRI_PRIME",
        "__NV_PRIME_RENDER_OFFLOAD",
        "__GLX_VENDOR_LIBRARY_NAME",
        "__VK_LAYER_NV_optimus",
        "LIBGL_ALWAYS_SOFTWARE",
        "GALLIUM_DRIVER",
        "MESA_LOADER_DRIVER_OVERRIDE"
    ];

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    public void LinuxGpuPreferenceSetsPrimeVariables()
    {
        var startInfo = CreateStartInfo();

        var service = new LinuxLaunchEnvironmentService();
        Assert.IsTrue(service.IsSupported);

        service.ApplyGpuPreference(startInfo, true, _ => { });

        Assert.AreEqual("1", startInfo.Environment["DRI_PRIME"]);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    public void LinuxRendererSetsMesaVariables()
    {
        var startInfo = CreateStartInfo();

        new LinuxLaunchEnvironmentService().ApplyRenderer(
            startInfo,
            GameRenderer.Llvmpipe,
            _ => { });

        Assert.AreEqual("1", startInfo.Environment["LIBGL_ALWAYS_SOFTWARE"]);
        Assert.AreEqual("llvmpipe", startInfo.Environment["GALLIUM_DRIVER"]);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    public void LinuxRendererIgnoresD3D12()
    {
        var startInfo = CreateStartInfo();

        new LinuxLaunchEnvironmentService().ApplyRenderer(
            startInfo,
            GameRenderer.D3D12,
            _ => { });

        Assert.IsFalse(startInfo.Environment.ContainsKey("LIBGL_ALWAYS_SOFTWARE"));
        Assert.IsFalse(startInfo.Environment.ContainsKey("GALLIUM_DRIVER"));
        Assert.IsFalse(startInfo.Environment.ContainsKey("MESA_LOADER_DRIVER_OVERRIDE"));
    }

    [TestMethod]
    public void UnsupportedLaunchEnvironmentDoesNothing()
    {
        var startInfo = CreateStartInfo();
        var service = new UnsupportedLaunchEnvironmentService();
        var logs = new List<string>();
        Assert.IsFalse(service.IsSupported);

        service.ApplyGpuPreference(startInfo, true, logs.Add);
        service.ApplyRenderer(startInfo, GameRenderer.Zink, logs.Add);

        Assert.IsFalse(startInfo.Environment.ContainsKey("DRI_PRIME"));
        Assert.IsFalse(startInfo.Environment.ContainsKey("LIBGL_ALWAYS_SOFTWARE"));
        Assert.IsEmpty(logs);
    }

    private static ProcessStartInfo CreateStartInfo()
    {
        var startInfo = new ProcessStartInfo();
        foreach (var key in GraphicsEnvironmentKeys)
            startInfo.Environment.Remove(key);
        return startInfo;
    }
}