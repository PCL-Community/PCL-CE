using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using PCL.Core.App;
using PCL.Core.Logging;

namespace PCL.Core.ApiV3;

internal sealed record SignatureKey(
    string Algorithm,
    [property: JsonPropertyName("keyid")] string KeyId,
    string SpkiBase64);

internal sealed record ChannelPolicy(
    Guid OrgId,
    Guid ProjectId,
    string Project,
    Guid ChannelId,
    string Channel,
    long Epoch,
    long PolicyVersion,
    string PayloadType,
    SignatureKey[] Keys,
    ApiV3FeedKey[]? SparkleKeys = null);

internal sealed record DsseSignature(
    [property: JsonPropertyName("keyid")] string KeyId,
    string Sig);

internal sealed record DsseEnvelope(
    string PayloadType,
    string Payload,
    DsseSignature[] Signatures)
{
    private static readonly JsonSerializerOptions _Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        AllowDuplicateProperties = false
    };

    internal static T Parse<T>(ReadOnlySpan<byte> bytes) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, _Options)
                ?? throw new JsonException();
        }
        catch (JsonException ex)
        {
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "频道签名数据格式错误",
                ex);
        }
    }

    internal byte[] Verify(string expectedType, SignatureKey[] keys)
    {
        if (PayloadType != expectedType)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "频道签名用途不匹配");
        if (Signatures.Length != 2 || Signatures.Any(item => item is null))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.MissingSignature,
                "频道声明需要两份独立签名");

        try
        {
            var payload = Convert.FromBase64String(Payload);
            var prefix = Encoding.ASCII.GetBytes(
                FormattableString.Invariant(
                    $"DSSEv1 {expectedType.Length} {expectedType} {payload.Length} "));
            byte[] pae = [.. prefix, .. payload];
            foreach (var key in keys)
            {
                var signature = Array.Find(Signatures, item => item.KeyId == key.KeyId)
                    ?? throw new ApiV3SecurityException(
                        ApiV3SecurityFailureKind.UntrustedOrRevokedKey,
                        "缺少指定密钥的签名");
                var spki = Convert.FromBase64String(key.SpkiBase64);
                var bytes = Convert.FromBase64String(signature.Sig);
                if (!_VerifySignature(key.Algorithm, spki, bytes, pae))
                    throw new ApiV3SecurityException(
                        ApiV3SecurityFailureKind.InvalidSignature,
                        $"{key.Algorithm} 签名校验失败");
            }

            return payload;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidSignature,
                "频道签名格式无效",
                ex);
        }
    }

    private static bool _VerifySignature(
        string algorithm,
        byte[] spki,
        byte[] signature,
        byte[] pae)
    {
        if (algorithm == "rsa-4096-pss-sha512")
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(spki, out var consumed);
            return consumed == spki.Length
                && rsa.KeySize == 4096
                && rsa.VerifyData(
                    pae,
                    signature,
                    HashAlgorithmName.SHA512,
                    RSASignaturePadding.Pss);
        }

        if (algorithm != "ml-dsa-87"
            || PublicKeyFactory.CreateKey(spki) is not MLDsaPublicKeyParameters key
            || !Equals(key.Parameters, MLDsaParameters.ml_dsa_87))
            return false;

        var verifier = new MLDsaSigner(MLDsaParameters.ml_dsa_87, false);
        verifier.Init(false, key);
        verifier.BlockUpdate(pae);
        return verifier.VerifySignature(signature);
    }
}

public sealed class ApiV3TrustStore
{
    private const string PolicyType = "application/vnd.apiv3.channel-policy.v1+json";
    internal const string HeadType = "application/vnd.apiv3.channel-head.v1+json";
    private readonly DateTimeOffset _expiresAt;

    private readonly Dictionary<(string Project, string Channel), ChannelPolicy> _policies = [];
    private SignatureKey[] _roots = [];

    private ApiV3TrustStore(DateTimeOffset expiresAt)
    {
        _expiresAt = expiresAt;
    }

    internal int Revision { get; private init; }
    internal string? PolicyHash { get; private init; }

    public static ApiV3TrustStore Default { get; } = _LoadDefault();

    public void RequireChannel(string project, string channel)
    {
        GetPolicy(project, channel, DateTimeOffset.UtcNow);
    }

