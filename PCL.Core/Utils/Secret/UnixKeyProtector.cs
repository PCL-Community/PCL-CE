using System;
using System.Collections.Generic;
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
/// 首次确定的首选标识会持久化，避免来源可用性变化导致标识漂移。
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class UnixKeyProtector : IKeyProtector, IKeyProtectorMigration
{
    private const int KeySize = 32;
    private const string FallbackMachineIdFileName = "machine-id";
    private const string PreferredMachineIdFileName = "machine-id.preferred";

    private static readonly byte[] _HkdfInfo = [.. "PCL CE UserKey v3"u8];

    private static readonly string[] _MachineIdFiles =
        ["/etc/machine-id", "/var/lib/dbus/machine-id"];

    private readonly Lazy<byte[]> _derivedKey;

    private readonly Lazy<string> _preferredMachineId;

    private readonly Lazy<string?> _ioPlatformUuid = new(
        () => MacOsMachineId.TryGetIoPlatformUuid(out var uuid) ? uuid : null);

    private readonly byte[] _entropy;

    private readonly string? _preferredMachineIdOverride;

    private readonly string? _legacyMachineIdOverride;

    private readonly string? _preferredMachineIdFileOverride;

    private int _requiresMigration;

    public UnixKeyProtector(byte[] entropy)
        : this(entropy, null, null)
    {
    }

    internal UnixKeyProtector(
        byte[] entropy,
        string? preferredMachineId,
        string? legacyMachineId)
        : this(entropy, preferredMachineId, legacyMachineId, null)
    {
    }

    internal UnixKeyProtector(
        byte[] entropy,
        string? preferredMachineId,
        string? legacyMachineId,
        string? preferredMachineIdFile)
    {
        _entropy = entropy;
        _preferredMachineIdOverride = preferredMachineId;
        _legacyMachineIdOverride = legacyMachineId;
        _preferredMachineIdFileOverride = preferredMachineIdFile;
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

        var preferred = _preferredMachineId.Value;
        CryptographicException? preferredError = null;
        foreach (var machineId in _EnumerateMachineIds())
        {
            var isPreferred = string.Equals(machineId, preferred, StringComparison.Ordinal);
            var key = isPreferred ? _derivedKey.Value : _DeriveKey(machineId);
            try
            {
                var rawKey = AesGcmProvider.Instance.Decrypt(data, key);
                if (!isPreferred) Volatile.Write(ref _requiresMigration, 1);
                return rawKey;
            }
            catch (CryptographicException ex)
            {
                if (isPreferred) preferredError = ex;
            }
            finally
            {
                if (!isPreferred) CryptographicOperations.ZeroMemory(key);
            }
        }

        throw preferredError ?? new CryptographicException("无法使用任何已知机器标识解密用户密钥");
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

        var path = _GetPreferredMachineIdFilePath();
        if (path is not null && TryReadMachineId(path, out var persisted))
            return persisted;

        var resolved = _ResolveLiveMachineId();
        if (path is not null) TryPersistMachineId(path, resolved);
        return resolved;
    }

    private string _ResolveLiveMachineId()
    {
        if (_ioPlatformUuid.Value is { Length: > 0 } uuid)
            return uuid;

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

    /// <summary>按优先级惰性枚举所有可用于解密的机器标识，已去重。</summary>
    private IEnumerable<string> _EnumerateMachineIds()
    {
        var preferred = _preferredMachineId.Value;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (seen.Add(preferred)) yield return preferred;

        if (!string.IsNullOrWhiteSpace(_legacyMachineIdOverride)
            && seen.Add(_legacyMachineIdOverride))
            yield return _legacyMachineIdOverride;

        if (_ioPlatformUuid.Value is { Length: > 0 } uuid && seen.Add(uuid))
            yield return uuid;

        foreach (var file in _MachineIdFiles)
        {
            string? machineId = null;
            try
            {
                machineId = File.ReadAllText(file).Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Continue to the next identifier source.
            }

            if (!string.IsNullOrEmpty(machineId) && seen.Add(machineId))
                yield return machineId;
        }

        var fallbackPath = _GetFallbackMachineIdFilePath();
        if (fallbackPath is not null
            && TryReadMachineId(fallbackPath, out var fallback)
            && seen.Add(fallback))
            yield return fallback;
    }

    private string? _GetPreferredMachineIdFilePath()
    {
        if (!string.IsNullOrEmpty(_preferredMachineIdFileOverride))
            return _preferredMachineIdFileOverride;
        return string.IsNullOrEmpty(Paths.SharedData)
            ? null
            : Path.Combine(Paths.SharedData, PreferredMachineIdFileName);
    }

    private static string? _GetFallbackMachineIdFilePath()
    {
        return string.IsNullOrEmpty(Paths.SharedData)
            ? null
            : Path.Combine(Paths.SharedData, FallbackMachineIdFileName);
    }

    internal static bool TryReadMachineId(string path, out string machineId)
    {
        machineId = string.Empty;
        try
        {
            if (!File.Exists(path)) return false;
            var candidate = File.ReadAllText(path).Trim();
            if (candidate.Length == 0) return false;
            machineId = candidate;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>仅在文件不存在时写入；并发创建时保留已有内容。</summary>
    internal static bool TryPersistMachineId(string path, string machineId)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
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
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogWrapper.Warn(ex, "Encryption", $"无法持久化机器标识：{path}");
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
