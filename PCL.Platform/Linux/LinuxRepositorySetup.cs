using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using PCL.Core.ApiV3;
using PCL.Core.Platform;

namespace PCL.Platform;

public static class LinuxRepositorySetup
{
    private const string State = "/var/lib/pcl-ce-repository";

    private const UnixFileMode PublicRead =
        UnixFileMode.UserRead
        | UnixFileMode.UserWrite
        | UnixFileMode.GroupRead
        | UnixFileMode.OtherRead;

    public static async Task<int> ConfigureAsync(string channel)
    {
        if (!OperatingSystem.IsLinux()
            || channel is not ("stable" or "beta" or "nightly")
            || Environment.ProcessPath != "/opt/pcl-ce/PCL.Launcher"
            || Environment.GetEnvironmentVariable("HOME") != State)
            return 2;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));

            await ConfigureSourceAsync(channel, timeout.Token);

            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync(ex.Message);
            return 1;
        }
    }

    internal static string KeyUrl(RepositoryPackage package)
    {
        var name = package.Repository == "apt" ? "key.gpg" : "key.asc";
        return $"{package.BaseUrl}/{name}?sha256={package.KeySha256}";
    }

    [SupportedOSPlatform("linux")]
    private static async Task ConfigureSourceAsync(string channel, CancellationToken token)
    {
        await using var exclusive = File.Open(
            Path.Combine(State, "lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None);

        var runner = new ExternalCommandRunner();
        var system = new LinuxSystemRepository(runner);

        var kind = (await File.ReadAllTextAsync("/opt/pcl-ce/.package-kind", token)).Trim();
        var apt = kind == "deb";

        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => throw new PlatformNotSupportedException()
        };

        using var client = new HttpClient(
            new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false
            });

        client.MaxResponseContentBufferSize = 2 * 1024 * 1024;
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", ApiV3Client.UserAgent);

        var api = new ApiV3Client(
            stateStore: new ApiV3StateStore(Path.Combine(State, "channels.json")),
            httpClientFactory: () => client);

        var verified = await api.GetVerifiedManifestAsync(
            channel,
            "linux",
            arch,
            "tar-gz",
            token);

        var package = verified.Release?.RepositoryPackages?
            .SingleOrDefault(x => x.Repository == (apt ? "apt" : "rpm"));

        if (verified.IsStale || package is null || !package.IsOfficialSource(api.Options))
            throw new InvalidDataException("No signed package available.");

        var current = await system.InspectAsync(kind, package, false, token);

        if (current.Action is not (RepositoryAction.Configure or RepositoryAction.SwitchChannel))
            throw new InvalidOperationException(
                "This source is already configured or managed externally.");

        var key = await client.GetByteArrayAsync(KeyUrl(package), token);

        if (Convert.ToHexStringLower(SHA256.HashData(key)) != package.KeySha256)
            throw new InvalidDataException("Repository key fingerprint mismatch.");

        var keyPath = LinuxSystemRepository.KeyPath(package);
        var source = LinuxSystemRepository.SourcePath(apt);

        var prior = File.Exists(source)
            ? await File.ReadAllBytesAsync(source, token)
            : null;

        if (prior is not null
            && LinuxSystemRepository.ReadChannel(Encoding.UTF8.GetString(prior)) is null)
            throw new InvalidOperationException("Another tool manages this source.");

        if (new FileInfo(source).LinkTarget is not null
            || new FileInfo(keyPath).LinkTarget is not null)
            throw new InvalidOperationException("Cannot manage a symbolic link.");

        var keyDirectory = Path.GetDirectoryName(keyPath)!;

        if (!Directory.Exists(keyDirectory))
        {
            Directory.CreateDirectory(keyDirectory);

            File.SetUnixFileMode(
                keyDirectory,
                PublicRead
                | UnixFileMode.UserExecute
                | UnixFileMode.GroupExecute
                | UnixFileMode.OtherExecute);
        }

        WritePublic(keyPath, key);
        WritePublic(source, Encoding.UTF8.GetBytes(LinuxSystemRepository.Source(package)));

        try
        {
            var result = apt
                ? await runner.RunAsync(
                    "/usr/bin/apt-get",
                    [
                        "-o", $"Dir::Etc::sourcelist={source}",
                        "-o", "Dir::Etc::sourceparts=-",
                        "-o", "APT::Get::List-Cleanup=0",
                        "-o", "APT::Update::Error-Mode=any",
                        "update"
                    ],
                    TimeSpan.FromMinutes(2),
                    token)
                : await runner.RunAsync(
                    "/usr/bin/dnf",
                    [
                        "-y",
                        $"--repo={package.RepoId}",
                        "makecache",
                        "--refresh"
                    ],
                    TimeSpan.FromMinutes(2),
                    token);

            if (!result.Succeeded || !await system.HasCandidateAsync(package, token))
                throw new InvalidOperationException(
                    $"Package unavailable. Restored the previous source.\n{result.StandardError}");
        }
        catch
        {
            if (prior is null)
                File.Delete(source);
            else
                WritePublic(source, prior);

            throw;
        }

        Console.WriteLine($"{package.PackageName} {channel} {package.PackageVersion}");
    }

    [SupportedOSPlatform("linux")]
    private static void WritePublic(string path, byte[] bytes)
    {
        var tmp = $"{path}.{Guid.NewGuid():N}";

        try
        {
            File.WriteAllBytes(tmp, bytes);
            File.SetUnixFileMode(tmp, PublicRead);
            File.Move(tmp, path, true);
        }
        finally
        {
            File.Delete(tmp);
        }
    }
}