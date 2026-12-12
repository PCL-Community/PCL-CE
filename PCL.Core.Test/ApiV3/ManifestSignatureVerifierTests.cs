using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;

namespace PCL.Core.Test.ApiV3;

[TestClass]
public sealed class ManifestSignatureVerifierTests
{
    private static readonly ManifestVerificationExpectation WindowsStableExpectation =
        new("stable", "windows", "x64", "portable");

    [TestMethod]
    public void VerifiesRealNodeJsDualSignedReleaseManifest()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var trustStore = vectors.CreateTrustStore();
        var verifier = new ManifestSignatureVerifier(
            trustStore,
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var manifest = verifier.Verify(
            vectors.ReleaseSeq10Pub1.RawBytes,
            vectors.ReleaseSeq10Pub1.MlDsaBytes,
            vectors.ReleaseSeq10Pub1.RsaBytes,
            WindowsStableExpectation with
            {
                ExpectedManifestSha256 = vectors.ReleaseSeq10Pub1.Sha256
            },
            out var actualSha);

        Assert.AreEqual(vectors.ReleaseSeq10Pub1.Sha256, actualSha);
        Assert.AreEqual(1, manifest.SchemaVersion);
        Assert.IsFalse(manifest.Paused);
        Assert.AreEqual(10, manifest.Deployment.Sequence);
        Assert.AreEqual(1, manifest.Deployment.PublicationSequence);
        Assert.AreEqual("portable", manifest.Target.PackageFormat);
        Assert.IsNotNull(manifest.Asset);
        Assert.AreEqual("PCL2_CE_Release_win_x64.exe", manifest.Asset.FileName);
        Assert.AreEqual("single_file", manifest.Asset.Format);
        Assert.AreEqual("2.15.0", manifest.Asset.Version.Name);
        Assert.AreEqual(21500, manifest.Asset.Version.Code);
        Assert.AreEqual(
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
            manifest.Asset.ReleasedAt);
        Assert.HasCount(1, manifest.Asset.Patches);
        Assert.HasCount(1, manifest.Asset.Patches[0].Urls);
        Assert.StartsWith("https://", manifest.Asset.Patches[0].Urls[0]);
    }

    [TestMethod]
    public void VerifiesRealNodeJsDualSignedPauseManifest()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var manifest = verifier.Verify(
            vectors.PauseSeq11Pub1.RawBytes,
            vectors.PauseSeq11Pub1.MlDsaBytes,
            vectors.PauseSeq11Pub1.RsaBytes,
            WindowsStableExpectation,
            out _);

