using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using static PCL.Test.ApiV3.ChannelFixture;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class ManifestSignatureVerifierTests
{
    [TestMethod]
    public void RequiresBothRootSignaturesAndIndependentChannelKeys()
    {
        var grant = Delegate([StablePolicy, NightlyPolicy]);
        var invalid = grant with
        {
            Signatures = [grant.Signatures[0]]
        };
        Assert.Throws<ApiV3SecurityException>(() => Trust(invalid));

        var changed = grant with
        {
            Payload = Delegate([StablePolicy]).Payload
        };
        Assert.Throws<ApiV3SecurityException>(() => Trust(changed));

        var shared = NightlyPolicy with
        {
            Keys = [Nightly.Keys[0], Stable.Keys[1]]
        };
        Assert.Throws<InvalidDataException>(() => Trust(Delegate([StablePolicy, shared])));

        var wrongId = Stable.Keys[0] with
        {
            KeyId = new string('0', 64)
        };
        var invalidPolicy = StablePolicy with
        {
            Keys = [wrongId, Stable.Keys[1]]
        };
        Assert.Throws<InvalidDataException>(() => Trust(Delegate([invalidPolicy])));
    }

    [TestMethod]
    public void ReleaseBuildRequiresAValidChannelDelegation()
    {
        var store = Trust(Delegate([StablePolicy], DateTimeOffset.MaxValue));
        store.RequireChannel("pcl-ce", "stable");
        Assert.Throws<ApiV3SecurityException>(() => store.RequireChannel("pcl-ce", "nightly"));
        var expired = Trust(Delegate([StablePolicy], DateTimeOffset.MinValue));
        Assert.Throws<ApiV3SecurityException>(() => expired.RequireChannel("pcl-ce", "stable"));
    }

    [TestMethod]
    public void RejectsMismatchedPurposeSignatureAndChannel()
    {
        var verifier = new ManifestSignatureVerifier(Trust(), new FakeTimeProvider(Now));
        var head = Head(Release);
        var valid = Stable.Sign(HeadType, head);
        var signatures = valid.Signatures;

        Reject(Stable.Sign(PolicyType, head), ApiV3SecurityFailureKind.InvalidManifestFormat);
        Reject(
            valid with
            {
                Signatures = [signatures[0]]
            },
            ApiV3SecurityFailureKind.MissingSignature);
        Reject(
            valid with
            {
                Signatures = [signatures[1], signatures[1]]
            },
            ApiV3SecurityFailureKind.UntrustedOrRevokedKey);
        Reject(Nightly.Sign(HeadType, head), ApiV3SecurityFailureKind.UntrustedOrRevokedKey);
        Reject(
            Stable.Sign(
                HeadType,
                head with
                {
                    Channel = "nightly"
                }),
            ApiV3SecurityFailureKind.ChannelMismatch);
        Reject(
            Stable.Sign(
                HeadType,
                head with
                {
                    PolicyVersion = 6
                }),
            ApiV3SecurityFailureKind.ChannelMismatch);
        Reject(
            valid with
            {
                Payload = Convert.ToBase64String(
                    Encode(
                        head with
                        {
                            Sequence = 11
                        }))
            },
            ApiV3SecurityFailureKind.InvalidSignature);
        foreach (
            var index in new[]
            {
                0,
                1
            })
        {
            var altered = signatures[..];
            var bytes = Convert.FromBase64String(altered[index].Sig);
            bytes[0] ^= 1;
            altered[index] = altered[index] with
            {
                Sig = Convert.ToBase64String(bytes)
            };
            Reject(
                valid with
                {
                    Signatures = altered
                },
                ApiV3SecurityFailureKind.InvalidSignature);
        }

        return;

        void Reject(DsseEnvelope envelope, ApiV3SecurityFailureKind failure)
        {
            var ex = Assert.Throws<ApiV3SecurityException>(() =>
                verifier.VerifyHead(Encode(envelope), "pcl-ce", "stable", out _));
            Assert.AreEqual(failure, ex.Kind);
        }
    }

    [TestMethod]
    public void RechecksDelegationAndHeadValidityOnEveryUse()
    {
        var clock = new FakeTimeProvider(Now);
        var verifier = new ManifestSignatureVerifier(
            Trust(Delegate([StablePolicy], Now.AddHours(1))),
            clock);
        var head = Head(Release);
        var envelope = Encode(Stable.Sign(HeadType, head));

        Assert.AreEqual(head, Read());
        clock.CurrentUtc = Now.AddTicks(-1);
        Assert.AreEqual(
            ApiV3SecurityFailureKind.ManifestExpired,
            Assert.Throws<ApiV3SecurityException>(Read).Kind);
        clock.CurrentUtc = Now.AddHours(1);
        Assert.AreEqual(
            ApiV3SecurityFailureKind.ManifestExpired,
            Assert.Throws<ApiV3SecurityException>(Read).Kind);
        return;

        ChannelHead Read()
        {
            return verifier.VerifyHead(envelope, "pcl-ce", "stable", out _);
        }
    }

    [TestMethod]
    [DataRow("2.15.0-nightly.gaaaaaaaaaaaa", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [DataRow("2.15.0.nightly.aaaaaaaaaaaa", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [DataRow("2.15-nightly.aaaaaaaaaaaa", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [DataRow("2.15.0-nightly.20261226.1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [DataRow("2.15.0-nightly.bbbbbbbbbbbb", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [DataRow("2.15.0-nightly.aaaaaaaaaaaa.1", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [DataRow("2.15.0-nightly.aaaaaaaaaaaa", "aaaaaaaaaaaa")]
    [DataRow("2.15.0-nightly.aaaaaaaaaaaa", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaX")]
    public void SignedNightlySuffixMustMatchExactlyTwelveLowercaseCommitDigits(
        string version,
        string commit)
    {
        var index = Release with
        {
            Channel = "nightly",
            ChannelId = NightlyPolicy.ChannelId,
            Version = version,
            Commit = commit
        };
        var error = Assert.Throws<ApiV3SecurityException>(() =>
            ManifestSignatureVerifier.VerifyIndex(
                Head(index),
                Encode(index),
                "windows",
                "x64",
                "portable"));
        Assert.AreEqual(ApiV3SecurityFailureKind.InvalidManifestFormat, error.Kind);
    }

    [TestMethod]
    public void AcceptsOnlyPatchesBoundToSelectedTarget()
    {
        var from = new string('f', 64);
        var patch = new ApiV3ManifestPatch
        {
            Name = $"{from}_{WindowsTarget.Sha256}.patch",
            Sha256 = new string('a', 64),
            BaseSha256 = from,
            TargetSha256 = WindowsTarget.Sha256,
            Size = 3,
            Urls = ["https://example.org/update.patch"]
        };
        var index = Release with
        {
            Targets =
            [
                WindowsTarget with
                {
                    Patches = [patch]
                }
            ]
        };
        var verified = ManifestSignatureVerifier.VerifyIndex(
            Head(index),
            Encode(index),
            "windows",
            "x64",
            "portable");
        Assert.AreEqual(from, verified.Patches[0].BaseSha256);

        var other = index with
        {
            Targets =
            [
                WindowsTarget with
                {
                    Patches =
                    [
                        patch with
                        {
                            TargetSha256 = from
                        }
                    ]
                }
            ]
        };
        Assert.Throws<ApiV3SecurityException>(() => ManifestSignatureVerifier.VerifyIndex(
            Head(other),
            Encode(other),
            "windows",
            "x64",
            "portable"));
    }

    [TestMethod]
    public void BindsIndexToExactBytesChannelTargetAndVersion()
    {
        var head = Head(Release);
        var bytes = Encode(Release);
        var success = ManifestSignatureVerifier.VerifyIndex(
            head,
            bytes,
            "windows",
            "x64",
            "portable");
        Assert.AreEqual("PCL.Launcher-win-x64.exe", success.AssetFileName);
        Assert.HasCount(2, success.Downloads);
        bytes[^2] ^= 1;
        Assert.AreEqual(
            ApiV3SecurityFailureKind.DigestMismatch,
            Assert.Throws<ApiV3SecurityException>(() =>
                    ManifestSignatureVerifier.VerifyIndex(
                        head,
                        bytes,
                        "windows",
                        "x64",
                        "portable"))
                .Kind);
        Assert.AreEqual(
            ApiV3SecurityFailureKind.TargetMismatch,
            Assert.Throws<ApiV3SecurityException>(() =>
                    ManifestSignatureVerifier.VerifyIndex(
                        head,
                        Encode(Release),
                        "windows",
                        "arm64",
                        "portable"))
                .Kind);

        Reject(
            Release with
            {
                ChannelId = NightlyPolicy.ChannelId
            });
        Reject(
            Release with
            {
                Version = "2.15.0-nightly.aaaaaaaaaaaa"
            });
        Reject(
            Release with
            {
                Targets = [WindowsTarget, WindowsTarget]
            });
        Reject(
            Release with
            {
                Targets =
                [
                    WindowsTarget with
                    {
                        Format = "zip"
                    }
                ]
            });
        Reject(
            Release with
            {
                Targets =
                [
                    WindowsTarget with
                    {
                        Mirrors = ["http://test.invalid/pkg"]
                    }
                ]
            });
        return;

        void Reject(ReleaseIndex index)
        {
            var signed = head with
            {
                Index = Head(index).Index
            };
            Assert.Throws<ApiV3SecurityException>(() =>
                ManifestSignatureVerifier.VerifyIndex(
                    signed,
                    Encode(index),
                    "windows",
                    "x64",
                    "portable"));
        }
    }
}