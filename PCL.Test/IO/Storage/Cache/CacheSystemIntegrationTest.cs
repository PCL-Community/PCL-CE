using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Storage.Cache;

namespace PCL.Test.IO.Storage.Cache;

[TestClass]
public class CacheSystemIntegrationTest
{
    private readonly FakeTimeProvider _clock = new();
    private CacheService _cache = null!;
    private CacheOptions _options = null!;
    private string _testCacheDir = null!;

    public TestContext TestContext { get; set; }

    [TestInitialize]
    public async Task Setup()
    {
        _testCacheDir = Path.Combine(
            Path.GetTempPath(),
            "pcl_integration_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testCacheDir);

        _options = new CacheOptions
        {
            TimeProvider = _clock,
            ReserveBytes = 0,
            DatabasePath = Path.Combine(_testCacheDir, "cache.db"),
            FileCacheRoot = Path.Combine(_testCacheDir, "files"),
            MaxCacheSize = 50 * 1024 * 1024, // 50 MB
            MaxInlineSize = 64 * 1024, // 64 KB
            EnableCompression = false
        };

        _cache = new CacheService(_options);
        await _cache.InitializeAsync();
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        try
        {
            if (_cache != null)
                await _cache.DisposeAsync();
        }
        finally
        {
            if (_options != null)
                await SqliteTestCleanup.DeleteDirectoryAsync(_options.DatabasePath);
        }
    }

    [TestMethod]
    public async Task MixedInlineAndFileStorage_ShouldCoexist()
    {
        // Arrange - Mix small and large items
        var smallItems = new Dictionary<string, string>();
        var largeItems = new Dictionary<string, byte[]>();

        // Store small items (inline)
        for (var i = 0; i < 5; i++)
        {
            var key = $"small_{i}";
            var value = $"Small value {i}";
            smallItems[key] = value;
            await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
        }

        // Store large items (file ref)
        for (var i = 0; i < 3; i++)
        {
            var key = $"large_{i}";
            var value = new byte[200 * 1024]; // 200 KB
            Random.Shared.NextBytes(value);
            largeItems[key] = value;
            await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
        }

        // Act & Assert - Verify all items
        foreach (var (key, value) in smallItems)
        {
            var result = await _cache.GetAsync<string>(key, TestContext.CancellationToken);
            Assert.IsTrue(result.Found);
            Assert.AreEqual(value, result.Value);
        }

        foreach (var (key, value) in largeItems)
        {
            var result = await _cache.GetAsync<byte[]>(key, TestContext.CancellationToken);
            Assert.IsTrue(result.Found);
            Assert.AreSequenceEqual(value, result.Value);
        }

        // Verify stats
        var stats = await _cache.GetStatsAsync();
        Assert.IsGreaterThanOrEqualTo(5, stats.InlineEntries);
        Assert.IsGreaterThanOrEqualTo(3, stats.FileEntries);
    }

    [TestMethod]
    public async Task MultipleGroups_ShouldBeDeletedIndependently()
    {
        var groups = new[]
        {
            "group1",
            "group2",
            "group3"
        };
        const int itemsPerGroup = 4;

        foreach (var group in groups)
        {
            var policy = new CachePolicy
            {
                Group = group
            };
            for (var i = 0; i < itemsPerGroup; i++)
                await _cache.SetAsync(
                    $"{group}_item_{i}",
                    $"Value in {group}_{i}",
                    policy,
                    TestContext.CancellationToken);
        }

        // Verify all were cached
        var stats1 = await _cache.GetStatsAsync();
        Assert.AreEqual(groups.Length * itemsPerGroup, stats1.TotalEntries);

        // Act - Delete first group
        var deletedCount = await _cache.DeleteByGroupAsync("group1");

        Assert.AreEqual(itemsPerGroup, deletedCount);

        // Verify other groups still exist
        for (var i = 0; i < itemsPerGroup; i++)
        {
            Assert.IsFalse(
                (await _cache.GetAsync<string>($"group1_item_{i}", TestContext.CancellationToken))
                .Found);
            Assert.IsTrue(
                (await _cache.GetAsync<string>($"group2_item_{i}", TestContext.CancellationToken))
                .Found);
            Assert.IsTrue(
                (await _cache.GetAsync<string>($"group3_item_{i}", TestContext.CancellationToken))
                .Found);
        }

        var stats2 = await _cache.GetStatsAsync();
        Assert.AreEqual((groups.Length - 1) * itemsPerGroup, stats2.TotalEntries);
    }

    [TestMethod]
    public async Task MixedExpirationDates_ShouldExpireIndependently()
    {
        var shortLived = new CachePolicy
        {
            AbsoluteExpiration = TimeSpan.FromSeconds(2)
        };
        var mediumLived = new CachePolicy
        {
            AbsoluteExpiration = TimeSpan.FromSeconds(6)
        };
        var longLived = new CachePolicy
        {
            AbsoluteExpiration = TimeSpan.FromSeconds(10)
        };

        await _cache.SetAsync("short", "expires first", shortLived, TestContext.CancellationToken);
        await _cache.SetAsync(
            "medium",
            "expires second",
            mediumLived,
            TestContext.CancellationToken);
        await _cache.SetAsync("long", "expires last", longLived, TestContext.CancellationToken);

        Assert.AreEqual(0L, (await _cache.GetStatsAsync()).ExpiredEntries);
        _clock.Advance(TimeSpan.FromSeconds(2.6));
        Assert.AreEqual(1L, (await _cache.GetStatsAsync()).ExpiredEntries);
        Assert.IsFalse(
            (await _cache.GetAsync<string>("short", TestContext.CancellationToken)).Found);
        Assert.IsTrue(
            (await _cache.GetAsync<string>("medium", TestContext.CancellationToken)).Found);
        Assert.IsTrue((await _cache.GetAsync<string>("long", TestContext.CancellationToken)).Found);

        _clock.Advance(TimeSpan.FromSeconds(4));
        Assert.IsFalse(
            (await _cache.GetAsync<string>("short", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<string>("medium", TestContext.CancellationToken)).Found);
        Assert.IsTrue((await _cache.GetAsync<string>("long", TestContext.CancellationToken)).Found);

        _clock.Advance(TimeSpan.FromSeconds(4));
        Assert.IsFalse(
            (await _cache.GetAsync<string>("long", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task EvictionPrefersLowerPrioritiesAndExcludesProtectedEntries()
    {
        foreach (var priority in new[]
                 {
                     CachePriority.High,
                     CachePriority.NeverEvict,
                     CachePriority.Normal,
                     CachePriority.Low
                 })
            await _cache.SetAsync(
                priority.ToString(),
                "data",
                new CachePolicy
                {
                    Priority = priority
                },
                TestContext.CancellationToken);

        using var storage = new SqliteCacheStorage(_options.DatabasePath);
        var candidates =
            await storage.GetEvictionCandidatesAsync(10, TestContext.CancellationToken);
        Assert.AreSequenceEqual(
            ["Low", "Normal", "High"],
            candidates.Select(entry => entry.CacheKey).ToArray());
        Assert.AreEqual(4L, (await _cache.GetStatsAsync()).TotalEntries);
    }

    [TestMethod]
    public async Task StatsAfterOperations_ShouldBeAccurate()
    {
        // Arrange - Perform various operations
        var initialStats = await _cache.GetStatsAsync();
        var initialCount = initialStats.TotalEntries;

        // Add items
        await _cache.SetAsync("stat_key_1", "value1", ct: TestContext.CancellationToken);
        await _cache.SetAsync("stat_key_2", new byte[10000], ct: TestContext.CancellationToken);

        // Perform hits and misses
        await _cache.GetAsync<string>("stat_key_1", TestContext.CancellationToken); // Hit
        await _cache.GetAsync<string>("stat_key_1", TestContext.CancellationToken); // Hit
        await _cache.GetAsync<string>("non_existent", TestContext.CancellationToken); // Miss

        // Delete one
        await _cache.DeleteAsync("stat_key_1");

        var finalStats = await _cache.GetStatsAsync();

        Assert.AreEqual(initialCount + 1, finalStats.TotalEntries); // Only stat_key_2 should remain
        Assert.AreEqual(2L, finalStats.CacheHits);
        Assert.AreEqual(1L, finalStats.CacheMisses);
    }

    [TestMethod]
    public async Task ConcurrentDeletesPreserveUnrelatedEntries()
    {
        var ct = TestContext.CancellationToken;
        var group = new CachePolicy
        {
            Group = "temporary"
        };
        for (var i = 0; i < 20; i++)
        {
            await _cache.SetAsync($"delete-{i}", i, ct: ct);
            await _cache.SetAsync($"group-{i}", i, group, ct);
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writers = Enumerable
            .Range(0, 20)
            .Select(async i =>
            {
                await start.Task;
                await _cache.SetAsync($"keep-{i}", $"value-{i}", ct: ct);
            });
        var deletes = Enumerable
            .Range(0, 20)
            .Select(async i =>
            {
                await start.Task;
                await _cache.DeleteAsync($"delete-{i}");
            });
        var tasks = writers.Concat(deletes).Append(DeleteGroupAsync()).ToArray();
        start.SetResult();
        await Task.WhenAll(tasks);

        for (var i = 0; i < 20; i++)
        {
            Assert.IsFalse(await _cache.ExistsAsync($"delete-{i}"));
            Assert.IsFalse(await _cache.ExistsAsync($"group-{i}"));
            var result = await _cache.GetAsync<string>($"keep-{i}", ct);
            Assert.IsTrue(result.Found);
            Assert.AreEqual($"value-{i}", result.Value);
        }

        Assert.AreEqual(20L, (await _cache.GetStatsAsync()).TotalEntries);

        async Task DeleteGroupAsync()
        {
            await start.Task;
            await _cache.DeleteByGroupAsync("temporary");
        }
    }

    [TestMethod]
    public async Task CacheFileAsync_WithLargeFile_ShouldStore()
    {
        var largeData = new byte[5 * 1024 * 1024]; // 5 MB
        Random.Shared.NextBytes(largeData);
        var stream = new MemoryStream(largeData);

        var hash = await _cache.CacheFileAsync(
            "large_file",
            stream,
            ct: TestContext.CancellationToken);
        var filePath = await _cache.GetCachedFilePathAsync("large_file");

        Assert.IsNotNull(hash);
        Assert.IsNotNull(filePath);
        Assert.IsTrue(File.Exists(filePath));
    }

    [TestMethod]
    public async Task CacheFileAsync_ThenRetrieve_ShouldReturnExactContent()
    {
        var fileContent = "File content for integration test"u8.ToArray();
        var stream = new MemoryStream(fileContent);

        var hash = await _cache.CacheFileAsync(
            "test_file",
            stream,
            ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<byte[]>("test_file", TestContext.CancellationToken);

        Assert.IsTrue(result.Found);
        Assert.AreSequenceEqual(fileContent, result.Value);
    }

    [TestMethod]
    public async Task ClearAsync_ShouldRemoveEverything()
    {
        // Arrange - Fill cache with various items
        var policy1 = new CachePolicy
        {
            Group = "group1"
        };
        var policy2 = new CachePolicy
        {
            Group = "group2",
            Tags = "tag1"
        };

        await _cache.SetAsync(
            "inline_1",
            "Small inline data",
            policy1,
            TestContext.CancellationToken);
        await _cache.SetAsync(
            "inline_2",
            "Another inline item",
            policy1,
            TestContext.CancellationToken);
        await _cache.SetAsync(
            "file_1",
            new byte[100 * 1024],
            policy2,
            TestContext.CancellationToken); // 100 KB
        await _cache.SetAsync(
            "file_2",
            new byte[100 * 1024],
            policy2,
            TestContext.CancellationToken); // 100 KB

        var statsBeforeClear = await _cache.GetStatsAsync();
        Assert.IsGreaterThanOrEqualTo(4, statsBeforeClear.TotalEntries);

        await _cache.ClearAsync();

        var statsAfterClear = await _cache.GetStatsAsync();
        Assert.AreEqual(0, statsAfterClear.TotalEntries);

        // Verify individual lookups fail
        Assert.IsFalse(
            (await _cache.GetAsync<string>("inline_1", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<string>("file_1", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task SequentialClearAndCacheRefill_ShouldWork()
    {
        // Arrange initial data
        await _cache.SetAsync("key_1", "value_1", ct: TestContext.CancellationToken);
        var statsBefore = await _cache.GetStatsAsync();

        // Act - Clear and refill
        await _cache.ClearAsync();
        var statsAfterClear = await _cache.GetStatsAsync();

        await _cache.SetAsync("key_1", "value_1_new", ct: TestContext.CancellationToken);
        await _cache.SetAsync("key_2", "value_2", ct: TestContext.CancellationToken);
        var statsAfterRefill = await _cache.GetStatsAsync();

        Assert.IsGreaterThanOrEqualTo(1, statsBefore.TotalEntries);
        Assert.AreEqual(0, statsAfterClear.TotalEntries);
        Assert.AreEqual(2, statsAfterRefill.TotalEntries);
    }

    [TestMethod]
    public async Task LargeObjectSerialization_ShouldPreserveData()
    {
        var complexObject = new
        {
            Id = 12345,
            Name = "Test Object",
            Values = new[]
            {
                1,
                2,
                3,
                4,
                5
            },
            Nested = new
            {
                Description = "Nested data",
                Count = 42
            }
        };

        await _cache.SetAsync("complex_obj", complexObject, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<dynamic>("complex_obj", TestContext.CancellationToken);

        Assert.IsTrue(result.Found);
        Assert.IsNotNull(result.Value);
    }
}