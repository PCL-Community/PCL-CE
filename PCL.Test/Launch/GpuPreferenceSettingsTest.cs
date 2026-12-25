using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test;

[TestClass]
public sealed class GpuPreferenceSettingsTest
{
    [TestMethod]
    public void UsesPlatformDefaultWhenUnset()
    {
        Assert.IsTrue(GpuPreferenceSettings.Resolve(false, true, true, true));
        Assert.IsFalse(GpuPreferenceSettings.Resolve(true, true, true, false));
    }

    [TestMethod]
    public void ForcesOffWhenPlatformUnsupported()
    {
        Assert.IsFalse(GpuPreferenceSettings.Resolve(true, false, false, true));
    }

    [TestMethod]
    public void StoredValueWinsWhenConfigured()
    {
        Assert.IsFalse(GpuPreferenceSettings.Resolve(false, false, true, true));
        Assert.IsTrue(GpuPreferenceSettings.Resolve(true, false, true, false));
    }
}