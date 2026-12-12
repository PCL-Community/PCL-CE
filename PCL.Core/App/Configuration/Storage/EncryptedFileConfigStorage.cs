using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using PCL.Core.Logging;
using PCL.Core.Utils.Secret;
using PCL.Core.Utils;

namespace PCL.Core.App.Configuration.Storage;

public class EncryptedFileConfigStorage : ConfigStorage
{
    private readonly HashSet<string> _encryptedKeys;
    private readonly ConcurrentDictionary<string, byte> _valueRecoveryAttempted =
        new(StringComparer.Ordinal);
    private int _keyRecoveryAttempted;

    public EncryptedFileConfigStorage(ConfigStorage source)
        : this(source, [])
    {
    }

    internal EncryptedFileConfigStorage(
        ConfigStorage source,
        IEnumerable<string> encryptedKeys)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(encryptedKeys);
        Source = source;
        _encryptedKeys = new HashSet<string>(encryptedKeys, StringComparer.Ordinal);
    }

    public ConfigStorage Source { get; }

    private static readonly JsonSerializerOptions _SerializerOptions = new(JsonCompat.SerializerOptions)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowOutOfOrderMetadataProperties = true,
    };

    protected override bool OnAccess<TKey, TValue>(StorageAction action, ref TKey key,
        [NotNullWhen(true)] ref TValue value, object? argument)
    {
        switch (action)
        {
            case StorageAction.Set:
            {
                try
                {
                    // 序列化
                    var type = typeof(TValue);
                    string strValue;
                    if (type == typeof(string)) strValue = value?.ToString() ?? string.Empty;
                    else strValue = JsonSerializer.Serialize(value, _SerializerOptions);
                    // 加密
                    strValue = EncryptHelper.SecretEncrypt(strValue);
                    return Source.Access(StorageAction.Set, ref key, ref strValue, argument);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LogWrapper.Warn(ex, "Config", $"加密配置暂时无法写入，将稍后重试：{key}");
                    return false;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    LogWrapper.Error(ex, "Config", $"加密配置写入失败：{key}");
                    return false;
                }
            }
            case StorageAction.Get:
            {
                // 获取加密值
                string? raw = null;
                var hasOutput = Source.Access(StorageAction.Get, ref key, ref raw, argument);
                if (!hasOutput) return false;

                string decrypted;
                try
                {
                    decrypted = EncryptHelper.SecretDecrypt(raw);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LogWrapper.Warn(ex, "Config", $"加密配置暂时无法读取，将稍后重试：{key}");
                    return false;
                }
                catch (SecretDecryptException ex) when (!ex.IsKeyRelated)
                {
                    _RecoverCurrentValueFailure(ex, key);
                    return false;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _RecoverKeyFailure(ex, key);
                    return false;
                }

                try
                {
                    // 反序列化
                    var type = typeof(TValue);
                    if (type == typeof(bool))
                        Unsafe.As<TValue, bool>(ref value) = decrypted.ToLowerInvariant() is "true" or "1";
                    else if (type == typeof(string)) Unsafe.As<TValue, string>(ref value) = decrypted;
                    else
                        value = JsonSerializer.Deserialize<TValue>(decrypted, _SerializerOptions) ??
                                throw new NullReferenceException("Decryption produced a null reference");
                    return hasOutput;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _RecoverCurrentValueFailure(ex, key);
                    return false;
                }
            }
            default: return Source.Access(action, ref key, ref value, argument);
        }
    }

    private void _RecoverKeyFailure<TKey>(Exception ex, TKey key)
    {
        if (Interlocked.Exchange(ref _keyRecoveryAttempted, 1) != 0) return;

        var keysToReset = new HashSet<string>(_encryptedKeys, StringComparer.Ordinal);
        if (key is string keyName) keysToReset.Add(keyName);
        if (!_TryRecover(ex, keysToReset, "配置无法解密，已备份并重置加密配置"))
            Volatile.Write(ref _keyRecoveryAttempted, 0);
    }

    private void _RecoverCurrentValueFailure<TKey>(Exception ex, TKey key)
    {
        if (key is not string keyName)
        {
            LogWrapper.Error(ex, "Config", "配置解密后格式无效，且无法确定要重置的配置项");
            return;
        }

        if (!_valueRecoveryAttempted.TryAdd(keyName, 0)) return;

        if (!_TryRecover(
                ex,
                [keyName],
                $"配置解密后格式无效，已备份并重置当前配置项：{keyName}"))
            _valueRecoveryAttempted.TryRemove(keyName, out _);
    }

    private bool _TryRecover(
        Exception ex,
        IReadOnlyCollection<string> keys,
        string successMessage)
    {
        try
        {
            if (Source is FileConfigStorage storage
                && storage.TryResetEncryptedConfig(keys, out var backupPath))
            {
                LogWrapper.Warn(
                    "Config",
                    $"{successMessage}（备份：{backupPath ?? storage.File.FilePath}）");
                return true;
            }

            LogWrapper.Error(ex, "Config", "加密配置无法恢复，且无法重置对应配置项");
            return false;
        }
        catch (Exception recoveryEx) when (recoveryEx is not OutOfMemoryException)
        {
            LogWrapper.Error(recoveryEx, "Config", "加密配置无法恢复，且重置对应配置项失败");
            return false;
        }
    }
}
