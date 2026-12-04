using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Configuration.Storage;

namespace PCL.Core.Test.App.Configuration.Storage;

[TestClass]
public class FileConfigStorageTest
{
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
    public void EncryptedStorage_InvalidValue_OnlyResetsEncryptedKeys()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_ConfigRecovery_{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "config.v1.json");
        Directory.CreateDirectory(directory);
        try
        {
            var initial = new FileConfigStorage(new JsonFileProvider(path));
            initial.SetValue("PublicSetting", "keep");
            initial.SetValue("SecretA", "not-encrypted-a");
            initial.SetValue("SecretB", "not-encrypted-b");
            initial.Stop();

            var source = new FileConfigStorage(new JsonFileProvider(path));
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
            Assert.HasCount(1, backups);
            var backup = File.ReadAllText(backups[0]);
            Assert.Contains("PublicSetting", backup);
            Assert.Contains("not-encrypted-a", backup);
            Assert.Contains("not-encrypted-b", backup);
            source.Stop();

            var reopened = new JsonFileProvider(path);
            Assert.AreEqual("keep", reopened.Get<string>("PublicSetting"));
            Assert.AreEqual("pending", reopened.Get<string>("PendingPublicSetting"));
            Assert.IsFalse(reopened.Exists("SecretA"));
            Assert.IsFalse(reopened.Exists("SecretB"));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private sealed class TestFileProvider : IKeyValueFileProvider
    {
        private readonly Dictionary<string, object?> _values = [];

        public string FilePath => "test://config";

        public T Get<T>(string key) => (T)_values[key]!;

        public void Set<T>(string key, T value) => _values[key] = value;

        public bool Exists(string key) => _values.ContainsKey(key);

        public void Remove(string key) => _values.Remove(key);

        public void Sync()
        {
        }
    }
}