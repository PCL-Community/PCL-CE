using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using PCL.Core.App;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

/// <summary>APIv3 公钥信任库条目。</summary>
public sealed record ApiV3TrustKeyEntry
{
    [JsonPropertyName("scheme")] public required string Scheme { get; init; }

    [JsonPropertyName("keyId")] public required string KeyId { get; init; }

    [JsonPropertyName("spkiBase64")] public required string SpkiBase64 { get; init; }

    [JsonPropertyName("status")] public string Status { get; init; } = "active";
}

/// <summary>APIv3 公钥信任库配置文档。</summary>
public sealed record ApiV3TrustStoreDocument
{
    [JsonPropertyName("keys")] public IReadOnlyList<ApiV3TrustKeyEntry> Keys { get; init; } = [];

    [JsonPropertyName("revokedKeyIds")]
    public IReadOnlyList<string> RevokedKeyIds { get; init; } = [];
}

/// <summary>APIv3 签名公钥信任库：支持多活跃密钥并行轮换与显式吊销黑名单， 并在加载阶段强制校验 <c>sha256(spkiDer) == keyId</c>。</summary>
public sealed class ApiV3TrustStore
{
    public const string EmbeddedResourceName = "PCL.Core.ApiV3.trust-store.json";

    private readonly Dictionary<(string Scheme, string KeyId), byte[]> _activeKeys;
    private readonly HashSet<string> _revokedKeyIds;

    private ApiV3TrustStore(
        Dictionary<(string Scheme, string KeyId), byte[]> activeKeys,
        HashSet<string> revokedKeyIds)
    {
        _activeKeys = activeKeys;
        _revokedKeyIds = revokedKeyIds;
    }

    public static ApiV3TrustStore Default { get; } = _LoadDefault();

    public bool HasAnyKeys => _activeKeys.Count > 0;

    public int ActiveKeyCount => _activeKeys.Count;

    public bool IsRevoked(string keyId)
    {
        return !string.IsNullOrWhiteSpace(keyId)
            && _revokedKeyIds.Contains(keyId.Trim().ToLowerInvariant());
    }

    public bool TryGetActiveKey(string scheme, string keyId, out byte[] spkiDer)
    {
        spkiDer = [];
        if (string.IsNullOrWhiteSpace(scheme) || string.IsNullOrWhiteSpace(keyId))
            return false;

        var normalizedScheme = scheme.Trim().ToLowerInvariant();
        var normalizedKeyId = keyId.Trim().ToLowerInvariant();
        if (_revokedKeyIds.Contains(normalizedKeyId))
            return false;

        if (_activeKeys.TryGetValue((normalizedScheme, normalizedKeyId), out var stored))
        {
            spkiDer = stored;
            return true;
        }

        return false;
    }

    public static string ComputeKeyId(ReadOnlySpan<byte> spkiDer)
    {
        var hash = SHA256.HashData(spkiDer);
        return Convert.ToHexStringLower(hash);
    }

    public static ApiV3TrustStore FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("APIv3 公钥信任库 JSON 为空");

        var doc = JsonSerializer.Deserialize<ApiV3TrustStoreDocument>(json)
            ?? throw new InvalidDataException("无法解析 APIv3 公钥信任库 JSON");

        return FromDocument(doc);
    }

    public static ApiV3TrustStore FromDocument(ApiV3TrustStoreDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var revoked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in document.RevokedKeyIds)
            if (!string.IsNullOrWhiteSpace(id))
                revoked.Add(id.Trim().ToLowerInvariant());

        var active = new Dictionary<(string Scheme, string KeyId), byte[]>();
        foreach (var entry in document.Keys)
        {
            var scheme = entry.Scheme.Trim().ToLowerInvariant();
            var keyId = entry.KeyId.Trim().ToLowerInvariant();
            var status = entry.Status.Trim().ToLowerInvariant();

            if (scheme is not (ManifestSignatureVerifier.SchemeMlDsa87
                or ManifestSignatureVerifier.SchemeRsa4096))
                throw new InvalidDataException($"不支持的签名算法：{entry.Scheme}");

            var spkiDer = Convert.FromBase64String(entry.SpkiBase64.Trim());
            var computedKeyId = ComputeKeyId(spkiDer);
            if (!string.Equals(computedKeyId, keyId, StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"APIv3 信任库公钥 keyId 不匹配：声明 {keyId}，实际 {computedKeyId}");

            switch (status)
            {
                case "revoked":
                    revoked.Add(keyId);
                    continue;

                case "active" when !revoked.Contains(keyId):
                    active[(scheme, keyId)] = spkiDer;
                    break;
            }
        }

        return new ApiV3TrustStore(active, revoked);
    }

    private static ApiV3TrustStore _LoadDefault()
    {
        try
        {
#if DEBUG
            var overridePath = Environment.GetEnvironmentVariable("PCL_APIV3_TRUST_STORE_PATH");
            if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
            {
                LogWrapper.Info("ApiV3", $"使用调试公钥信任库：{overridePath}");
                return FromJson(File.ReadAllText(overridePath));
            }
#endif
            if (!string.IsNullOrWhiteSpace(Secrets.ApiV3TrustStoreJson))
                return FromJson(Secrets.ApiV3TrustStoreJson);

            using var stream =
                typeof(ApiV3TrustStore).Assembly.GetManifestResourceStream(EmbeddedResourceName);
            if (stream is null)
            {
                LogWrapper.Warn("ApiV3", $"未找到内嵌信任库资源：{EmbeddedResourceName}");
                return new ApiV3TrustStore([], []);
            }

            using var reader = new StreamReader(stream);
            return FromJson(reader.ReadToEnd());
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "ApiV3", "加载 APIv3 公钥信任库失败，将以空信任库运行");
            return new ApiV3TrustStore([], []);
        }
    }
}