using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using PCL.Core.ApiV3;

namespace PCL.Test.ApiV3;

internal sealed class SigningPair
{
    private readonly AsymmetricCipherKeyPair _mlDsa;
    private readonly RSA _rsa = RSA.Create(4096);

    public SigningPair()
    {
        var generator = new MLDsaKeyPairGenerator();
        generator.Init(
            new MLDsaKeyGenerationParameters(new SecureRandom(), MLDsaParameters.ml_dsa_87));
        _mlDsa = generator.GenerateKeyPair();
        Keys =
        [
            _Key("rsa-4096-pss-sha512", _rsa.ExportSubjectPublicKeyInfo()),
            _Key(
                "ml-dsa-87",
                SubjectPublicKeyInfoFactory
                    .CreateSubjectPublicKeyInfo(_mlDsa.Public)
                    .GetDerEncoded())
        ];
    }

    public SignatureKey[] Keys { get; }

    public (byte[] Ml, byte[] Rsa) SignFeed(byte[] xml)
    {
        var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_87, false);
        signer.Init(
            true,
            new ParametersWithContext(_mlDsa.Private, "apiv3-sparkle-v1"u8.ToArray()));
        signer.BlockUpdate(xml);
        byte[] input = [.. "apiv3-sparkle-v1\0"u8, .. xml];
        lock (_rsa)
        {
            return (signer.GenerateSignature(),
                _rsa.SignData(input, HashAlgorithmName.SHA512, RSASignaturePadding.Pss));
        }
    }

    private static SignatureKey _Key(string algorithm, byte[] spki)
    {
        return new SignatureKey(
            algorithm,
            ChannelFixture.Digest(spki),
            Convert.ToBase64String(spki));
    }

    public DsseEnvelope Sign(string type, object value)
    {
        var data = ChannelFixture.Encode(value);
        var prefix = Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"DSSEv1 {type.Length} {type} {data.Length} "));
        byte[] pae = [.. prefix, .. data];
        var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_87, false);
        signer.Init(true, _mlDsa.Private);
        signer.BlockUpdate(pae);
        byte[] rsa;
        lock (_rsa)
        {
            rsa = _rsa.SignData(pae, HashAlgorithmName.SHA512, RSASignaturePadding.Pss);
        }

        return new DsseEnvelope(
            type,
            Convert.ToBase64String(data),
            [
                new DsseSignature(
                    Keys[1].KeyId,
                    Convert.ToBase64String(signer.GenerateSignature())),
                new DsseSignature(Keys[0].KeyId, Convert.ToBase64String(rsa))
            ]);
    }
}

internal static class ChannelFixture
{
    internal const string HeadType = "application/vnd.apiv3.channel-head.v1+json";
    internal const string PolicyType = "application/vnd.apiv3.channel-policy.v1+json";
    internal static readonly DateTimeOffset Now = new(2026, 12, 26, 8, 0, 0, TimeSpan.Zero);
    internal static readonly SigningPair Roots = new();
    internal static readonly SigningPair Stable = new();
    internal static readonly SigningPair Nightly = new();

    internal static readonly ChannelPolicy StablePolicy = new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        "pcl-ce",
        Guid.NewGuid(),
        "stable",
        1,
        7,
        HeadType,
        Stable.Keys);

    internal static readonly ChannelPolicy NightlyPolicy = StablePolicy with
    {
        Channel = "nightly",
        ChannelId = Guid.NewGuid(),
        Keys = Nightly.Keys
    };

    internal static readonly IndexTarget WindowsTarget = new(
        "windows",
        "x64",
        "portable",
        "single_file",
        "PCL.Launcher-win-x64.exe",
        4,
        Digest("test"u8),
        "https://example.org/pcl.exe",
        ["https://mirror.example.org/pcl.exe"]);

    internal static readonly ReleaseIndex Release = new(
        StablePolicy.OrgId,
        StablePolicy.ProjectId,
        StablePolicy.Project,
        StablePolicy.ChannelId,
        "stable",
        Guid.NewGuid(),
        786350180,
        new string('a', 40),
        "2.15.0",
        501,
        "更新摘要",
        [WindowsTarget]);

    internal static byte[] Encode(object value)
    {
        return JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web);
    }

    internal static string Digest(ReadOnlySpan<byte> data)
    {
        return Convert.ToHexStringLower(SHA256.HashData(data));
    }

    internal static DsseEnvelope Delegate(ChannelPolicy[] policies, DateTimeOffset? expires = null)
    {
        return Roots.Sign(
            PolicyType,
            new
            {
                version = 1,
                expiresAt = expires ?? Now.AddYears(1),
                policies
            });
    }

    internal static ApiV3TrustStore Trust(DsseEnvelope? delegation = null)
    {
        return ApiV3TrustStore.FromJson(
            JsonSerializer.Serialize(
                new
                {
                    roots = Roots.Keys,
                    delegation = delegation ?? Delegate([StablePolicy, NightlyPolicy])
                },
                JsonSerializerOptions.Web));
    }

    internal static ChannelHead Head(
        ReleaseIndex index,
        long sequence = 10,
        string operation = "publish")
    {
        var bytes = Encode(index);
        return new ChannelHead(
            index.OrgId,
            index.ProjectId,
            index.Project,
            index.ChannelId,
            index.Channel,
            1,
            7,
            sequence,
            operation,
            index.ReleaseId,
            new string('c', 64),
            Now,
            Now.AddDays(2),
            new IndexReference(Digest(bytes), bytes.Length));
    }
}

internal sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset CurrentUtc { get; set; } = utcNow;

    public override DateTimeOffset GetUtcNow()
    {
        return CurrentUtc;
    }
}

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        return handler(request, cancellationToken);
    }
}