        Assert.AreEqual(1, manifest.SchemaVersion);
        Assert.IsTrue(manifest.Paused);
        Assert.IsNull(manifest.Deployment.ReleaseId);
        Assert.IsNull(manifest.Asset);
        Assert.AreEqual(11, manifest.Deployment.Sequence);
    }

    [TestMethod]
    public void VerifiesRealNodeJsDualSignedMacAppZipManifest()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var manifest = verifier.Verify(
            vectors.MacAppZipSeq13.RawBytes,
            vectors.MacAppZipSeq13.MlDsaBytes,
            vectors.MacAppZipSeq13.RsaBytes,
            new ManifestVerificationExpectation("stable", "macos", "arm64", "macos-app"),
            out _);

        Assert.AreEqual(1, manifest.SchemaVersion);
        Assert.IsFalse(manifest.Paused);
        Assert.IsNotNull(manifest.Asset);
        Assert.AreEqual(ApiV3AssetFormats.Zip, manifest.Asset.Format);
        Assert.AreEqual("PCL2_CE_Release_macos_arm64.app.zip", manifest.Asset.FileName);
    }

    [TestMethod]
    public void RejectsLegacySchemaVersionAndMalformedV1ManifestFields()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        void AssertInvalidFormat(string json)
        {
            var ex = Assert.Throws<ApiV3SecurityException>(() =>
                verifier.Verify(
                    Encoding.UTF8.GetBytes(json),
                    vectors.ReleaseSeq10Pub1.MlDsaBytes,
                    vectors.ReleaseSeq10Pub1.RsaBytes,
                    WindowsStableExpectation,
                    out _));
            Assert.AreEqual(ApiV3SecurityFailureKind.InvalidManifestFormat, ex.Kind);
        }

        // 1. schemaVersion != 1 (旧版 2 必须拒绝)
        AssertInvalidFormat(
            vectors.ReleaseSeq10Pub1.RawJson.Replace(
                "\"schemaVersion\":1",
                "\"schemaVersion\":2",
                StringComparison.Ordinal));

        // 2. 正常清单 asset 为 null
        AssertInvalidFormat(
            vectors
                .PauseSeq11Pub1.RawJson
                .Replace("\"paused\":true", "\"paused\":false", StringComparison.Ordinal)
                .Replace(
                    "\"releaseId\":null",
                    "\"releaseId\":\"rel-1\"",
                    StringComparison.Ordinal));

        // 3. 暂停清单 asset 不为 null
        AssertInvalidFormat(
            vectors
                .ReleaseSeq10Pub1.RawJson
                .Replace("\"paused\":false", "\"paused\":true", StringComparison.Ordinal)
                .Replace(
                    "\"releaseId\":\"rel-21500\"",
                    "\"releaseId\":null",
                    StringComparison.Ordinal));

        // 4. 旧格式 zip_single_file 必须拒绝
        AssertInvalidFormat(
            vectors.ReleaseSeq10Pub1.RawJson.Replace(
                "\"format\":\"single_file\"",
                "\"format\":\"zip_single_file\"",
                StringComparison.Ordinal));

        // 5. 补丁文件名不符合 {baseSha256}_{targetSha256}.patch
        var validBase = new string('a', 64);
        var validTarget = new string('b', 64);
        AssertInvalidFormat(
            vectors.ReleaseSeq10Pub1.RawJson.Replace(
                $"\"name\":\"{validBase}_{validTarget}.patch\"",
                "\"name\":\"wrong.patch\"",
                StringComparison.Ordinal));

        // 6. 补丁 targetSha256 与 asset.sha256 不一致
        AssertInvalidFormat(
            vectors.ReleaseSeq10Pub1.RawJson.Replace(
                $"\"targetSha256\":\"{validTarget}\"",
                $"\"targetSha256\":\"{new string('d', 64)}\"",
                StringComparison.Ordinal));

        // 7. 补丁 urls 包含非 HTTPS 链接
        AssertInvalidFormat(
            vectors.ReleaseSeq10Pub1.RawJson.Replace(
                "https://cdn.pclc.cc/patches/",
                "http://cdn.pclc.cc/patches/",
                StringComparison.Ordinal));

        // 8. 补丁 urls 为空数组
        AssertInvalidFormat(
            vectors.ReleaseSeq10Pub1.RawJson.Replace(
                $"\"urls\":[\"https://cdn.pclc.cc/patches/{validBase}_{validTarget}.patch\"]",
                "\"urls\":[]",
                StringComparison.Ordinal));
    }

    [TestMethod]
    public void RejectsSingleByteTamperedManifest()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var tampered = vectors.ReleaseSeq10Pub1.RawBytes;
        tampered[^1] ^= 0x01;

        var ex = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                tampered,
                vectors.ReleaseSeq10Pub1.MlDsaBytes,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                WindowsStableExpectation,
                out _));

        Assert.IsTrue(
            ex.Kind is ApiV3SecurityFailureKind.InvalidManifestFormat
                or ApiV3SecurityFailureKind.InvalidSignature);
    }

    [TestMethod]
    public void RejectsTamperedJsonPreservingSyntax()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var modifiedJson = vectors.ReleaseSeq10Pub1.RawJson.Replace(
            "2.15.0",
            "2.15.1",
            StringComparison.Ordinal);
        var modifiedBytes = Encoding.UTF8.GetBytes(modifiedJson);

        var ex = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                modifiedBytes,
                vectors.ReleaseSeq10Pub1.MlDsaBytes,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                WindowsStableExpectation,
                out _));

        Assert.AreEqual(ApiV3SecurityFailureKind.InvalidSignature, ex.Kind);
    }

    [TestMethod]
    public void RejectsWrongMlDsaContextSignature()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var ex = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.ReleaseSeq10Pub1.RawBytes,
                vectors.ReleaseSeq10Pub1.MlDsaWrongContextBytes,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                WindowsStableExpectation,
                out _));

        Assert.AreEqual(ApiV3SecurityFailureKind.InvalidSignature, ex.Kind);
    }

    [TestMethod]
    public void RejectsEmptyRsaOrMlDsaSignature()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var exNoRsa = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.ReleaseSeq10Pub1.RawBytes,
                vectors.ReleaseSeq10Pub1.MlDsaBytes,
                ReadOnlySpan<byte>.Empty,
                WindowsStableExpectation,
                out _));
        Assert.IsTrue(
            exNoRsa.Kind is ApiV3SecurityFailureKind.MissingSignature
                or ApiV3SecurityFailureKind.InvalidSignature);

        var exNoMlDsa = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.ReleaseSeq10Pub1.RawBytes,
                ReadOnlySpan<byte>.Empty,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                WindowsStableExpectation,
                out _));
        Assert.IsTrue(
            exNoMlDsa.Kind is ApiV3SecurityFailureKind.MissingSignature
                or ApiV3SecurityFailureKind.InvalidSignature);
    }

    [TestMethod]
    public void RejectsRevokedSigningKey()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var ex = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.RevokedKeyManifest.RawBytes,
                vectors.RevokedKeyManifest.MlDsaBytes,
                vectors.RevokedKeyManifest.RsaBytes,
                WindowsStableExpectation,
                out _));

        Assert.AreEqual(ApiV3SecurityFailureKind.UntrustedOrRevokedKey, ex.Kind);
    }

    [TestMethod]
    public void RejectsExpiredManifest()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2028, 1, 1, 0, 0, 0, TimeSpan.Zero)));

        var ex = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.ReleaseSeq10Pub1.RawBytes,
                vectors.ReleaseSeq10Pub1.MlDsaBytes,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                WindowsStableExpectation,
                out _));

        Assert.AreEqual(ApiV3SecurityFailureKind.ManifestExpired, ex.Kind);
    }

    [TestMethod]
    public void RejectsTargetAndChannelMismatch()
    {
        var vectors = ApiV3TestFixtureLoader.Vectors;
        var verifier = new ManifestSignatureVerifier(
            vectors.CreateTrustStore(),
            new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        var exTarget = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.ReleaseSeq10Pub1.RawBytes,
                vectors.ReleaseSeq10Pub1.MlDsaBytes,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                new ManifestVerificationExpectation("stable", "linux", "x64", "tar-gz"),
                out _));
        Assert.AreEqual(ApiV3SecurityFailureKind.TargetMismatch, exTarget.Kind);

        var exChannel = Assert.Throws<ApiV3SecurityException>(() =>
            verifier.Verify(
                vectors.ReleaseSeq10Pub1.RawBytes,
                vectors.ReleaseSeq10Pub1.MlDsaBytes,
                vectors.ReleaseSeq10Pub1.RsaBytes,
                new ManifestVerificationExpectation("beta", "windows", "x64", "portable"),
                out _));
        Assert.AreEqual(ApiV3SecurityFailureKind.ChannelMismatch, exChannel.Kind);
    }

    [TestMethod]
    public void TrustStoreRejectsKeyIdNotMatchingSpkiSha256()
    {
        const string badJson =
            // language=JSON
            """
            {
              "keys": [
                {
                  "scheme": "ml-dsa-87",
                  "keyId": "0000000000000000000000000000000000000000000000000000000000000000",
                  "spkiBase64": "AQIDBA=="
                }
              ],
              "revokedKeyIds": []
            }
            """;

        Assert.Throws<InvalidDataException>(() => ApiV3TrustStore.FromJson(badJson));
    }
}