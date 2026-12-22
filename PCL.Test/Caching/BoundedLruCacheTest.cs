using System;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Utils.Caching;

namespace PCL.Test.Caching;

[TestClass]
public class BoundedLruCacheTest
{
    [TestMethod]
    public void EvictsLeastRecentlyUsedEntry()
    {
        var cache = new BoundedLruCache<int, string>(2);
        cache[1] = "one";
        cache[2] = "two";

        Assert.AreEqual("one", cache[1]);
        cache[3] = "three";

        Assert.IsFalse(cache.ContainsKey(2));
        Assert.AreEqual(2, cache.Count);
    }

    [TestMethod]
    public void ExpiredEntryIsRemovedOnAccess()
    {
        var clock = new FakeTimeProvider();
        var cache = new BoundedLruCache<int, string>(
            4,
            TimeSpan.FromMilliseconds(300),
            null,
            clock)
        {
            [1] = "one"
        };

        Assert.IsTrue(cache.TryGetValue(1, out var value));
        Assert.AreEqual("one", value);

        clock.Advance(TimeSpan.FromMilliseconds(300));

        Assert.IsFalse(cache.TryGetValue(1, out _));
        Assert.AreEqual(0, cache.Count);
    }

    [TestMethod]
    public void EvictedEntryIsReported()
    {
        string? evicted = null;
        var cache = new BoundedLruCache<int, string>(1, onEvicted: value => evicted = value);
        cache[1] = "one";
        cache[2] = "two";

        Assert.AreEqual("one", evicted);
        Assert.IsFalse(cache.ContainsKey(1));
    }
}