using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Storage.Cache;

namespace PCL.Test.IO.Storage.Cache;

/// <summary>
/// Unit tests for FileCacheStorage class. Tests file storage, reference counting, and
/// cleanup operations.
/// </summary>
[TestClass]
public class FileCacheStorageTest
{
    private FileCacheStorage _fileCache = null!;
    private string _testCachePath = null!;

    [TestInitialize]
    public void Setup()
    {
        _testCachePath = Path.Combine(
            Path.GetTempPath(),
            "pcl_file_cache_test_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_testCachePath);
        _fileCache = new FileCacheStorage(_testCachePath, false);
    }

    [TestCleanup]
    public void Cleanup()
    {
        _fileCache.Dispose();

        if (Directory.Exists(_testCachePath)) Directory.Delete(_testCachePath, true);
    }

    [TestMethod]
    public async Task StoreAsync_ShouldReturnHashAndCreateFile()
    {
        var content = "Test file content"u8.ToArray();
        var stream = new MemoryStream(content);

        var hash = await _fileCache.StoreAsync(stream);

        Assert.IsNotNull(hash);
        Assert.IsFalse(string.IsNullOrEmpty(hash));
        Assert.IsTrue(_fileCache.Exists(hash), "Stored file should exist");
    }

    [TestMethod]
    public async Task RetrieveAsync_ShouldReturnStoredContent()
    {
        var expectedContent = "Test content for retrieval"u8.ToArray();
        var stream = new MemoryStream(expectedContent);

        var hash = await _fileCache.StoreAsync(stream);

        using var retrievedStream = _fileCache.Retrieve(hash);

        Assert.IsNotNull(retrievedStream, "Retrieved stream should not be null");

        using var ms = new MemoryStream();
        await retrievedStream.CopyToAsync(ms);
        var retrievedContent = ms.ToArray();

        // Debug info
        Assert.AreEqual(
            expectedContent.Length,
            retrievedContent.Length,
            $"Content length mismatch. Expected: {expectedContent.Length}, Got: {retrievedContent.Length}");

        CollectionAssert.AreEqual(
            expectedContent,
            retrievedContent,
            "Retrieved content should match stored content");
    }

    [TestMethod]
    public async Task RetrieveNonExistentHash_ShouldReturnNull()
    {
        var stream = _fileCache.Retrieve("non_existent_hash_abc123def456");

        Assert.IsNull(stream);
    }

    [TestMethod]
    public async Task ReleaseAsync_ShouldDecrementRefCount()
    {
        var content = "Test"u8.ToArray();
        var stream = new MemoryStream(content);

        var hash1 = await _fileCache.StoreAsync(stream);
        stream.Position = 0;
        var hash2 = await _fileCache.StoreAsync(stream);

        // Act - Release second reference
        await _fileCache.ReleaseAsync(hash1);

        // Assert - File should still exist due to ref count
        Assert.IsTrue(_fileCache.Exists(hash1));
    }

    [TestMethod]
    public async Task ReleaseAsync_WithMultipleStores_ShouldDeleteOnLastRelease()
    {
        // Arrange - Store same content multiple times (same hash)
        var content = "Test"u8.ToArray();

        var hash1 = await _fileCache.StoreAsync(new MemoryStream(content));
        var hash2 = await _fileCache.StoreAsync(new MemoryStream(content));

        Assert.AreEqual(hash1, hash2, "Same content should produce same hash");

        // Act - Release both references
        await _fileCache.ReleaseAsync(hash1);
        var existsAfterFirstRelease = _fileCache.Exists(hash1);

        await _fileCache.ReleaseAsync(hash1);
        var existsAfterSecondRelease = _fileCache.Exists(hash1);

        Assert.IsTrue(
            existsAfterFirstRelease,
            "File should exist after first release (ref count > 0)");
        Assert.IsFalse(existsAfterSecondRelease, "File should be deleted after final release");
    }

    [TestMethod]
    public async Task ReleaseNonExistentHash_ShouldReturnFalse()
    {
        var released = await _fileCache.ReleaseAsync("non_existent_hash");

        Assert.IsFalse(released);
    }

    [TestMethod]
    public async Task ForceDeleteAsync_ShouldDeleteRegardlessOfRefCount()
    {
        var content = "Test"u8.ToArray();
        var hash = await _fileCache.StoreAsync(new MemoryStream(content));

        // Store another reference (increment ref count)
        await _fileCache.StoreAsync(new MemoryStream(content));

        await _fileCache.ForceDeleteAsync(hash);

        Assert.IsFalse(_fileCache.Exists(hash), "File should be deleted regardless of ref count");
    }

    [TestMethod]
    public async Task GetFilePathAsync_ShouldReturnValidPath()
    {
        var content = "File path test"u8.ToArray();
        var hash = await _fileCache.StoreAsync(new MemoryStream(content));

        var filePath = _fileCache.GetFilePath(hash);

        Assert.IsNotNull(filePath);
        Assert.IsTrue(File.Exists(filePath), "File should exist at returned path");
    }

    [TestMethod]
    public async Task GetFilePathForNonExistent_ShouldReturnNull()
    {
        var filePath = _fileCache.GetFilePath("non_existent_hash_abc123");

        Assert.IsNull(filePath);
    }

    [TestMethod]
    public async Task ExistsAsync_ShouldReturnTrueForStoredHash()
    {
        var content = "Test"u8.ToArray();
        var hash = await _fileCache.StoreAsync(new MemoryStream(content));

        var exists = _fileCache.Exists(hash);

        Assert.IsTrue(exists);
    }

    [TestMethod]
    public void ExistForNonExistentHash_ShouldReturnFalse()
    {
        var exists = _fileCache.Exists("non_existent_hash_xyz");

        Assert.IsFalse(exists);
    }

    [TestMethod]
    public async Task CompressionDisabledWritesOriginalBytes()
    {
        var content = "Uncompressed content"u8.ToArray();
        using var source = new MemoryStream(content);
        var hash = await _fileCache.StoreAsync(source);
        var path = _fileCache.GetFilePath(hash);
        Assert.IsNotNull(path);
        CollectionAssert.AreEqual(content, await File.ReadAllBytesAsync(path));
    }

    [TestMethod]
    public async Task KnownHashReusesStoredFileWithoutReadingSource()
    {
        var content = "Test content"u8.ToArray();
        using var source = new MemoryStream(content);
        var hash = await _fileCache.StoreAsync(source);
        using var duplicate = new ForwardOnlyStream(content);

        Assert.AreEqual(hash, await _fileCache.StoreAsync(duplicate, hash));
        Assert.AreEqual(0L, duplicate.Position);
    }

    [TestMethod]
    public async Task StoreLargeFile_ShouldWorkCorrectly()
    {
        // Arrange - Create a 10 MB file
        var largeContent = new byte[10 * 1024 * 1024];
        Random.Shared.NextBytes(largeContent);
        var stream = new MemoryStream(largeContent);

        var hash = await _fileCache.StoreAsync(stream);

        Assert.IsNotNull(hash);
        Assert.IsTrue(_fileCache.Exists(hash));

        // Verify content can be retrieved
        using var retrieved = _fileCache.Retrieve(hash);
        Assert.IsNotNull(retrieved);
        using var ms = new MemoryStream();
        await retrieved.CopyToAsync(ms);
        CollectionAssert.AreEqual(largeContent, ms.ToArray());
    }

    [TestMethod]
    public async Task StoreEmptyContent_ShouldWork()
    {
        var emptyContent = Array.Empty<byte>();
        var stream = new MemoryStream(emptyContent);

        var hash = await _fileCache.StoreAsync(stream);

        Assert.IsNotNull(hash);
        Assert.IsTrue(_fileCache.Exists(hash));
    }

    [TestMethod]
    public async Task ConcurrentStoresReturnTheCorrectContentForEachHash()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var operations = Enumerable
            .Range(0, 50)
            .Select(async index =>
            {
                var content = Encoding.UTF8.GetBytes($"item-{index}");
                using var source = new MemoryStream(content);
                await start.Task;
                var hash = await _fileCache.StoreAsync(source);
                using var stream = _fileCache.Retrieve(hash);
                Assert.IsNotNull(stream);
                using var result = new MemoryStream();
                await stream.CopyToAsync(result);
                CollectionAssert.AreEqual(content, result.ToArray());
                return hash;
            })
            .ToArray();

        start.SetResult();
        var hashes = await Task.WhenAll(operations);
        Assert.AreEqual(operations.Length, hashes.Distinct().Count());
    }

    [TestMethod]
    public async Task StoredFiles_ShouldBeInCorrectDirectoryStructure()
    {
        var content = "Test"u8.ToArray();
        var hash = await _fileCache.StoreAsync(new MemoryStream(content));

        var filePath = _fileCache.GetFilePath(hash);

        // Assert - Should be in hash[0:2] subdirectory
        Assert.IsNotNull(filePath);
        var directory = Path.GetDirectoryName(filePath);
        var directoryName = new DirectoryInfo(directory!).Name;
        Assert.AreEqual(hash[..2], directoryName, "File should be in [hash:2] subdirectory");
    }

    private sealed class ForwardOnlyStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}