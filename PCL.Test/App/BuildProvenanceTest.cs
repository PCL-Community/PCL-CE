using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Essentials;

namespace PCL.Test.App;

[TestClass]
public sealed class BuildProvenanceTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow("PCL.Launcher")]
    [DataRow("PCL.Launcher.dll")]
    [DataRow("PCL.Launcher.Core.dll")]
    [DataRow("PCL.Core.dll")]
    public async Task ManifestRequiresEveryFileToBeReadableAndUnmodified(string file)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var executable = Path.Combine(directory.FullName, "renamed");

            string LocalPath(string name)
            {
                return name == "PCL.Launcher" ? executable : Path.Combine(directory.FullName, name);
            }

            var manifest = new StringBuilder();
            string[] files =
                ["PCL.Launcher", "PCL.Launcher.dll", "PCL.Launcher.Core.dll", "PCL.Core.dll"];
            foreach (var name in files)
            {
                var bytes = Encoding.UTF8.GetBytes(name);
                await File.WriteAllBytesAsync(
                    LocalPath(name),
                    bytes,
                    TestContext.CancellationToken);
                var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                manifest.AppendLine($"{hash}  linux-x64/{name}");
            }

            var checksums = manifest.ToString();

            Task<bool> Matches()
            {
                return BuildProvenance.MatchesManifestAsync(checksums, "linux-x64", executable);
            }

            Assert.IsTrue(await Matches());
            Assert.IsFalse(
                await BuildProvenance.MatchesManifestAsync(checksums, "linux-arm64", executable));

            var path = LocalPath(file);
            await File.WriteAllTextAsync(path, "modified", TestContext.CancellationToken);
            Assert.IsFalse(await Matches());
            File.Delete(path);
            Assert.IsFalse(await Matches());
            Directory.CreateDirectory(path);
            Assert.IsFalse(await Matches());
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [TestMethod]
    public async Task WindowsSingleFileRequiresOnlyTheSignedExecutableDigest()
    {
        var executable = Path.GetTempFileName();
        try
        {
            var bytes = "portable"u8.ToArray();
            await File.WriteAllBytesAsync(executable, bytes, TestContext.CancellationToken);
            var manifest =
                $"{Convert.ToHexStringLower(SHA256.HashData(bytes))}  win-arm64/PCL.Launcher.exe";
            Assert.IsTrue(
                await BuildProvenance.MatchesManifestAsync(manifest, "win-arm64", executable));
            Assert.IsFalse(
                await BuildProvenance.MatchesManifestAsync(manifest, "win-x64", executable));
            await File.WriteAllTextAsync(executable, "modified", TestContext.CancellationToken);
            Assert.IsFalse(
                await BuildProvenance.MatchesManifestAsync(manifest, "win-arm64", executable));
        }
        finally
        {
            File.Delete(executable);
        }
    }
}