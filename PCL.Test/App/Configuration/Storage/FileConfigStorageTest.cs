using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App;
using PCL.Core.App.Configuration.Storage;
using PCL.Core.Utils.Secret;

namespace PCL.Test.App.Configuration.Storage;

[TestClass]
public class FileConfigStorageTest
{
    [TestMethod]
    [DataRow(null, UpdateChannel.Release)]
    [DataRow("Dev", UpdateChannel.Nightly)]
    [DataRow("2", UpdateChannel.Nightly)]
    [DataRow("Nightly", UpdateChannel.Nightly)]
    [DataRow("Release", UpdateChannel.Release)]
    [DataRow("Beta", UpdateChannel.Beta)]
    public void LocalUpdateChannelSurvivesReopening(string? channel, UpdateChannel expected)
    {
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "config.v1.yml");
        const string key = "SystemUpdateChannel";
        try
        {
            if (channel is not null) File.WriteAllText(path, $"{key}: {channel}");
            var storage = new FileConfigStorage(new YamlFileProvider(path));
            try
            {
                var found = storage.GetValue<UpdateChannel>(key, out var actual);
                Assert.AreEqual(channel is not null, found);
                Assert.AreEqual(expected, actual);
            }
            finally
            {
                storage.Stop();
            }

            var reopened = new YamlFileProvider(path);
            Assert.AreEqual(channel is not null, reopened.Exists(key));
            if (channel is not null) Assert.AreEqual(expected, reopened.Get<UpdateChannel>(key));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [TestMethod]
    public void ReadsReflectLatestChangeDuringPendingSync()
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var provider = new TestFileProvider
        {
            OnSync = () =>
            {
                started.Set();
                release.Wait(TimeSpan.FromSeconds(5));
            }
        };
        var storage = new FileConfigStorage(provider);
        try
        {
            storage.SetValue("preset", "old");
            Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(15)));
            storage.Delete("preset");
            Assert.IsFalse(storage.Exists("preset"));
            Assert.IsFalse(storage.GetValue<string>("preset", out _));

