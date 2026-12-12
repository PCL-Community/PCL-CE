using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Utils.Secret;

namespace PCL.Core.Test.Utils.Secret;

[TestClass]
[DoNotParallelize] // EncryptHelper 的缓存是进程级静态
public class EncryptHelperKeyTest
{
    private static readonly byte[] Entropy = [.. "PCL CE Encryption Key"u8];
    private string _tempDir = null!;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_KeyTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        EncryptHelper.OverrideKeyFile(Path.Combine(_tempDir, "UserKey.bin"));
        EncryptHelper.ResetKeyCache();
    }

    [TestCleanup]
    public void Cleanup()
    {
        EncryptHelper.ResetKeyCache();
        EncryptHelper.OverrideKeyFile(null);
        try
        {
            Directory.Delete(_tempDir, true);
        }
        catch
        {
            /* ignore */
        }
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows)]
    [SupportedOSPlatform("windows")]
    public void Version1KeyIsMigratedToCng()
    {
        var rawKey = RandomKey();
        Write(1, ProtectedData.Protect(rawKey, Entropy, DataProtectionScope.CurrentUser));

        Assert.AreSequenceEqual(rawKey, EncryptHelper.EncryptionKey);
        Assert.AreEqual(2u, ReadVersion(), "v1 密钥应被就地迁移为 v2");
        Assert.IsEmpty(BrokenFiles());

        EncryptHelper.ResetKeyCache(); // 迁移后的文件必须能重新读回同一把密钥
        Assert.AreSequenceEqual(rawKey, EncryptHelper.EncryptionKey);
    }

    [TestMethod]
    [DataRow(1u, 0)] // 结构合法但内容损坏 / 版本未知，都应重建
    [DataRow(1u, 4)]
    [DataRow(2u, 32)] // Windows DPAPI 密钥在非 Windows 上同样不可用
    [DataRow(7u, 4)]
    public void UnusableKeyFileIsQuarantinedAndRebuilt(uint version, int payloadLength)
    {
        var payload = new byte[payloadLength];
        Random.Shared.NextBytes(payload);
        Write(version, payload);

        Assert.HasCount(32, EncryptHelper.EncryptionKey);
        Assert.HasCount(1, BrokenFiles(), "坏文件应被改名留存");
        Assert.AreEqual(
            OperatingSystem.IsWindows() ? 2u : 3u,
            ReadVersion(),
            "应生成当前平台版本的新密钥");
    }

    [TestMethod]
    public void CreatedKeyIsReloadedFromDisk()
    {
        var key = EncryptHelper.EncryptionKey;
        Assert.HasCount(32, key);
        Assert.AreEqual(OperatingSystem.IsWindows() ? 2u : 3u, ReadVersion());

        EncryptHelper.ResetKeyCache(); // 落盘的密钥必须能重新读回同一把
        Assert.AreSequenceEqual(key, EncryptHelper.EncryptionKey);
        Assert.IsEmpty(BrokenFiles());
    }

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public void UnixKeyProtector_MigratesLegacyMachineId()
    {
        if (OperatingSystem.IsWindows()) return;
        var rawKey = RandomKey();
        var legacy = new UnixKeyProtector(Entropy, "legacy-machine-id", null);
        Assert.IsTrue(legacy.TryProtect(rawKey, out var protectedKey));
        var data = EncryptHelper.EncryptionData.FromBytes(protectedKey);

        var current = new UnixKeyProtector(
            Entropy,
            "platform-uuid",
            "legacy-machine-id");
        Assert.AreSequenceEqual(rawKey, current.Unprotect(data.Version, data.Data));
        Assert.IsTrue(current.RequiresMigration);

        Assert.IsTrue(current.TryProtect(rawKey, out var migrated));
        Assert.IsFalse(current.RequiresMigration);
        var migratedData = EncryptHelper.EncryptionData.FromBytes(migrated);
        Assert.AreSequenceEqual(
            rawKey,
            current.Unprotect(migratedData.Version, migratedData.Data));
    }

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public void MacOsPlatformUuid_IsAvailable()
    {
        Assert.IsTrue(MacOsMachineId.TryGetIoPlatformUuid(out var uuid));
        Assert.IsFalse(string.IsNullOrWhiteSpace(uuid));
        Assert.IsTrue(MacOsMachineId.TryGetIoPlatformUuid(out var again));
        Assert.AreEqual(uuid, again);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.OSX)]
    public void UnixKeyProtector_TriesAllMachineIds()
    {
        if (OperatingSystem.IsWindows()) return;
        var rawKey = RandomKey();
        var original = new UnixKeyProtector(Entropy, "platform-uuid", null);
        Assert.IsTrue(original.TryProtect(rawKey, out var protectedKey));
        var data = EncryptHelper.EncryptionData.FromBytes(protectedKey);

        var current = new UnixKeyProtector(
            Entropy,
            "legacy-machine-id",
            "platform-uuid");
        Assert.AreSequenceEqual(rawKey, current.Unprotect(data.Version, data.Data));
        Assert.IsTrue(current.RequiresMigration);
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Linux)]
    public void UnixKeyProtector_PinnedSourceUnavailable_ThrowsRetryable()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_Pinned_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourceFile = Path.Combine(directory, "machine-id.source");
        File.WriteAllText(sourceFile, "Uuid"); // Linux 上不存在 IOPlatformUUID
        try
        {
            var protector = new UnixKeyProtector(
                Entropy,
                null,
                null,
                sourceFile);
            {
                Exception? error = null;
                try
                {
                    protector.Unprotect(3, new byte[32]);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                Assert.IsInstanceOfType<IOException>(error);
            }
            Assert.AreEqual("Uuid", File.ReadAllText(sourceFile), "固定来源不应被覆盖");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void UnixKeyProtector_PinnedMachineIdFileUnavailable_ThrowsRetryable()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_PinnedFile_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourceFile = Path.Combine(directory, "machine-id.source");
        const string marker = "MachineIdFile:/nonexistent/machine-id";
        File.WriteAllText(sourceFile, marker);
        try
        {
            var protector = new UnixKeyProtector(Entropy, null, null, sourceFile);
            {
                Exception? error = null;
                try
                {
                    protector.Unprotect(3, new byte[32]);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                Assert.IsInstanceOfType<IOException>(error);
            }
            Assert.AreEqual(marker, File.ReadAllText(sourceFile), "固定来源不应被覆盖");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void MachineIdSource_CanonicalizesMachineIdFile()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_MachineIdFile_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "machine-id.source");
        try
        {
            File.WriteAllText(path, "MachineIdFile:/etc/machine-id");
            Assert.IsTrue(UnixKeyProtector.TryReadMachineIdSource(path, out var read));
            Assert.AreEqual("MachineIdFile:/etc/machine-id", read);

            File.WriteAllText(path, "MachineIdFile");
            Assert.IsTrue(UnixKeyProtector.TryReadMachineIdSource(path, out read));
            Assert.AreEqual("MachineIdFile:/etc/machine-id", read, "旧格式应固定到首选文件");

            File.WriteAllText(path, "MachineIdFile:/tmp/not-a-machine-id");
            Assert.IsFalse(
                UnixKeyProtector.TryReadMachineIdSource(path, out _),
                "白名单外的路径应被拒绝");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void UnixKeyProtector_UnreadableSourceMarker_ThrowsRetryable()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_Marker_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var sourceFile = Path.Combine(directory, "machine-id.source");
        try
        {
            File.WriteAllText(sourceFile, "Fallback");
            using (new FileStream(
                       sourceFile,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.None))
            {
                var protector = new UnixKeyProtector(Entropy, null, null, sourceFile);
                {
                    Exception? error = null;
                    try
                    {
                        protector.Unprotect(3, new byte[32]);
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    Assert.IsInstanceOfType<IOException>(error);
                }
            }

            Assert.AreEqual("Fallback", File.ReadAllText(sourceFile), "标记不应被覆盖");

            File.WriteAllText(sourceFile, "garbage");
            var invalid = new UnixKeyProtector(Entropy, null, null, sourceFile);
            {
                Exception? error = null;
                try
                {
                    invalid.Unprotect(3, new byte[32]);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                Assert.IsInstanceOfType<IOException>(error);
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void MachineIdSource_IsPersistedOnce()
    {
        if (OperatingSystem.IsWindows()) return;
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"PCLCE_MachineId_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "machine-id.source");
        try
        {
            Assert.IsFalse(UnixKeyProtector.TryReadMachineIdSource(path, out _));
            Assert.AreEqual(
                "Uuid",
                UnixKeyProtector.ReadOrPersistMachineIdSource(path, "Uuid"));
            Assert.IsTrue(UnixKeyProtector.TryReadMachineIdSource(path, out var read));
            Assert.AreEqual("Uuid", read);

            Assert.AreEqual(
                "Uuid",
                UnixKeyProtector.ReadOrPersistMachineIdSource(path, "Fallback"));
            Assert.IsTrue(UnixKeyProtector.TryReadMachineIdSource(path, out read));
            Assert.AreEqual("Uuid", read, "并发创建不应覆盖已有来源");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [TestMethod]
    public void LockedKeyFileIsNotRotated()
    {
        Write(1, new byte[64]);
        using (new FileStream(
                   EncryptHelper.KeyFilePath,
                   FileMode.Open,
                   FileAccess.Read,
                   FileShare.None))
        {
            // 瞬时占用是 IOException，必须原样抛出而不是轮换
            Assert.ThrowsExactly<IOException>(() => EncryptHelper.EncryptionKey);
        }

        Assert.IsTrue(File.Exists(EncryptHelper.KeyFilePath), "瞬时占用不应导致密钥被换掉");
        Assert.IsEmpty(BrokenFiles());
    }

    private static byte[] RandomKey()
    {
        var key = new byte[32];
        RandomNumberGenerator.Fill(key);
        return key;
    }

    private static void Write(uint version, byte[] protectedKey) => File.WriteAllBytes(
        EncryptHelper.KeyFilePath,
        EncryptHelper.EncryptionData.ToBytes(
            new EncryptHelper.EncryptionData
            {
                Version = version,
                Data = protectedKey
            }));

    private static uint ReadVersion()
    {
        return EncryptHelper.EncryptionData
            .FromBytes(File.ReadAllBytes(EncryptHelper.KeyFilePath))
            .Version;
    }

    private string[] BrokenFiles()
    {
        return Directory.GetFiles(_tempDir, "UserKey.bin.broken-*");
    }
}