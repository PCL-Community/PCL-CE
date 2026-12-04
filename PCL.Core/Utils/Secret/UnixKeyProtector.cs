using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using PCL.Core.App;
using PCL.Core.Logging;
using PCL.Core.Utils.Encryption;

namespace PCL.Core.Utils.Secret;

/// <summary>
/// 非 Windows 平台的密钥保护：以「机器标识 + 当前用户 + 应用常量」经 HKDF 派生 AES-GCM 密钥。
/// macOS 优先使用 IOPlatformUUID；其他系统读取 machine-id；最后使用应用数据目录下持久化的随机标识。
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class UnixKeyProtector : IKeyProtector, IKeyProtectorMigration
{
    private const int KeySize = 32;
    private const string FallbackMachineIdFileName = "machine-id";

    private static readonly byte[] _HkdfInfo = [.. "PCL CE UserKey v3"u8];

    private static readonly string[] _MachineIdFiles =
        ["/etc/machine-id", "/var/lib/dbus/machine-id"];

    private readonly Lazy<byte[]> _derivedKey;

    private readonly Lazy<string> _preferredMachineId;

    private readonly byte[] _entropy;

    private readonly string? _preferredMachineIdOverride;

    private readonly string? _legacyMachineIdOverride;

    private int _requiresMigration;

    public UnixKeyProtector(byte[] entropy)
        : this(entropy, null, null)
    {
    }

    internal UnixKeyProtector(
        byte[] entropy,
        string? preferredMachineId,
        string? legacyMachineId)
    {
        _entropy = entropy;
        _preferredMachineIdOverride = preferredMachineId;
        _legacyMachineIdOverride = legacyMachineId;
        _preferredMachineId = new Lazy<string>(_ResolvePreferredMachineId);
        _derivedKey = new Lazy<byte[]>(_DeriveKey);
    }

    public uint Version => 3;

    public string Description => "AES-GCM";

    public bool RequiresMigration => Volatile.Read(ref _requiresMigration) != 0;

    public bool TryProtect(byte[] rawKey, out byte[] storeData)
    {
        try
        {
            var key = _derivedKey.Value;
            var blob = AesGcmProvider.Instance.Encrypt(rawKey, key);
            var roundTrip = AesGcmProvider.Instance.Decrypt(blob, key);
            storeData = EncryptHelper.EncryptionData.ToBytes(
                new EncryptHelper.EncryptionData
                {
                    Version = Version,
                    Data = blob
                });
            var success = rawKey.AsSpan().SequenceEqual(roundTrip);
            if (success) Volatile.Write(ref _requiresMigration, 0);
            return success;
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Encryption", "AES-GCM 自检失败，本机可能无法保存用户密钥");
            storeData = [];
            return false;
        }
    }

    public byte[] Unprotect(uint version, byte[] data)
    {
        if (version != 3)
            return version switch
            {
                1 or 2 => throw new NotSupportedException(
                    $"密钥由 Windows DPAPI 保护（version {version}），当前平台无法解密"),
                _ => throw new NotSupportedException($"Unsupported key version: {version}")
            };

        try
        {
            return AesGcmProvider.Instance.Decrypt(data, _derivedKey.Value);
        }
        catch (CryptographicException) when (_TryGetLegacyMachineId(out var legacyMachineId))
        {
            var legacyKey = _DeriveKey(legacyMachineId);
            byte[] rawKey;
            try
            {
                rawKey = AesGcmProvider.Instance.Decrypt(data, legacyKey);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(legacyKey);
            }

            Volatile.Write(ref _requiresMigration, 1);
            return rawKey;
        }
    }

    private byte[] _DeriveKey()
    {
        return _DeriveKey(_preferredMachineId.Value);
    }

    private byte[] _DeriveKey(string machineId)
    {
        var ikm = Encoding.UTF8.GetBytes($"{machineId}\n{Environment.UserName}");
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeySize, _entropy, _HkdfInfo);
    }

    private string _ResolvePreferredMachineId()
    {
        if (!string.IsNullOrWhiteSpace(_preferredMachineIdOverride))
            return _preferredMachineIdOverride;

        if (MacOsMachineId.TryGetIoPlatformUuid(out var platformUuid))
            return platformUuid!;

        foreach (var file in _MachineIdFiles)
            try
            {
                var machineId = File.ReadAllText(file).Trim();
                if (machineId.Length > 0) return machineId;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Continue to the next identifier source.
            }

        return _GetOrCreateFallbackMachineId();
    }

    private bool _TryGetLegacyMachineId(out string machineId)
    {
        if (!string.IsNullOrWhiteSpace(_legacyMachineIdOverride))
        {
            machineId = _legacyMachineIdOverride;
            return !string.Equals(machineId, _preferredMachineId.Value, StringComparison.Ordinal);
        }

        machineId = string.Empty;
        var dir = Paths.SharedData;
        if (string.IsNullOrEmpty(dir)) return false;
        var path = Path.Combine(dir, FallbackMachineIdFileName);
        try
        {
            if (!File.Exists(path)) return false;
            var candidate = File.ReadAllText(path).Trim();
            if (candidate.Length == 0
                || string.Equals(candidate, _preferredMachineId.Value, StringComparison.Ordinal))
                return false;
            machineId = candidate;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string _GetOrCreateFallbackMachineId()
    {
        var dir = Paths.SharedData;
        if (string.IsNullOrEmpty(dir))
            throw new NotSupportedException("无法确定机器标识的持久化目录");
        var path = Path.Combine(dir, FallbackMachineIdFileName);

        try
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.Length > 0) return existing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 尚未创建，走下面的创建流程
        }

        Directory.CreateDirectory(dir);
        var machineId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        try
        {
            using var fs = new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                });
            fs.Write(Encoding.UTF8.GetBytes(machineId));
        }
        catch (IOException)
        {
            var existing = File.ReadAllText(path).Trim();
            if (existing.Length > 0) return existing;
            throw;
        }

        return machineId;
    }
}