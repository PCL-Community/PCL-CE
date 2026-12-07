using System;
using System.Security.Cryptography;
using System.Text.Json;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace PCL.Core.ApiV3;

/// <summary>清单校验预期约束参数。</summary>
public sealed record ManifestVerificationExpectation(
    string ExpectedChannel,
    string ExpectedPlatform,
    string ExpectedArch,
    string ExpectedPackageFormat,
    string? ExpectedManifestSha256 = null,
    DateTimeOffset? ServerDateUtc = null,
    bool AllowPackageRepoDelivery = true);

/// <summary>
/// APIv3 清单双签名与完整性校验器：
/// <list type="bullet">
///     <item>
///     ML-DSA-87（FIPS 204 纯模式，context = <c>apiv3-manifest-v1</c>，基于
///     BouncyCastle.Cryptography 全平台托管实现）；
///     </item>
///     <item>RSA-4096 PSS（SHA-512，saltLength = 64，基于 .NET 原生 <see cref="RSA" /> 实现）。</item>
/// </list>
/// </summary>
public sealed class ManifestSignatureVerifier(
    ApiV3TrustStore trustStore,
    TimeProvider? timeProvider = null)
{
    public const int SupportedSchemaVersion = 1;
    public const string SchemeMlDsa87 = "ml-dsa-87";
    public const string SchemeRsa4096 = "rsa-4096";
    public const string ManifestScope = "manifest";
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private readonly ApiV3TrustStore _trustStore =
        trustStore ?? throw new ArgumentNullException(nameof(trustStore));

    /// <summary>better-apiv3 规定的 ML-DSA-87 固定签名上下文（17 字节 UTF-8）。</summary>
    public static ReadOnlySpan<byte> MlDsaContext => "apiv3-manifest-v1"u8;

    /// <summary>对原始 Manifest 字节执行摘要、结构、双签名、过期与目标一致性完整校验。</summary>
    public ApiV3Manifest Verify(
        ReadOnlySpan<byte> rawManifestBytes,
        ReadOnlySpan<byte> mlDsaSignature,
        ReadOnlySpan<byte> rsaSignature,
        ManifestVerificationExpectation expectation,
        out string manifestSha256)
    {
        ArgumentNullException.ThrowIfNull(expectation);

        if (rawManifestBytes.IsEmpty)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "Manifest 响应体为空");

        manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(rawManifestBytes));
        if (!string.IsNullOrWhiteSpace(expectation.ExpectedManifestSha256)
            && !string.Equals(
                manifestSha256,
                expectation.ExpectedManifestSha256.Trim().ToLowerInvariant(),
                StringComparison.Ordinal))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.DigestMismatch,
                $"Manifest SHA-256 校验失败：期望 {expectation.ExpectedManifestSha256}，实际 {manifestSha256}");

        ApiV3Manifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ApiV3Manifest>(rawManifestBytes)
                ?? throw new InvalidOperationException("反序列化结果为 null");
        }
        catch (Exception ex) when (ex is not ApiV3SecurityException)
        {
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                $"无法解析 APIv3 Manifest JSON：{ex.Message}",
                ex);
        }

        _ValidateStructure(manifest, expectation);
        _VerifyRequiredDualSignatures(rawManifestBytes, manifest, mlDsaSignature, rsaSignature);
        _ValidateExpiry(manifest, expectation.ServerDateUtc);

        return manifest;
    }

    /// <summary>使用 BouncyCastle 验证 FIPS 204 纯模式 ML-DSA-87 签名（context = apiv3-manifest-v1）。</summary>
    public static bool VerifyMlDsa87(
        ReadOnlySpan<byte> rawManifestBytes,
        ReadOnlySpan<byte> signature,
        byte[] spkiDer)
    {
        if (signature.IsEmpty || spkiDer.Length == 0)
            return false;

        try
        {
            var asymmetricKey = PublicKeyFactory.CreateKey(spkiDer);
            if (asymmetricKey is not MLDsaPublicKeyParameters mlDsaKey)
                return false;

            if (!Equals(mlDsaKey.Parameters, MLDsaParameters.ml_dsa_87))
                return false;

            var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_87, false);
            signer.Init(
                false,
                new ParametersWithContext(mlDsaKey, MlDsaContext.ToArray()));
            signer.BlockUpdate(rawManifestBytes);
            return signer.VerifySignature([.. signature]);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>使用 .NET 原生 RSA 验证 RSA-4096 PSS (SHA-512, saltLength = 64) 签名。</summary>
    public static bool VerifyRsa4096PssSha512(
        ReadOnlySpan<byte> rawManifestBytes,
        ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> spkiDer)
    {
        if (signature.IsEmpty || spkiDer.IsEmpty)
            return false;

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(spkiDer, out _);
            if (rsa.KeySize != 4096)
                return false;

            return rsa.VerifyData(
                rawManifestBytes,
                signature,
                HashAlgorithmName.SHA512,
                RSASignaturePadding.Pss);
        }
        catch
        {
            return false;
        }
    }

    private void _VerifyRequiredDualSignatures(
        ReadOnlySpan<byte> rawManifestBytes,
        ApiV3Manifest manifest,
        ReadOnlySpan<byte> mlDsaSignature,
        ReadOnlySpan<byte> rsaSignature)
    {
        if (manifest.SignaturePolicy is null
            || !string.Equals(
                manifest.SignaturePolicy.Scope,
                ManifestScope,
                StringComparison.Ordinal))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                $"不支持的签名范围：{manifest.SignaturePolicy?.Scope}");

        string? mlDsaKeyId = null;
        string? rsaKeyId = null;

        foreach (var req in manifest.SignaturePolicy.Required)
        {
            var scheme = req.Scheme.Trim().ToLowerInvariant();
            var keyId = req.KeyId.Trim().ToLowerInvariant();

            (mlDsaKeyId, rsaKeyId) = (scheme, mlDsaKeyId, rsaKeyId) switch
            {
                (SchemeMlDsa87, not null, _)
                    => throw new ApiV3SecurityException(
                        ApiV3SecurityFailureKind.InvalidManifestFormat,
                        "Manifest 重复声明了 ml-dsa-87 签名策略"),
                (SchemeMlDsa87, null, _)
                    => (keyId, rsaKeyId),
                (SchemeRsa4096, _, not null)
                    => throw new ApiV3SecurityException(
                        ApiV3SecurityFailureKind.InvalidManifestFormat,
                        "Manifest 重复声明了 rsa-4096 签名策略"),
                (SchemeRsa4096, _, null)
                    => (mlDsaKeyId, keyId),
                _ => throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.InvalidManifestFormat,
                    $"Manifest 声明了未知的必需签名算法：{req.Scheme}")
            };
        }

        switch (mlDsaKeyId, rsaKeyId)
        {
            case (null, _) or (_, null):
                throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.MissingSignature,
                    "Manifest 缺少必需的 ml-dsa-87 + rsa-4096 双签名声明");

            case (_, _) when mlDsaSignature.IsEmpty || rsaSignature.IsEmpty:
                throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.MissingSignature,
                    "缺少必需的 .mldsa 或 .rsa 独立签名字节");

            case ({ } m, { } r):
                switch (
                    _trustStore.TryGetActiveKey(SchemeMlDsa87, m, out var mlDsaSpki),
                    _trustStore.TryGetActiveKey(SchemeRsa4096, r, out var rsaSpki))
                {
                    case (false, _):
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.UntrustedOrRevokedKey,
                            $"ML-DSA-87 公钥不受信任或已被吊销：{m}");

                    case (_, false):
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.UntrustedOrRevokedKey,
                            $"RSA-4096 公钥不受信任或已被吊销：{r}");

                    case (true, true) when !VerifyMlDsa87(
                        rawManifestBytes,
                        mlDsaSignature,
                        mlDsaSpki):
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.InvalidSignature,
                            $"ML-DSA-87 签名校验失败（keyId = {m}）");

                    case (true, true) when !VerifyRsa4096PssSha512(
                        rawManifestBytes,
                        rsaSignature,
                        rsaSpki):
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.InvalidSignature,
                            $"RSA-4096 签名校验失败（keyId = {r}）");
                }

                break;
        }
    }

    private void _ValidateExpiry(ApiV3Manifest manifest, DateTimeOffset? serverDateUtc)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        if (nowUtc <= manifest.ExpiresAt)
            return;

        var clockHint = string.Empty;
        if (serverDateUtc is { } srv && Math.Abs((nowUtc - srv).TotalMinutes) >= 10)
            clockHint = $"（检测到本地系统时间与服务器时间偏差约 {(int)(nowUtc - srv).TotalMinutes} 分钟，请检查系统时钟）";

        throw new ApiV3SecurityException(
            ApiV3SecurityFailureKind.ManifestExpired,
            $"更新清单已于 {manifest.ExpiresAt:O} 过期，当前 UTC 时间为 {nowUtc:O}{clockHint}");
    }

    private static void _ValidateStructure(
        ApiV3Manifest manifest,
        ManifestVerificationExpectation expectation)
    {
        if (manifest.SchemaVersion != SupportedSchemaVersion)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                $"不支持的 Manifest schemaVersion：{manifest.SchemaVersion}");

        if (manifest.Deployment is null
            || string.IsNullOrWhiteSpace(manifest.Deployment.Id)
            || manifest.Deployment.Sequence <= 0
            || manifest.Deployment.PublicationSequence <= 0)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "Manifest deployment 元数据不完整");

        if (manifest.Target is null)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.TargetMismatch,
                "Manifest 缺少 target 字段");

        if (!string.Equals(
                manifest.Target.Platform,
                expectation.ExpectedPlatform,
                StringComparison.OrdinalIgnoreCase)
            || !string.Equals(
                manifest.Target.Arch,
                expectation.ExpectedArch,
                StringComparison.OrdinalIgnoreCase)
            || !string.Equals(
                manifest.Target.PackageFormat,
                expectation.ExpectedPackageFormat,
                StringComparison.OrdinalIgnoreCase))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.TargetMismatch,
                $"Manifest 目标不匹配：期望 {expectation.ExpectedPlatform}/{expectation.ExpectedArch}/{expectation.ExpectedPackageFormat}，"
                + $"实际 {manifest.Target.Platform}/{manifest.Target.Arch}/{manifest.Target.PackageFormat}");

        var validDelivery = string.Equals(
                manifest.Target.Delivery,
                "direct",
                StringComparison.OrdinalIgnoreCase)
            || (expectation.AllowPackageRepoDelivery
                && string.Equals(
                    manifest.Target.Delivery,
                    "package_repo",
                    StringComparison.OrdinalIgnoreCase));
        if (!validDelivery)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.TargetMismatch,
                $"不支持的清单交付类型：{manifest.Target.Delivery}");

        if (manifest.Paused)
        {
            if (manifest.Asset is not null || manifest.Deployment.ReleaseId is not null)
                throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.InvalidManifestFormat,
                    "Pause Manifest 必须满足 asset 为 null 且 releaseId 为 null");

            return;
        }

        var asset = manifest.Asset
            ?? throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "正常发布清单缺少必需的 asset 对象");

        if (asset.Version is null)
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.InvalidManifestFormat,
                "Manifest asset 缺少 version 字段");

        if (!string.Equals(
                asset.Version.Channel,
                expectation.ExpectedChannel,
                StringComparison.OrdinalIgnoreCase))
            throw new ApiV3SecurityException(
                ApiV3SecurityFailureKind.ChannelMismatch,
                $"Manifest 渠道不匹配：期望 {expectation.ExpectedChannel}，实际 {asset.Version.Channel}");

        if (string.Equals(manifest.Target.Delivery, "direct", StringComparison.OrdinalIgnoreCase))
        {
            if (!ApiV3AssetFormats.IsSupported(asset.Format))
                throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.InvalidManifestFormat,
                    $"不支持的资产格式：{asset.Format}");

            if (asset.Downloads is null
                || asset.Downloads.Count == 0
                || string.IsNullOrWhiteSpace(asset.Sha256)
                || asset.Size <= 0)
                throw new ApiV3SecurityException(
                    ApiV3SecurityFailureKind.InvalidManifestFormat,
                    "direct 交付清单缺少必需的 downloads / sha256 / size");

            foreach (var url in asset.Downloads)
                if (string.IsNullOrWhiteSpace(url)
                    || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    throw new ApiV3SecurityException(
                        ApiV3SecurityFailureKind.InvalidManifestFormat,
                        $"清单包含非 HTTPS 下载链接：{url}");

            if (asset.Patches is not null)
                foreach (var patch in asset.Patches)
                {
                    if (string.IsNullOrWhiteSpace(patch.BaseSha256)
                        || string.IsNullOrWhiteSpace(patch.TargetSha256)
                        || string.IsNullOrWhiteSpace(patch.Sha256)
                        || patch.Size <= 0)
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.InvalidManifestFormat,
                            $"增量补丁元数据不完整：{patch.Name}");

                    if (!string.Equals(
                            patch.TargetSha256,
                            asset.Sha256,
                            StringComparison.OrdinalIgnoreCase))
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.InvalidManifestFormat,
                            $"增量补丁目标哈希与资产哈希不一致：{patch.Name}");

                    var expectedPatchName = $"{patch.BaseSha256}_{patch.TargetSha256}.patch";
                    if (!string.Equals(patch.Name, expectedPatchName, StringComparison.Ordinal))
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.InvalidManifestFormat,
                            $"增量补丁文件名不符合规范：{patch.Name}（期望 {expectedPatchName}）");

                    if (patch.Urls is null || patch.Urls.Count == 0)
                        throw new ApiV3SecurityException(
                            ApiV3SecurityFailureKind.InvalidManifestFormat,
                            $"增量补丁缺少下载地址：{patch.Name}");

                    foreach (var patchUrl in patch.Urls)
                        if (string.IsNullOrWhiteSpace(patchUrl)
                            || !patchUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            throw new ApiV3SecurityException(
                                ApiV3SecurityFailureKind.InvalidManifestFormat,
                                $"增量补丁包含非 HTTPS 下载链接：{patchUrl}");
                }
        }
    }
}