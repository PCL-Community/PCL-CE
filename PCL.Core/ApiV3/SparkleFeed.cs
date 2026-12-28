using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using PCL.Core.Platform;
using PCL.Core.Updates;

namespace PCL.Core.ApiV3;

public sealed partial class ApiV3Client
{
    internal async Task<NativeUpdateRequest> GetSparkleFeedAsync(
        UpdateReleaseInfo release,
        string arch,
        CancellationToken token)
    {
        var uri = Options.BuildProjectUri(
            $"sparkle/{release.Channel}/appcast.xml?"
            + $"arch={arch}"
            + $"&package_format=macos-app"
            + $"&release_id={release.ReleaseId}");
        using var request = _CreateRequest(HttpMethod.Get, uri, null);
        using var response =
            await _SendAsync(request, token, 2 * 1024 * 1024).ConfigureAwait(false);
        await _EnsureSuccessAsync(response, token).ConfigureAwait(false);
        var feed = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        var digest = Convert.ToHexStringLower(SHA256.HashData(feed));
        var pinned = Options.BuildProjectUri($"sparkle/publications/{digest}.xml");
        if (_HasStaleWarning(response)
            || pinned.Scheme != Uri.UriSchemeHttps
            || !response.Headers.TryGetValues("Link", out var links))
            throw new InvalidDataException("Sparkle 更新源缺少有效签名");

        var ml = await Signature(".mldsa").ConfigureAwait(false);
        var rsa = await Signature(".rsa").ConfigureAwait(false);
        return SparkleFeed.Verify(feed, ml, rsa, release, arch, pinned, _timeProvider.GetUtcNow());

        async Task<byte[]> Signature(string suffix)
        {
            var link = pinned.AbsolutePath + suffix;
            if (!links.Any(s => s.Contains(
                    $"<{link}>; rel=\"signature\"",
                    StringComparison.Ordinal)))
                throw new InvalidDataException("Sparkle 签名地址不匹配");
            using var get = _CreateRequest(HttpMethod.Get, new Uri(pinned, link), null);
            using var result = await _SendAsync(get, token, 8192).ConfigureAwait(false);
            await _EnsureSuccessAsync(result, token).ConfigureAwait(false);
            return await result.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }
    }
}

internal static class SparkleFeed
{
    private static readonly XNamespace _Sparkle =
        "http://www.andymatuschak.org/xml-namespaces/sparkle";

    private static readonly XNamespace _Api = "https://better-apiv3.invalid/ns/sparkle";

    internal static NativeUpdateRequest Verify(
        byte[] xml,
        byte[] mlSignature,
        byte[] rsaSignature,
        UpdateReleaseInfo release,
        string arch,
        Uri pinned,
        DateTimeOffset now)
    {
        if (release.SparkleKeys is not { Count: 2 } keys)
            throw new InvalidDataException("尚未授权 Sparkle 更新密钥");

        var spki = Key("rsa-4096");
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(spki, out var read);
        byte[] input = [.. "apiv3-sparkle-v1\0"u8, .. xml];
        if (read != spki.Length
            || rsa.KeySize != 4096
            || !rsa.VerifyData(
                input,
                rsaSignature,
                HashAlgorithmName.SHA512,
                RSASignaturePadding.Pss)
            || PublicKeyFactory.CreateKey(Key("ml-dsa-87")) is not MLDsaPublicKeyParameters ml
            || !Equals(ml.Parameters, MLDsaParameters.ml_dsa_87))
            throw new InvalidDataException("Sparkle 订阅签名无效");

        var verifier = new MLDsaSigner(MLDsaParameters.ml_dsa_87, false);
        verifier.Init(false, new ParametersWithContext(ml, "apiv3-sparkle-v1"u8.ToArray()));
        verifier.BlockUpdate(xml);
        if (!verifier.VerifySignature(mlSignature))
            throw new InvalidDataException("Sparkle 订阅签名无效");

        using var stream = new MemoryStream(xml, false);
        using var reader = XmlReader.Create(
            stream,
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 2 * 1024 * 1024
            });
        var channel = XDocument.Load(reader).Elements("rss").Single().Elements("channel").Single();
        var publication = channel.Elements(_Api + "publication").Single();
        var policy = channel.Elements(_Api + "signaturePolicy").Single();
        var file = release.Files?.SingleOrDefault(f => f.Name == release.AssetFileName);
        var item = channel.Elements("item").Single();
        var enclosure = item.Elements("enclosure").Single();
        var url = (string?)enclosure.Attribute("url");
        var expected = release.Downloads.First();
        var path = new Uri(expected).AbsolutePath;
        var prefix = path.LastIndexOf("/automation/", StringComparison.Ordinal);
        if ((string?)publication.Attribute("kind") != "release"
            || (string?)publication.Attribute("bundleIdentifier") != "cc.pclc.pcl-ce"
            || (string?)publication.Attribute("deploymentId") != release.ReleaseId
            || !DateTimeOffset.TryParse(
                (string?)publication.Attribute("expiresAt"),
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var expires)
            || now >= expires
            || (string?)policy.Attribute("domain") != "apiv3-sparkle-v1"
            || (string?)policy.Attribute("scope") != "sparkle_feed"
            || keys.Any(k => !policy
                .Elements(_Api + "requiredKey")
                .Any(e =>
                    (string?)e.Attribute("keyId") == k.KeyId
                    && (string?)e.Attribute("scheme") == k.Scheme))
            || file is not
                { Sparkle: true, SparkleSignature: { } signature, SparkleVersion: { } build }
            || file.Arch != arch
            || file.Sha256 != release.AssetSha256
            || file.Bytes != release.AssetSize
            || !Uri.TryCreate(url, UriKind.Absolute, out var archive)
            || archive.Scheme != Uri.UriSchemeHttps
            || archive.UserInfo.Length > 0
            || archive.Query.Length > 0
            || archive.Fragment.Length > 0
            || (!release.Downloads.Contains(url)
                && (prefix < 0
                    || !archive.AbsolutePath.EndsWith(path[prefix..], StringComparison.Ordinal)))
            || item.Elements(_Sparkle + "version").Single().Value != build
            || item.Elements(_Sparkle + "shortVersionString").Single().Value != release.VersionName
            || (string?)enclosure.Attribute(_Sparkle + "installationType") != "application"
            || (string?)enclosure.Attribute(_Sparkle + "edSignature") != signature
            || Convert.FromBase64String(signature).Length != 64
            || (string?)enclosure.Attribute(_Api + "sha256") != file.Sha256
            || (long?)enclosure.Attribute("length") != file.Bytes)
            throw new InvalidDataException("Sparkle 订阅与签名版本不一致");
        return new NativeUpdateRequest(pinned.AbsoluteUri, url, build, signature, file.Bytes);

        byte[] Key(string scheme)
        {
            var key = keys.Single(k => k.Scheme == scheme);
            var bytes = Convert.FromBase64String(key.SpkiBase64);
            return Convert.ToHexStringLower(SHA256.HashData(bytes)) != key.KeyId
                ? throw new InvalidDataException("Sparkle 更新密钥不匹配")
                : bytes;
        }
    }
}