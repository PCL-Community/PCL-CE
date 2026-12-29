using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Configuration;

namespace PCL.Test.App.Configuration;

[TestClass]
public sealed class ConfigItemTest
{
    [TestMethod]
    public void PreviewCanCancelOrReplaceAReadBeforeRegularObserversRun()
    {
        var item = new ConfigItem<int>("item", 0, ConfigSource.Shared);
        var seen = new List<object?>();
        item.Observe(new ConfigObserver(ConfigEvent.Read, args => seen.Add(args.Value)));
        item.Observe(new ConfigObserver(ConfigEvent.Update, _ => Assert.Fail()));
        var cancel = new ConfigObserver(ConfigEvent.Get, args => args.Cancelled = true, true);
        item.Observe(cancel);

        Assert.IsTrue(item.TriggerEvent(ConfigEvent.Get, null, true)?.Cancelled);
        Assert.IsEmpty(seen);

        item.Unobserve(cancel);
        item.Observe(
            new ConfigObserver(ConfigEvent.Get, args => args.NewValueReplacement = 7, true));
        var result = item.TriggerEvent(ConfigEvent.Get, null, true);

        Assert.AreEqual(7, result?.Value);
        Assert.AreSequenceEqual([7], seen);
    }

    [TestMethod]
    public void ConcurrentFirstWritesKeepContextsSeparateFromTheGlobalValue()
    {
        var cache = new ConfigValueCache<int>();
        cache.Write(-1);
        Parallel.For(0, 64, i => cache.Write(i, i));

        Assert.IsTrue(cache.TryRead(out var global));
        Assert.AreEqual(-1, global);
        for (var i = 0; i < 64; i++)
        {
            Assert.IsTrue(cache.TryRead(out var value, i));
            Assert.AreEqual(i, value);
        }

        cache.InvalidateAll();
        Assert.IsFalse(cache.Exists());
        Assert.IsFalse(cache.Exists(0));
    }
}