            storage.SetValue("preset", "new");
            Assert.IsTrue(storage.Exists("preset"));
            Assert.IsTrue(storage.GetValue<string>("preset", out var value));
            Assert.AreEqual("new", value);
        }
        finally
        {
            release.Set();
            storage.Stop();
        }

        Assert.AreEqual("new", provider.Get<string>("preset"));
    }

    [TestMethod]
    public void FirstInvalidReadRemovesOnlyTheCorruptValueOnStop()
    {
        var provider = new TestFileProvider();
        provider.Set("broken", "invalid");
        provider.Set("good", 42);
        var storage = new FileConfigStorage(provider);
        try
        {
            Assert.IsTrue(storage.GetValue<int>("good", out var value));
            Assert.AreEqual(42, value);
            Assert.IsFalse(storage.GetValue<int>("broken", out _));
            Assert.IsFalse(storage.Exists("broken"));
        }
        finally
        {
            storage.Stop();
        }

        Assert.IsFalse(provider.Exists("broken"));
        Assert.AreEqual(42, provider.Get<int>("good"));
    }

    [TestMethod]
    public async Task StopRespectsTimeoutWhileProviderIsApplyingWrite()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var provider = new TestFileProvider
        {
            OnSet = () =>
            {
                started.SetResult();
                release.Wait(TimeSpan.FromSeconds(30));
            },
            OnSync = synced.SetResult
        };
        var storage = new FileConfigStorage(provider, TimeSpan.Zero);
        try
        {
            storage.SetValue("preset", "new");
            await started.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await Task.Run(storage.Stop).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.IsFalse(synced.Task.IsCompleted);
        }
        finally
        {
            release.Set();
            storage.Stop();
            await synced.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.AreEqual("new", provider.Get<string>("preset"));
    }

    [TestMethod]
    public void Stop_ShouldPersistQueuedWrite()
    {
        var provider = new TestFileProvider();
        var storage = new FileConfigStorage(provider);

        storage.SetValue("JvmArgs", "-Xmx2G");
        storage.Stop();

        Assert.AreEqual("-Xmx2G", provider.Get<string>("JvmArgs"));
    }

    [TestMethod]
    public void EncryptedStorage_InvalidValues_ResetEachEncryptedKey()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_ConfigRecovery_{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "config.v1.json");
        Directory.CreateDirectory(directory);
        FileConfigStorage? source = null;
        try
        {
            var initial = new FileConfigStorage(new JsonFileProvider(path));
            initial.SetValue("PublicSetting", "keep");
            initial.SetValue("SecretA", "not-encrypted-a");
            initial.SetValue("SecretB", "not-encrypted-b");
            initial.Stop();

            source = new FileConfigStorage(new JsonFileProvider(path));
            source.SetValue("PendingPublicSetting", "pending");
            var encrypted = new EncryptedFileConfigStorage(
                source,
                ["SecretA", "SecretB"]);
            Assert.IsFalse(encrypted.GetValue<string>("SecretA", out _));
            Assert.IsFalse(encrypted.GetValue<string>("SecretB", out _));
            Assert.AreEqual("keep", source.File.Get<string>("PublicSetting"));
            Assert.IsFalse(source.File.Exists("SecretA"));
            Assert.IsFalse(source.File.Exists("SecretB"));

            var backups = Directory.GetFiles(
                directory,
                "config.v1.json.decrypt-failed-*");
            Assert.HasCount(2, backups);
            var backupContent = string.Concat(Array.ConvertAll(backups, File.ReadAllText));
            Assert.Contains("PublicSetting", backupContent);
            Assert.Contains("not-encrypted-a", backupContent);
            Assert.Contains("not-encrypted-b", backupContent);
            source.Stop();

            var reopened = new JsonFileProvider(path);
            Assert.AreEqual("keep", reopened.Get<string>("PublicSetting"));
            Assert.AreEqual("pending", reopened.Get<string>("PendingPublicSetting"));
            Assert.IsFalse(reopened.Exists("SecretA"));
            Assert.IsFalse(reopened.Exists("SecretB"));
        }
        finally
        {
            source?.Stop();
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [DoNotParallelize] // 复用进程级静态的 EncryptHelper 密钥缓存
    public void EncryptedStorage_InvalidFormat_OnlyResetsCurrentKey()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_ConfigFormat_{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "config.v1.json");
        Directory.CreateDirectory(directory);
        FileConfigStorage? source = null;
        EncryptHelper.OverrideKeyFile(Path.Combine(directory, "UserKey.bin"));
        EncryptHelper.ResetKeyCache();
        try
        {
            var initial = new JsonFileProvider(path);
            initial.Set("PublicSetting", "keep");
            initial.Set("SecretA", EncryptHelper.SecretEncrypt("not-json"));
            initial.Set("SecretB", EncryptHelper.SecretEncrypt("ok-b"));
            initial.Sync();

            source = new FileConfigStorage(new JsonFileProvider(path));
            var encrypted = new EncryptedFileConfigStorage(
                source,
                ["SecretA", "SecretB"]);

            Assert.IsFalse(encrypted.GetValue<TestPayload>("SecretA", out _));
            Assert.IsTrue(encrypted.GetValue<string>("SecretB", out var secretB));
            Assert.AreEqual("ok-b", secretB);
            Assert.IsFalse(source.File.Exists("SecretA"));
            Assert.IsTrue(source.File.Exists("SecretB"));
            Assert.HasCount(
                1,
                Directory.GetFiles(directory, "config.v1.json.decrypt-failed-*"));

            // 同一个键再次失败不应重复备份
            Assert.IsFalse(encrypted.GetValue<TestPayload>("SecretA", out _));
            Assert.HasCount(
                1,
                Directory.GetFiles(directory, "config.v1.json.decrypt-failed-*"));
        }
        finally
        {
            source?.Stop();
            EncryptHelper.ResetKeyCache();
            EncryptHelper.OverrideKeyFile(null);
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [DoNotParallelize] // 复用进程级静态的 EncryptHelper 密钥缓存
    public void EncryptedStorage_MalformedCiphertext_OnlyResetsCurrentKey()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_ConfigCipher_{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "config.v1.json");
        Directory.CreateDirectory(directory);
        FileConfigStorage? source = null;
        EncryptHelper.OverrideKeyFile(Path.Combine(directory, "UserKey.bin"));
        EncryptHelper.ResetKeyCache();
        try
        {
            // 带合法 magic 但长度不足的截断信封
            var truncated = Convert.ToBase64String(
                [0x45, 0x4E, 0x43, 0x21, 0, 0, 0, 0, 0, 0, 0, 100]);
            var initial = new JsonFileProvider(path);
            initial.Set("SecretA", "not-base64!!!");
            initial.Set("SecretB", truncated);
            initial.Set("SecretC", EncryptHelper.SecretEncrypt("ok-c"));
            initial.Sync();

            source = new FileConfigStorage(new JsonFileProvider(path));
            var encrypted = new EncryptedFileConfigStorage(
                source,
                ["SecretA", "SecretB", "SecretC"]);

            Assert.IsFalse(encrypted.GetValue<string>("SecretA", out _));
            Assert.IsFalse(encrypted.GetValue<string>("SecretB", out _));
            Assert.IsTrue(encrypted.GetValue<string>("SecretC", out var secretC));
            Assert.AreEqual("ok-c", secretC);
            Assert.IsFalse(source.File.Exists("SecretA"));
            Assert.IsFalse(source.File.Exists("SecretB"));
            Assert.IsTrue(source.File.Exists("SecretC"));
        }
        finally
        {
            source?.Stop();
            EncryptHelper.ResetKeyCache();
            EncryptHelper.OverrideKeyFile(null);
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [DoNotParallelize] // 复用进程级静态的 EncryptHelper 密钥缓存
    public void EncryptedStorage_TransientKeyAccess_DoesNotReset()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_ConfigTransient_{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "config.v1.json");
        Directory.CreateDirectory(directory);
        FileConfigStorage? source = null;
        FileStream? keyLock = null;
        EncryptHelper.OverrideKeyFile(Path.Combine(directory, "UserKey.bin"));
        EncryptHelper.ResetKeyCache();
        try
        {
            var initial = new JsonFileProvider(path);
            initial.Set("SecretA", EncryptHelper.SecretEncrypt("secret-a"));
            initial.Sync();

            source = new FileConfigStorage(new JsonFileProvider(path));
            var encrypted = new EncryptedFileConfigStorage(source, ["SecretA"]);

            keyLock = new FileStream(
                EncryptHelper.KeyFilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.None);
            EncryptHelper.ResetKeyCache(); // 强制重新读取被占用的密钥文件

            Assert.IsFalse(encrypted.GetValue<string>("SecretA", out _));
            Assert.IsTrue(source.File.Exists("SecretA"), "临时占用不应删除加密配置");
            Assert.HasCount(
                0,
                Directory.GetFiles(directory, "config.v1.json.decrypt-failed-*"));
        }
        finally
        {
            keyLock?.Dispose();
            source?.Stop();
            EncryptHelper.ResetKeyCache();
            EncryptHelper.OverrideKeyFile(null);
            Directory.Delete(directory, true);
        }
    }

    private sealed class TestPayload
    {
        public int Value { get; set; }
    }

    private sealed class TestFileProvider : IKeyValueFileProvider
    {
        private readonly Dictionary<string, object?> _values = [];

        public string FilePath => "test://config";

        public T Get<T>(string key) => (T)_values[key]!;

        public Action? OnSet { get; init; }

        public void Set<T>(string key, T value)
        {
            OnSet?.Invoke();
            _values[key] = value;
        }

        public bool Exists(string key) => _values.ContainsKey(key);

        public void Remove(string key) => _values.Remove(key);

        public Action? OnSync { get; init; }

        public void Sync()
        {
            OnSync?.Invoke();
        }
    }
}
