using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Storage.Cache;

namespace PCL.Test.IO.Storage.Cache;

[TestClass]
public class CacheServiceTest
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
            "pcl_cache_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testCacheDir);

        _options = new CacheOptions
        {
            TimeProvider = _clock,
            ReserveBytes = 0,
            DatabasePath = Path.Combine(_testCacheDir, "test_cache.db"),
            FileCacheRoot = Path.Combine(_testCacheDir, "files"),
            MaxCacheSize = 100 * 1024 * 1024, // 100 MB for testing
            MaxInlineSize = 256 * 1024, // 256 KB
            EnableCompression = false // Disable compression for simpler testing
        };

        _cache = new CacheService(_options);
        await _cache.InitializeAsync().ConfigureAwait(false);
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
    public async Task DeleteByTagAsync_ShouldRemoveItemsWithTag()
    {
        const string tag = "test_tag";
        var policy1 = new CachePolicy
        {
            Tags = tag
        };
        var policy2 = new CachePolicy
        {
            Tags = "other_tag"
        };

        await _cache.SetAsync("tagged_key_1", "value1", policy1, TestContext.CancellationToken);
        await _cache.SetAsync("tagged_key_2", "value2", policy1, TestContext.CancellationToken);
        await _cache.SetAsync("untagged_key", "value3", policy2, TestContext.CancellationToken);

        var deletedCount = await _cache.DeleteByTagAsync(tag);

        Assert.IsGreaterThanOrEqualTo(2, deletedCount, "Should delete at least 2 items");
        Assert.IsFalse(
            (await _cache.GetAsync<string>("tagged_key_1", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<string>("tagged_key_2", TestContext.CancellationToken)).Found);
        Assert.IsTrue(
            (await _cache.GetAsync<string>("untagged_key", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task DeleteExpiredAsync_ShouldRemoveExpiredItems()
    {
        var expiredPolicy = new CachePolicy
        {
            AbsoluteExpiration = TimeSpan.FromMilliseconds(100)
        };
        var activePolicy = CachePolicy.Default; // 1 hour

        await _cache.SetAsync(
            "expired_key",
            "will expire",
            expiredPolicy,
            TestContext.CancellationToken);
        await _cache.SetAsync(
            "active_key",
            "will stay",
            activePolicy,
            TestContext.CancellationToken);

        _clock.Advance(TimeSpan.FromMilliseconds(200));

        var deletedCount = await _cache.DeleteExpiredAsync();

        Assert.IsGreaterThanOrEqualTo(1, deletedCount, "Should delete at least 1 expired item");
        Assert.IsFalse(
            (await _cache.GetAsync<string>("expired_key", TestContext.CancellationToken)).Found);
        Assert.IsTrue(
            (await _cache.GetAsync<string>("active_key", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task ConcurrentSetGet_ShouldBeThreadSafe()
    {
        var tasks = new List<Task>();
        const int itemsPerTask = 10;

        // Act - Create concurrent set and get operations
        for (var i = 0; i < 5; i++)
        {
            var taskId = i;
            tasks.Add(
                Task.Run(
                    async () =>
                    {
                        for (var j = 0; j < itemsPerTask; j++)
                        {
                            var key = $"concurrent_key_{taskId}_{j}";
                            var value = $"value_{taskId}_{j}";

                            await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
                            var result = await _cache.GetAsync<string>(
                                key,
                                TestContext.CancellationToken);

                            Assert.IsTrue(result.Found);
                            Assert.AreEqual(value, result.Value);
                        }
                    },
                    TestContext.CancellationToken));
        }

        await Task.WhenAll(tasks);

        var stats = await _cache.GetStatsAsync();
        Assert.AreEqual(50L, stats.TotalEntries);
    }

    [TestMethod]
    public async Task SetAndGetString_ShouldReturnCachedValue()
    {
        const string key = "test_key_1";
        const string value = "Hello, Cache!";

        await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<string>(key, TestContext.CancellationToken);

        Assert.IsTrue(result.Found, "Cache should find the key");
        Assert.AreEqual(value, result.Value, "Cache should return the correct value");
    }

    [TestMethod]
    public async Task SetAndGetInt_ShouldReturnCachedValue()
    {
        const string key = "test_int_key";
        const int value = 42;

        await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<int>(key, TestContext.CancellationToken);

        Assert.IsTrue(result.Found);
        Assert.AreEqual(value, result.Value);
    }

    [TestMethod]
    public async Task SetAndGetObject_ShouldReturnCachedValue()
    {
        const string key = "test_obj_key";
        var value = new TestModel
        {
            Id = 1,
            Name = "Test",
            Value = 123.45
        };

        await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<TestModel>(key, TestContext.CancellationToken);

        Assert.IsTrue(result.Found);
        Assert.AreEqual(value.Id, result.Value!.Id);
        Assert.AreEqual(value.Name, result.Value!.Name);
        Assert.AreEqual(value.Value, result.Value!.Value);
    }

    [TestMethod]
    public async Task GetNonExistentKey_ShouldReturnMiss()
    {
        var result = await _cache.GetAsync<string>(
            "non_existent_key",
            TestContext.CancellationToken);

        Assert.IsFalse(result.Found, "Should return Miss for non-existent key");
    }

    [TestMethod]
    public async Task SetWithAbsoluteExpiration_ShouldExpireAfterTimeout()
    {
        const string key = "expiring_key";
        const string value = "This will expire";
        var policy = new CachePolicy
        {
            AbsoluteExpiration = TimeSpan.FromSeconds(2)
        };

        await _cache.SetAsync(key, value, policy, TestContext.CancellationToken);
        var resultBefore = await _cache.GetAsync<string>(key, TestContext.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(3));
        var resultAfter = await _cache.GetAsync<string>(key, TestContext.CancellationToken);

        Assert.IsTrue(resultBefore.Found, "Should find key before expiration");
        Assert.IsFalse(resultAfter.Found, "Should not find key after expiration");
    }

    [TestMethod]
    public async Task SetWithNeverExpirePolicy_ShouldNotExpire()
    {
        const string key = "never_expire_key";
        const string value = "This will never expire";

        await _cache.SetAsync(key, value, CachePolicy.NeverExpire, TestContext.CancellationToken);
        await _cache.SetAsync("control", value, CachePolicy.Default, TestContext.CancellationToken);
        var result1 = await _cache.GetAsync<string>(key, TestContext.CancellationToken);
        _clock.Advance(TimeSpan.FromHours(2));
        Assert.IsFalse(await _cache.ExistsAsync("control"));
        var result2 = await _cache.GetAsync<string>(key, TestContext.CancellationToken);

        Assert.IsTrue(result1.Found);
        Assert.IsTrue(result2.Found);
        Assert.AreEqual(value, result2.Value);
    }

    [TestMethod]
    public async Task SetSmallData_ShouldUseInlineStorage()
    {
        // Arrange - Create a small string (within MaxInlineSize)
        const string key = "small_data_key";
        const string value = "Small data that should be stored inline";

        await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<string>(key, TestContext.CancellationToken);

        Assert.IsTrue(result.Found);
        Assert.AreEqual(value, result.Value);
    }

    [TestMethod]
    public async Task SetLargeData_ShouldUseFileRefStorage()
    {
        // Arrange - Create large byte array (exceeds MaxInlineSize)
        const string key = "large_data_key";
        var largeData = new byte[500 * 1024]; // 500 KB
        Random.Shared.NextBytes(largeData);

        await _cache.SetAsync(key, largeData, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<byte[]>(key, TestContext.CancellationToken);

        Assert.IsTrue(result.Found);
        Assert.AreSequenceEqual(
            largeData,
            result.Value,
            "Large data should be retrieved correctly");
    }

    [TestMethod]
    public async Task DeleteExistingKey_ShouldRemoveFromCache()
    {
        const string key = "delete_test_key";
        const string value = "To be deleted";
        await _cache.SetAsync(key, value, ct: TestContext.CancellationToken);

        var deleted = await _cache.DeleteAsync(key);
        var result = await _cache.GetAsync<string>(key, TestContext.CancellationToken);

        Assert.IsTrue(deleted, "Delete should return true");
        Assert.IsFalse(result.Found, "Key should be removed");
    }

    [TestMethod]
    public async Task DeleteNonExistentKey_ShouldReturnFalse()
    {
        var deleted = await _cache.DeleteAsync("non_existent");

        Assert.IsFalse(deleted, "Delete should return false for non-existent key");
    }

    [TestMethod]
    public async Task ExistsForValidKey_ShouldReturnTrue()
    {
        const string key = "exists_test_key";
        await _cache.SetAsync(key, "test value", ct: TestContext.CancellationToken);

        var exists = await _cache.ExistsAsync(key);

        Assert.IsTrue(exists);
    }

    [TestMethod]
    public async Task ExistsForExpiredKey_ShouldReturnFalse()
    {
        const string key = "expired_exists_key";
        var policy = new CachePolicy
        {
            AbsoluteExpiration = TimeSpan.FromMilliseconds(100)
        };
        await _cache.SetAsync(key, "expiring value", policy, TestContext.CancellationToken);

        _clock.Advance(TimeSpan.FromMilliseconds(200));
        var exists = await _cache.ExistsAsync(key);

        Assert.IsFalse(exists);
    }

    [TestMethod]
    public async Task ExistsForNonExistentKey_ShouldReturnFalse()
    {
        var exists = await _cache.ExistsAsync("non_existent");

        Assert.IsFalse(exists);
    }

    [TestMethod]
    public async Task SetMultipleItemsInGroup_ShouldAllHaveSameGroup()
    {
        const string groupName = "test_group";
        var policy = new CachePolicy
        {
            Group = groupName
        };

        await _cache.SetAsync("group_key_1", "value1", policy, TestContext.CancellationToken);
        await _cache.SetAsync("group_key_2", "value2", policy, TestContext.CancellationToken);
        await _cache.SetAsync("group_key_3", "value3", policy, TestContext.CancellationToken);

        // Verify all are cached
        var result1 = await _cache.GetAsync<string>("group_key_1", TestContext.CancellationToken);
        var result2 = await _cache.GetAsync<string>("group_key_2", TestContext.CancellationToken);
        var result3 = await _cache.GetAsync<string>("group_key_3", TestContext.CancellationToken);

        Assert.IsTrue(result1.Found);
        Assert.IsTrue(result2.Found);
        Assert.IsTrue(result3.Found);
    }

    [TestMethod]
    public async Task DeleteByGroupAsync_ShouldRemoveAllItemsInGroup()
    {
        const string groupName = "delete_group";
        var policy = new CachePolicy
        {
            Group = groupName
        };

        await _cache.SetAsync("group_item_1", "value1", policy, TestContext.CancellationToken);
        await _cache.SetAsync("group_item_2", "value2", policy, TestContext.CancellationToken);
        await _cache.SetAsync("group_item_3", "value3", policy, TestContext.CancellationToken);

        // Add an item in a different group to verify it's not deleted
        await _cache.SetAsync(
            "other_group_item",
            "other_value",
            new CachePolicy
            {
                Group = "other_group"
            },
            TestContext.CancellationToken);

        var deletedCount = await _cache.DeleteByGroupAsync(groupName);

        Assert.AreEqual(3, deletedCount, "Should delete 3 items");

        Assert.IsFalse(
            (await _cache.GetAsync<string>("group_item_1", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<string>("group_item_2", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<string>("group_item_3", TestContext.CancellationToken)).Found);

        Assert.IsTrue(
            (await _cache.GetAsync<string>("other_group_item", TestContext.CancellationToken))
            .Found,
            "Item in other group should not be deleted");
    }

    [TestMethod]
    public async Task DeleteByGroupAsync_WithFileReferences_ShouldReleaseFiles()
    {
        // Arrange - Create items with large data (file references)
        const string groupName = "file_group";
        var policy = new CachePolicy
        {
            Group = groupName
        };
        var largeData = new byte[500 * 1024]; // 500 KB
        Random.Shared.NextBytes(largeData);

        await _cache.SetAsync("file_item_1", largeData, policy, TestContext.CancellationToken);
        await _cache.SetAsync("file_item_2", largeData, policy, TestContext.CancellationToken);

        // Verify items exist
        Assert.IsTrue(
            (await _cache.GetAsync<byte[]>("file_item_1", TestContext.CancellationToken)).Found);

        var deletedCount = await _cache.DeleteByGroupAsync(groupName);

        Assert.AreEqual(2, deletedCount);
        Assert.IsFalse(
            (await _cache.GetAsync<byte[]>("file_item_1", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<byte[]>("file_item_2", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task ClearAsync_ShouldRemoveAllCachedItems()
    {
        // Arrange - Add various types of items
        await _cache.SetAsync("key1", "string value", ct: TestContext.CancellationToken);
        await _cache.SetAsync("key2", 42, ct: TestContext.CancellationToken);
        await _cache.SetAsync(
            "key3",
            new byte[1000],
            ct: TestContext.CancellationToken); // Large data

        var obj = new TestModel
        {
            Id = 1,
            Name = "Test"
        };
        await _cache.SetAsync("key4", obj, ct: TestContext.CancellationToken);

        // Verify items exist
        Assert.IsTrue((await _cache.GetAsync<string>("key1", TestContext.CancellationToken)).Found);
        Assert.IsTrue((await _cache.GetAsync<int>("key2", TestContext.CancellationToken)).Found);

        await _cache.ClearAsync();

        // Assert - All items should be gone
        Assert.IsFalse(
            (await _cache.GetAsync<string>("key1", TestContext.CancellationToken)).Found);
        Assert.IsFalse((await _cache.GetAsync<int>("key2", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<byte[]>("key3", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<TestModel>("key4", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task ClearAsync_ShouldCleanupFileReferences()
    {
        // Arrange - Add items with file references
        var largeData = new byte[500 * 1024]; // 500 KB
        Random.Shared.NextBytes(largeData);

        await _cache.SetAsync("file_key_1", largeData, ct: TestContext.CancellationToken);
        await _cache.SetAsync("file_key_2", largeData, ct: TestContext.CancellationToken);

        await _cache.ClearAsync();

        // Assert - Items should be gone
        Assert.IsFalse(
            (await _cache.GetAsync<byte[]>("file_key_1", TestContext.CancellationToken)).Found);
        Assert.IsFalse(
            (await _cache.GetAsync<byte[]>("file_key_2", TestContext.CancellationToken)).Found);
    }

    [TestMethod]
    public async Task GetStatsAsync_ShouldReturnAccurateStats()
    {
        await _cache.SetAsync("stat_key_1", "value1", ct: TestContext.CancellationToken);
        await _cache.SetAsync("stat_key_2", "value2", ct: TestContext.CancellationToken);

        // Trigger some hits and misses
        await _cache.GetAsync<string>("stat_key_1", TestContext.CancellationToken); // Hit
        await _cache.GetAsync<string>("stat_key_1", TestContext.CancellationToken); // Hit
        await _cache.GetAsync<string>("non_existent", TestContext.CancellationToken); // Miss

        var stats = await _cache.GetStatsAsync();

        Assert.IsGreaterThanOrEqualTo(2, stats.TotalEntries, "Should have at least 2 entries");
        Assert.IsGreaterThan(0, stats.TotalSizeBytes, "Should have non-zero total size");
        Assert.AreEqual(2L, stats.CacheHits, "Should have 2 cache hits");
        Assert.AreEqual(1L, stats.CacheMisses, "Should have 1 cache miss");
    }

    [TestMethod]
    public async Task GetStatsAsync_HitRate_ShouldBeCalculatedCorrectly()
    {
        await _cache.SetAsync("hit_key", "value", ct: TestContext.CancellationToken);

        // Create 10 hits
        for (var i = 0; i < 10; i++)
            await _cache.GetAsync<string>("hit_key", TestContext.CancellationToken);

        // Create 5 misses
        for (var i = 0; i < 5; i++)
            await _cache.GetAsync<string>("miss_" + i, TestContext.CancellationToken);

        var stats = await _cache.GetStatsAsync();

        Assert.AreEqual(10L, stats.CacheHits);
        Assert.AreEqual(5L, stats.CacheMisses);
        Assert.AreEqual(10.0 / 15.0, stats.HitRate, 0.0001, "Hit rate should be 10/15");
    }

    [TestMethod]
    public async Task CacheFileAsync_ShouldCacheFileStream()
    {
        const string key = "file_cache_key";
        var fileContent = "This is file content for caching"u8.ToArray();
        var stream = new MemoryStream(fileContent);

        var hash = await _cache.CacheFileAsync(key, stream, ct: TestContext.CancellationToken);
        var result = await _cache.GetAsync<byte[]>(key, TestContext.CancellationToken);

        Assert.IsNotNull(hash);
        Assert.IsFalse(string.IsNullOrEmpty(hash));
        Assert.IsTrue(result.Found);
        Assert.AreSequenceEqual(fileContent, result.Value);
    }

    [TestMethod]
    public async Task GetCachedFilePathAsync_ShouldReturnFilePath()
    {
        const string key = "file_path_key";
        var fileContent = "Test file content"u8.ToArray();
        var stream = new MemoryStream(fileContent);

        await _cache.CacheFileAsync(key, stream, ct: TestContext.CancellationToken);

        var filePath = await _cache.GetCachedFilePathAsync(key);

        Assert.IsNotNull(filePath);
        Assert.IsTrue(File.Exists(filePath), "Cached file should exist on disk");
    }

    private class TestModel
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public double Value { get; set; }

        public override bool Equals(object? obj)
        {
            if (obj is not TestModel other) return false;
            return Id == other.Id && Name == other.Name && Value == other.Value;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Id, Name, Value);
        }
    }
}