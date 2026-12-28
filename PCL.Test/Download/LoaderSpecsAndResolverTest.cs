using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Download.Loaders;

namespace PCL.Test.Download;

[TestClass]
public sealed class LoaderSpecsAndResolverTest
{
    [TestMethod]
    public void OptiFineDownloadUrlResolver_ResolvesMirrorAndOfficialLinkWithFallback()
    {
        var entry = new GameDownload.DlOptiFineListEntry(
            displayName: "26.2 K2 pre5",
            isPreview: true,
            nameFile: "preview_OptiFine_26.2_HD_U_K2_pre5.jar",
            inherit: "26.2");

        double reportedProgress = 0d;
        IOptiFineDownloadUrlResolver resolver = new OptiFineDownloadUrlResolver(
            new FakeOptiFineLinkFetcher(_ => "downloadx?f=preview_OptiFine_26.2_HD_U_K2_pre5.jar&x=abc"));
        var urls = resolver.Resolve(entry, progress => reportedProgress = progress);

        Assert.AreSequenceEqual(
            [
                "https://bmclapi2.bangbang93.com/optifine/26.2/HD_U_K2/pre5",
                "https://optifine.net/downloadx?f=preview_OptiFine_26.2_HD_U_K2_pre5.jar&x=abc"
            ],
            [.. urls]);
        Assert.AreEqual(0.8d, reportedProgress);

        IOptiFineDownloadUrlResolver failingResolver = new OptiFineDownloadUrlResolver(
            new FakeOptiFineLinkFetcher(_ => throw new InvalidOperationException("network down")));
        var fallbackUrls = failingResolver.Resolve(entry);
        Assert.AreSequenceEqual(
            ["https://bmclapi2.bangbang93.com/optifine/26.2/HD_U_K2/pre5"],
            [.. fallbackUrls]);
    }

    [TestMethod]
    public void SpecProviders_ProduceExpectedInstallerSpecsAndChangelogUrls()
    {
        var resolver = new OptiFineDownloadUrlResolver(new FakeOptiFineLinkFetcher(_ => null));
        ILoaderInstallerSpecProvider<GameDownload.DlOptiFineListEntry> optiSpecs =
            new OptiFineInstallerSpecProvider(resolver);
        var optiRelease = new GameDownload.DlOptiFineListEntry(
            displayName: "26.3 K3",
            isPreview: false,
            nameFile: "OptiFine_26.3_HD_U_K3.jar",
            inherit: "26.3");
        var optiSpec = optiSpecs.GetInstallerSpec(optiRelease);
        Assert.IsNotNull(optiSpec);
        Assert.IsTrue(optiSpec.UsesDynamicResolution);
        Assert.AreEqual("OptiFine_26.3_HD_U_K3.jar", optiSpec.FileName);
        Assert.AreEqual(
            "https://optifine.net/changelog?f=OptiFine_26.3_HD_U_K3.jar",
            optiSpecs.GetChangelogUrl(optiRelease));

        ILoaderInstallerSpecProvider<FabricInstallerEntry> fabricSpecs =
            new FabricInstallerSpecProvider();
        var fabricSpec = fabricSpecs.GetInstallerSpec(
            new FabricInstallerEntry(
                "1.0.1+build.1",
                "https://maven.fabricmc.net/net/fabricmc/fabric-installer/1.0.1/fabric-installer-1.0.1.jar",
                true,
                false));
        Assert.IsNotNull(fabricSpec);
        Assert.AreEqual("fabric-installer-1.0.1.jar", fabricSpec.FileName);
        Assert.AreEqual("Download.Version.Installer.Fabric.Filter", fabricSpec.FilterKey);

        ILoaderInstallerSpecProvider<LabyModChannelEntry> labySpecs =
            new LabyModInstallerSpecProvider();
        var labySpec = labySpecs.GetInstallerSpec(new LabyModChannelEntry("4.2.0", true));
        Assert.IsNotNull(labySpec);
        Assert.AreEqual("LabyMod4SnapshotInstaller.jar", labySpec.FileName);
        Assert.AreEqual(
            "https://releases.labymod.net/api/v1/installer/snapshot/java",
            labySpec.StaticUrls![0]);
    }

    private sealed class FakeOptiFineLinkFetcher(Func<string, string?> handler)
        : IOptiFineOfficialLinkFetcher
    {
        public string? FetchDownloadPath(string nameFile) => handler(nameFile);
    }
}
