using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
    private int _recoveryAttempted;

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
        try
        {
            switch (action)
            {
                case StorageAction.Set:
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
                case StorageAction.Get:
                {
                    // 获取加密值
                    string? raw = null;
                    var hasOutput = Source.Access(StorageAction.Get, ref key, ref raw, argument);
                    if (!hasOutput) return false;
                    // 解密
                    var decrypted = EncryptHelper.SecretDecrypt(raw);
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
                default: return Source.Access(action, ref key, ref value, argument);
            }
        }
        catch (Exception ex)
        {
            if (action != StorageAction.Get
                || Interlocked.Exchange(ref _recoveryAttempted, 1) != 0)
                return false;

            try
            {
                var keysToReset = new HashSet<string>(
                    _encryptedKeys,
                    StringComparer.Ordinal);
                if (key is string keyName) keysToReset.Add(keyName);

                if (Source is FileConfigStorage storage
                    && storage.TryResetEncryptedConfig(keysToReset, out var backupPath))
                    LogWrapper.Warn(
                        "Config",
                        $"配置无法解密，已备份并重置加密配置：{backupPath ?? storage.File.FilePath}");
                else
                    LogWrapper.Error(ex, "Config", "配置无法解密，且无法重置加密配置");
            }
            catch (Exception recoveryEx)
            {
                LogWrapper.Error(recoveryEx, "Config", "配置无法解密，且无法重置加密配置");
            }

            return false;
        }
    }
}