    internal ChannelPolicy GetPolicy(string project, string channel, DateTimeOffset now)
    {
        if (!_policies.TryGetValue((project, channel), out var policy))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.UntrustedOrRevokedKey,
                "此项目的更新频道尚未获得授权");
        if (_expiresAt <= now)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.ManifestExpired,
                "更新频道的签名授权已过期");
        return policy;
    }

    public static ApiV3TrustStore FromJson(string json)
    {
        var document = DsseEnvelope.Parse<Document>(Encoding.UTF8.GetBytes(json));
        return _Load(document.Delegation, document.Roots);
    }

    internal ApiV3TrustStore Resolve(byte[]? bundle, string project, string channel)
    {
        if (bundle is null) return this;
        if (!_policies.TryGetValue((project, channel), out var installed))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.UntrustedOrRevokedKey,
                "未配置此频道的信任根");
        var candidate = _Load(DsseEnvelope.Parse<Document>(bundle).Delegation, _roots);
        if (candidate.Revision < Revision
            || (candidate.Revision == Revision && candidate.PolicyHash != PolicyHash)
            || !candidate._policies.TryGetValue((project, channel), out var next)
            || next.OrgId != installed.OrgId
            || next.ProjectId != installed.ProjectId
            || next.ChannelId != installed.ChannelId
            || next.Epoch < installed.Epoch
            || next.PolicyVersion < installed.PolicyVersion
            || (next.Epoch == installed.Epoch
                && !next
                    .Keys.Select(k => k.KeyId)
                    .ToHashSet()
                    .SetEquals(installed.Keys.Select(k => k.KeyId))))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.RollbackDetected,
                "频道授权与已安装的信任信息不一致");
        return candidate;
    }

    private static ApiV3TrustStore _Load(DsseEnvelope envelope, SignatureKey[] roots)
    {
        var usedKeys = new HashSet<string>(StringComparer.Ordinal);
        _ValidateKeys(roots, usedKeys);
        var bytes = envelope.Verify(PolicyType, roots);
        var delegation = DsseEnvelope.Parse<Delegation>(bytes);
        if (delegation.Version != 1 || delegation.Revision <= 0 || delegation.Policies.Length == 0)
            throw new InvalidDataException("频道授权版本或内容无效");

        var store = new ApiV3TrustStore(delegation.ExpiresAt)
        {
            _roots = roots,
            Revision = delegation.Revision,
            PolicyHash = Convert.ToHexStringLower(SHA256.HashData(bytes))
        };
        var ids = new HashSet<Guid>();
        var projects = new Dictionary<string, (Guid Org, Guid Project)>();
        foreach (var policy in delegation.Policies)
        {
            if (policy is null
                || policy.OrgId == Guid.Empty
                || policy.ProjectId == Guid.Empty
                || policy.ChannelId == Guid.Empty
                || !ids.Add(policy.ChannelId)
                || string.IsNullOrWhiteSpace(policy.Project)
                || policy.Channel is not ("stable" or "beta" or "nightly")
                || policy.Epoch <= 0
                || policy.PolicyVersion <= 0
                || policy.PayloadType != HeadType
                || !store._policies.TryAdd((policy.Project, policy.Channel), policy))
                throw new InvalidDataException("频道授权字段无效或重复");
            var identity = (policy.OrgId, policy.ProjectId);
            if (!projects.TryAdd(policy.Project, identity) && projects[policy.Project] != identity)
                throw new InvalidDataException("频道授权的项目标识不一致");
            _ValidateKeys(policy.Keys, usedKeys);
            if (policy.SparkleKeys is { } feed)
                if (feed.Length != 2
                    || feed.All(k => k.Scheme != "rsa-4096")
                    || feed.All(k => k.Scheme != "ml-dsa-87")
                    || feed.Any(k => Convert.ToHexStringLower(
                            SHA256.HashData(Convert.FromBase64String(k.SpkiBase64)))
                        != k.KeyId))
                    throw new InvalidDataException("订阅签名公钥无效");
        }

        return store;
    }

    private static void _ValidateKeys(SignatureKey[] keys, HashSet<string> usedKeys)
    {
        if (keys.Length != 2
            || keys.Any(key => key is null)
            || keys.All(key => key.Algorithm != "ml-dsa-87")
            || keys.All(key => key.Algorithm != "rsa-4096-pss-sha512"))
            throw new InvalidDataException("签名授权必须包含两种指定算法的公钥");
        if ((
                from key in keys
                let spki = Convert.FromBase64String(key.SpkiBase64)
                where spki.Length == 0
                    || Convert.ToHexStringLower(SHA256.HashData(spki)) != key.KeyId
                    || !usedKeys.Add(key.KeyId)
                select key).Any())
            throw new InvalidDataException("签名公钥指纹不匹配或重复使用");
    }

    private static ApiV3TrustStore _LoadDefault()
    {
        try
        {
#if DEBUG
            var path = Environment.GetEnvironmentVariable("PCL_APIV3_TRUST_STORE_PATH");
            if (!string.IsNullOrWhiteSpace(path))
                return FromJson(File.ReadAllText(path));
#endif
            if (!string.IsNullOrWhiteSpace(Secrets.ApiV3TrustStoreJson))
                return FromJson(Secrets.ApiV3TrustStoreJson);

            using var stream = typeof(ApiV3TrustStore).Assembly
                .GetManifestResourceStream("PCL.Core.ApiV3.trust-store.json");
            if (stream is not null)
            {
                using var reader = new StreamReader(stream);
                var json = reader.ReadToEnd().Trim();
                if (json != "{}") return FromJson(json);
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "ApiV3", "更新频道授权无效，已停用更新");
        }

        return new ApiV3TrustStore(default);
    }

    private sealed record Document(
        SignatureKey[] Roots,
        DsseEnvelope Delegation);

    private sealed record Delegation(
        int Version,
        DateTimeOffset ExpiresAt,
        ChannelPolicy[] Policies,
        int Revision = 1);
}