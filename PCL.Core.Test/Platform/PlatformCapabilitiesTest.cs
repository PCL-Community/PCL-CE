using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Platform;

namespace PCL.Core.Test.Platform;

[TestClass]
public sealed class PlatformCapabilitiesTest
{
    [TestMethod]
    public void RendererCapabilitiesMatchPlatform()
    {
        Assert.Contains(GameRenderer.D3D12, PlatformCapabilities.Windows.SupportedRenderers);
        Assert.DoesNotContain(GameRenderer.D3D12, PlatformCapabilities.Linux.SupportedRenderers);
        Assert.IsEmpty(PlatformCapabilities.MacOs.SupportedRenderers);
        Assert.IsFalse(PlatformCapabilities.MacOs.SupportsGpuPreference);
        Assert.IsTrue(PlatformCapabilities.Windows.GpuPreferenceEnabledByDefault);
        Assert.IsFalse(PlatformCapabilities.Linux.GpuPreferenceEnabledByDefault);
        Assert.IsFalse(PlatformCapabilities.MacOs.GpuPreferenceEnabledByDefault);
        Assert.AreEqual(
            RendererBackend.MesaLoaderWindows,
            PlatformCapabilities.Windows.RendererBackend);
        Assert.AreEqual(
            RendererBackend.MesaEnvironment,
            PlatformCapabilities.Linux.RendererBackend);
        Assert.AreEqual(RendererBackend.None, PlatformCapabilities.MacOs.RendererBackend);
    }
}