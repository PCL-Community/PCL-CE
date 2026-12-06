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
        Assert.IsFalse(manifest.Paused);
        Assert.AreEqual(10, manifest.Deployment.Sequence);
        Assert.AreEqual(1, manifest.Deployment.PublicationSequence);
        Assert.AreEqual("2.15.0", manifest.Assets[0].Version.Name);
        Assert.AreEqual(21500, manifest.Assets[0].Version.Code);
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

        Assert.IsTrue(manifest.Paused);
        Assert.IsEmpty(manifest.Assets);
        Assert.AreEqual(11, manifest.Deployment.Sequence);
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