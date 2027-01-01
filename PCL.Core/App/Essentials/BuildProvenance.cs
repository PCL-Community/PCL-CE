using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.IO.Net.Http;
using PCL.Core.Utils.OS;

namespace PCL.Core.App.Essentials;

internal static class BuildProvenance
{
    // 注意：把这个常量改成 false 就可以关掉检测，但是我不建议任何人关掉它
    // 为啥呢？因为这个检测不会因为你们 patch download 就自爆，
    // 只是检测到程序不是官方构建版之后关掉 Sentry 回报，以此减少我们的统计压力
    // 如果你正在制作 PCL-CE 的 fork 而不是进行二进制修补，你可以放心关闭、忽略甚至移除此功能，
    // 因为通过代码构建的 PCL-CE 或其 fork 一般不会带有我们的 Sentry 汇报端点，此功能就无用了
    public const bool Enabled = true;

    // 如果你在做 PCL-CE fork 并且有自己的 Sentry，记得改掉这里的地址！
    private const string ReleaseUrl = "https://github.com/PCL-Community/PCL-CE/releases/download/v";
    private static readonly TimeSpan _RequestTimeout = TimeSpan.FromSeconds(8);

    public static async Task<bool> IsTrustedAsync()
    {
#pragma warning disable CS0162
        if (!Enabled) return true;
#pragma warning restore CS0162
        if (Basics.Metadata.Version.BranchCode != 0) return true;
        string manifest;
        try
        {
            var version = Uri.EscapeDataString(Basics.VersionName);
            using var source = new CancellationTokenSource(_RequestTimeout);
            using var response = await HttpRequest
                .Create($"{ReleaseUrl}{version}/SHA256SUMS.launcher")
                .SendAsync(retryTimes: 1, cancellationToken: source.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            manifest = await response.AsStringAsync(source.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return true;
        }

        var os = EnvironmentInterop.GetCurrentOsName();
        if (os == "windows") os = "win";
        var rid = $"{os}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}";
        return await MatchesManifestAsync(manifest, rid, Basics.ExecutablePath)
            .ConfigureAwait(false);
    }

    internal static async Task<bool> MatchesManifestAsync(
        string manifest,
        string rid,
        string executable)
    {
        var directory = Path.GetDirectoryName(executable)!;
        var host = rid.StartsWith("win-", StringComparison.Ordinal)
            ? "PCL.Launcher.exe"
            : "PCL.Launcher";
        string[] files = host == "PCL.Launcher.exe"
            ? [host]
            : [host, "PCL.Launcher.dll", "PCL.Launcher.Core.dll", "PCL.Core.dll"];
        var lines = manifest.Split('\n', StringSplitOptions.TrimEntries);
        foreach (var file in files)
        {
            var suffix = $"  {rid}/{file}";
            var line = Array.Find(
                lines,
                item =>
                    item.Length == 64 + suffix.Length
                    && item.EndsWith(suffix, StringComparison.Ordinal));
            if (line is null) return false;

            var path = file == host ? executable : Path.Combine(directory, file);
            try
            {
                await using var stream = File.OpenRead(path);
                var hash = await SHA256.HashDataAsync(stream).ConfigureAwait(false);
                if (!line.StartsWith(Convert.ToHexString(hash), StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        return true;
    }
}