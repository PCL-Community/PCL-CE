using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCL.Core.ApiV3;

public sealed record RepositoryPackage(
    string Repository,
    string Arch,
    string File,
    string Sha256,
    string PackageName,
    string PackageVersion,
    string NativeArch,
    string BaseUrl,
    string Channel,
    string? Component,
    string? RepoId,
    string KeySha256,
    string[] Fingerprints,
    string[] PackageFingerprints,
    bool RequirePackageSig)
{
    public bool MatchesTarget(
        string channel,
        string arch,
        IReadOnlyDictionary<string, ApiV3ReleaseFile> files)
    {
        var apt = Repository == "apt";
        var expected = (Repository, arch) switch
        {
            ("apt", "x64") => "amd64",
            ("apt", "arm64") => "arm64",
            ("rpm", "x64") => "x86_64",
            ("rpm", "arm64") => "aarch64",
            _ => null
        };
        return Channel == channel
            && Arch == arch
            && expected is not null
            && NativeArch == expected
            && File is not null
            && files.TryGetValue(File, out var source)
            && source.Repository == Repository
            && source.Arch == Arch
            && source.Sha256 == Sha256
            && Regex.IsMatch(PackageName ?? "", @"\A[a-z0-9][a-z0-9.+_-]{0,127}\z")
            && Regex.IsMatch(PackageVersion ?? "", @"\A[0-9A-Za-z][0-9A-Za-z+~.:_-]{0,127}\z")
            && Regex.IsMatch(KeySha256 ?? "", @"\A[a-f0-9]{64}\z")
            && Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.UserInfo.Length == 0
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && uri.AbsoluteUri == BaseUrl
            && Fingerprints is { Length: > 0 }
            && PackageFingerprints is not null
            && Fingerprints
                .Concat(PackageFingerprints)
                .All(f => Regex.IsMatch(f ?? "", @"\A(?:[A-F0-9]{40}|[A-F0-9]{64})\z"))
            && (apt
                ? RepoId is null
                && !RequirePackageSig
                && PackageFingerprints.Length == 0
                && Regex.IsMatch(Component ?? "", @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,63}\z")
                : Component is null
                && (!RequirePackageSig || PackageFingerprints.Length > 0)
                && Regex.IsMatch(RepoId ?? "", @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,220}\z"));
    }

    public bool IsOfficialSource(ApiV3Options options)
    {
        return PackageName == "pcl-ce"
            && Channel is "stable" or "beta" or "nightly"
            && BaseUrl == options.BuildProjectUri(Repository == "apt" ? "deb" : "rpm").AbsoluteUri
            && (Repository == "apt"
                || (RequirePackageSig
                    && RepoId
                    == $"better-apiv3-{options.Organization}-{options.Project}-{Channel}"));
    }
}