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
/// 首次确定的标识来源会持久化，避免来源可用性变化导致选择漂移。
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class UnixKeyProtector : IKeyProtector, IKeyProtectorMigration
{
    private const int KeySize = 32;
    private const string FallbackMachineIdFileName = "machine-id";
    private const string MachineIdSourceFileName = "machine-id.source";

    private enum MachineIdSource
    {
        Uuid,
        MachineIdFile,
        Fallback
    }

    private static readonly byte[] _HkdfInfo = [.. "PCL CE UserKey v3"u8];

    private static readonly string[] _MachineIdFiles =
        ["/etc/machine-id", "/var/lib/dbus/machine-id"];

    private readonly Lock _cacheGate = new();

    private string? _cachedPreferredMachineId;

    private byte[]? _cachedDerivedKey;

    private string? _cachedIoPlatformUuid;

    private bool _pinnedSourceUnavailable;
    private bool _machineIdReadFailed;

    private readonly byte[] _entropy;

    private readonly string? _preferredMachineIdOverride;

    private readonly string? _legacyMachineIdOverride;

    private readonly string? _machineIdSourceFileOverride;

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
        string? machineIdSourceFile)
    {
        _entropy = entropy;
        _preferredMachineIdOverride = preferredMachineId;
        _legacyMachineIdOverride = legacyMachineId;
        _machineIdSourceFileOverride = machineIdSourceFile;
    }

    public uint Version => 3;

    public string Description => "AES-GCM";

    public bool RequiresMigration => Volatile.Read(ref _requiresMigration) != 0;

    public bool TryProtect(byte[] rawKey, out byte[] storeData)
    {
        try
        {
            var key = _GetDerivedKey();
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
        catch (Exception ex) when (ex is not IOException)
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

        CryptographicException? preferredError = null;
        var preferred = string.Empty;
        if (_TryGetPreferred(out preferred, out var preferredKey))
        {
            try
            {
                return AesGcmProvider.Instance.Decrypt(data, preferredKey);
            }
            catch (CryptographicException ex)
            {
                preferredError = ex;
            }
        }

        _machineIdReadFailed = false;
        foreach (var machineId in _EnumerateMachineIds(preferred))
        {
            var key = _DeriveKey(machineId);
            try
            {
                var rawKey = AesGcmProvider.Instance.Decrypt(data, key);
                Volatile.Write(ref _requiresMigration, 1);
                return rawKey;
            }
            catch (CryptographicException)
            {
                // Try the next identifier.
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }

        if (_pinnedSourceUnavailable || _machineIdReadFailed)
            throw new IOException("机器标识来源暂时不可用，无法解密用户密钥");
        throw preferredError ?? new CryptographicException("无法使用任何已知机器标识解密用户密钥");
    }

    private bool _TryGetPreferred(out string machineId, out byte[] key)
    {
        lock (_cacheGate)
        {
            try
            {
                machineId = _cachedPreferredMachineId ??= _ResolvePreferredMachineId();
                key = _cachedDerivedKey ??= _DeriveKey(machineId);
                return true;
            }
            catch (IOException)
            {
                machineId = string.Empty;
                key = [];
                return false;
            }
        }
    }

    private byte[] _GetDerivedKey()
    {
        lock (_cacheGate)
        {
            if (_cachedDerivedKey is not null) return _cachedDerivedKey;
            var machineId = _cachedPreferredMachineId ??= _ResolvePreferredMachineId();
            return _cachedDerivedKey = _DeriveKey(machineId);
        }
    }

    private string? _GetIoPlatformUuid()
    {
        if (_cachedIoPlatformUuid is not null) return _cachedIoPlatformUuid;
        if (!MacOsMachineId.TryGetIoPlatformUuid(out var uuid)
            || string.IsNullOrEmpty(uuid))
            return null;
        return _cachedIoPlatformUuid = uuid;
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

        var path = _GetMachineIdSourceFilePath();
        var source = default(MachineIdSource);
        string? machineIdFile = null;
        var sourceText = string.Empty;
        var marker = path is null
            ? MachineIdFileReadResult.Missing
            : _ReadMachineId(path, out sourceText);
        if (marker == MachineIdFileReadResult.Error)
        {
            // 读不到标记时不能当作「没有标记」，否则会静默切换到其它标识。
            _pinnedSourceUnavailable = true;
            throw new IOException($"无法读取机器标识来源标记：{path}");
        }

        if (marker == MachineIdFileReadResult.Read)
        {
            if (!_TryParseSource(sourceText, out source, out machineIdFile))
            {
                _pinnedSourceUnavailable = true;
                throw new IOException($"机器标识来源标记无效：{sourceText}");
            }

            if (TryResolveMachineIdSource(source, machineIdFile, out var machineId))
            {
                _pinnedSourceUnavailable = false;
                return machineId;
            }

            // 已固定的来源暂时不可用时保留标记并抛可重试异常，绝不静默改用其它标识。
            _pinnedSourceUnavailable = true;
            throw new IOException($"已固定的机器标识来源暂时不可用：{sourceText}");
        }

        var (resolved, resolvedSource) = _ResolveLiveMachineId();
        if (path is not null)
            ReadOrPersistMachineIdSource(path, resolvedSource);
        return resolved;
    }

    private (string MachineId, string Source) _ResolveLiveMachineId()
    {
        if (_GetIoPlatformUuid() is { Length: > 0 } uuid)
            return (uuid, _FormatSource(MachineIdSource.Uuid, null));

        foreach (var file in _MachineIdFiles)
            try
            {
                var machineId = File.ReadAllText(file).Trim();
                if (machineId.Length > 0)
                    return (machineId, _FormatSource(MachineIdSource.MachineIdFile, file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Continue to the next identifier source.
            }

        return (_GetOrCreateFallbackMachineId(), _FormatSource(MachineIdSource.Fallback, null));
    }

    private bool TryResolveMachineIdSource(
        MachineIdSource source,
        string? machineIdFile,
        out string machineId)
    {
        machineId = string.Empty;
        switch (source)
        {
            case MachineIdSource.Uuid:
                if (_GetIoPlatformUuid() is not { Length: > 0 } uuid) return false;
                machineId = uuid;
                return true;
            case MachineIdSource.MachineIdFile:
                if (machineIdFile is null) return false;
                try
                {
                    var candidate = File.ReadAllText(machineIdFile).Trim();
                    if (candidate.Length == 0) return false;
                    machineId = candidate;
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            case MachineIdSource.Fallback:
                var path = _GetFallbackMachineIdFilePath();
                if (path is not null && TryReadMachineId(path, out machineId)) return true;
                try
                {
                    machineId = _GetOrCreateFallbackMachineId();
                    return true;
                }
                catch (Exception ex) when (
                    ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    return false;
                }
            default:
                return false;
        }
    }

    private static bool _TryParseSource(
        string text,
        out MachineIdSource source,
        out string? machineIdFile)
    {
        source = default;
        machineIdFile = null;
        var separator = text.IndexOf(':');
        var kind = separator < 0 ? text : text[..separator];
        if (!Enum.TryParse(kind, ignoreCase: true, out source) || !Enum.IsDefined(source))
            return false;
        if (source != MachineIdSource.MachineIdFile) return true;

        // 旧格式没有路径，固定到首选文件。
        machineIdFile = separator < 0 ? _MachineIdFiles[0] : text[(separator + 1)..];
        return Array.IndexOf(_MachineIdFiles, machineIdFile!) >= 0;
    }

    private static string _FormatSource(MachineIdSource source, string? machineIdFile)
    {
        return source == MachineIdSource.MachineIdFile
            ? $"{source}:{machineIdFile}"
            : source.ToString();
    }

    /// <summary>按优先级惰性枚举所有可用于解密的机器标识，已去重。</summary>
    private IEnumerable<string> _EnumerateMachineIds(string? preferred)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(preferred) && seen.Add(preferred)) yield return preferred;

        if (!string.IsNullOrWhiteSpace(_legacyMachineIdOverride)
            && seen.Add(_legacyMachineIdOverride))
            yield return _legacyMachineIdOverride;

        if (_GetIoPlatformUuid() is { Length: > 0 } uuid && seen.Add(uuid))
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
                // 文件不存在只是没有此候选，不算临时故障。
                if (ex is not FileNotFoundException and not DirectoryNotFoundException)
                    _machineIdReadFailed = true;
                // Continue to the next identifier source.
            }

            if (!string.IsNullOrEmpty(machineId) && seen.Add(machineId))
                yield return machineId;
        }

        var fallbackPath = _GetFallbackMachineIdFilePath();
        if (fallbackPath is not null)
        {
            var fallbackRead = _ReadMachineId(fallbackPath, out var fallback);
            if (fallbackRead == MachineIdFileReadResult.Error)
                _machineIdReadFailed = true;
            else if (fallbackRead == MachineIdFileReadResult.Read && seen.Add(fallback))
                yield return fallback;
        }
    }

    private string? _GetMachineIdSourceFilePath()
    {
        if (!string.IsNullOrEmpty(_machineIdSourceFileOverride))
            return _machineIdSourceFileOverride;
        return string.IsNullOrEmpty(Paths.SharedData)
            ? null
            : Path.Combine(Paths.SharedData, MachineIdSourceFileName);
    }

    private static string? _GetFallbackMachineIdFilePath()
    {
        return string.IsNullOrEmpty(Paths.SharedData)
            ? null
            : Path.Combine(Paths.SharedData, FallbackMachineIdFileName);
    }

    private enum MachineIdFileReadResult
    {
        Missing,
        Read,
        Error
    }

    private static MachineIdFileReadResult _ReadMachineId(string path, out string machineId)
    {
        machineId = string.Empty;
        try
        {
            if (!File.Exists(path)) return MachineIdFileReadResult.Missing;
            var candidate = File.ReadAllText(path).Trim();
            if (candidate.Length == 0) return MachineIdFileReadResult.Missing;
            machineId = candidate;
            return MachineIdFileReadResult.Read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex is FileNotFoundException or DirectoryNotFoundException
                ? MachineIdFileReadResult.Missing
                : MachineIdFileReadResult.Error;
        }
    }

    private static bool TryReadMachineId(string path, out string machineId)
    {
        return _ReadMachineId(path, out machineId) == MachineIdFileReadResult.Read;
    }

    /// <summary>仅在文件不存在时写入；并发创建时保留已有内容。</summary>
    private static bool TryPersistMachineId(string path, string machineId)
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

    internal static bool TryReadMachineIdSource(string path, out string source)
    {
        source = string.Empty;
        if (!TryReadMachineId(path, out var text)) return false;
        if (!_TryParseSource(text, out var parsed, out var machineIdFile)) return false;
        source = _FormatSource(parsed, machineIdFile);
        return true;
    }

    /// <summary>读取已有来源标记；不存在时写入候选值。并发创建时返回已存在的值。</summary>
    internal static string ReadOrPersistMachineIdSource(string path, string candidate)
    {
        if (TryReadMachineIdSource(path, out var existing)) return existing;
        if (TryPersistMachineId(path, candidate)) return candidate;
        return TryReadMachineIdSource(path, out existing) ? existing : candidate;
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
