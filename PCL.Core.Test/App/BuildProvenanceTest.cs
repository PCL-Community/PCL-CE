using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Essentials;

namespace PCL.Core.Test.App;

[TestClass]
public sealed class BuildProvenanceTest
{
    [TestMethod]
    public async Task ManifestMatchesOnlyTheSelectedRuntimeAndUnmodifiedFiles()
    {
        const string hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var executable = Path.Combine(directory.FullName, "renamed");
            var manifest = $"{hash}  release.zip\n";
            foreach (
                var file in new[]
                {
                    "PCL.Launcher",
                    "PCL.Launcher.dll",
                    "PCL.Launcher.Core.dll",
                    "PCL.Core.dll"
                })
            {
                await File.WriteAllTextAsync(
                    file == "PCL.Launcher" ? executable : Path.Combine(directory.FullName, file),
                    "abc",
                    TestContext.CancellationToken);
                manifest += $"{hash}  linux-x64/{file}\n";
            }

            Assert.IsTrue(
                await BuildProvenance.MatchesManifestAsync(manifest, "linux-x64", executable));
            Assert.IsFalse(
                await BuildProvenance.MatchesManifestAsync(manifest, "linux-arm64", executable));
            await File.WriteAllTextAsync(
                Path.Combine(directory.FullName, "PCL.Launcher.dll"),
                "xyz",
                TestContext.CancellationToken);
            Assert.IsFalse(
                await BuildProvenance.MatchesManifestAsync(manifest, "linux-x64", executable));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    public TestContext TestContext { get; set; }
}