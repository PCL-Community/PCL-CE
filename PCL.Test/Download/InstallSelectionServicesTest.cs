using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Composition;
using PCL.Core.Minecraft.Instance;
using PCL.Install.Selection;
using PCL.Views.Pages.Download;

namespace PCL.Test.Download;

[TestClass]
public sealed class InstallSelectionServicesTest
{
    [TestMethod]
    public void GameVersionNormalizer_NormalizesSpecialVersions()
    {
        IGameVersionNormalizer normalizer = new GameVersionNormalizer();
        Assert.AreEqual("20w14infinite", normalizer.Normalize("20w14∞"));
        Assert.AreEqual("1.16_combat-3", normalizer.Normalize("Combat Test 7c"));
        Assert.AreEqual("26.3", normalizer.Normalize("26.3"));
    }

    [TestMethod]
    public void CompFileCompatibilityFilter_FiltersSortsAndFormatsTitles()
    {
        ICompFileCompatibilityFilter filter =
            new CompFileCompatibilityFilter(new GameVersionNormalizer());
        var older = CreateCompFile(
            "api-old",
            "[1.20.1] Fabric API 0.91.0 build 1",
            new DateTime(2024, 1, 1),
            "1.20.1");
        var newer = CreateCompFile(
            "api-new",
            "Fabric API 0.92.2+1.20.1",
            new DateTime(2024, 6, 1),
            "1.20.1");
        var other = CreateCompFile(
            "api-121",
            "Fabric API 0.100.0",
            new DateTime(2024, 7, 1),
            "1.21");

        var matched = filter.FilterCompatible([older, newer, other], "1.20.1");
        Assert.AreSequenceEqual([newer, older], [.. matched]);
        Assert.AreEqual("0.92.2+1.20.1", filter.FormatSelectedFabricApi(newer, "1.20.1"));
        Assert.AreEqual("0.91.0.1", filter.FormatSelectedFabricApi(older, "1.20.1"));

        var optiFabric = CreateCompFile(
            "optifabric-1",
            "OptiFabric-v1.14.3.jar",
            new DateTime(2024, 5, 1),
            "1.20.1");
        Assert.AreEqual("1.14.3", filter.FormatOptiFabricTitle(optiFabric));
    }

    [TestMethod]
    public void AutoApiSelector_SelectsCompatibleApiOnceAndRespectsHandledFlags()
    {
        IAutoApiSelector selector = new AutoApiSelector(
            new CompFileCompatibilityFilter(new GameVersionNormalizer()));
        var apiFile = CreateCompFile(
            "api-1",
            "Fabric API 0.92.2",
            new DateTime(2024, 6, 1),
            "1.20.1");
        var selection = new InstallLoaderSelection { FabricVersion = "0.16.10" };
        var flags = new InstallLoaderAutoSelectFlags();

        var first = selector.TryAutoSelect("1.20.1", selection, flags, [apiFile], null, null);
        Assert.AreSequenceEqual([InstallLoaderKind.FabricApi], [.. first]);
        Assert.AreSame(apiFile, selection.FabricApi);
        Assert.IsTrue(flags.FabricApiHandled);

        // 用户手动清空后，不再自动重选
        selection.FabricApi = null;
        var second = selector.TryAutoSelect("1.20.1", selection, flags, [apiFile], null, null);
        Assert.IsEmpty(second);
        Assert.IsNull(selection.FabricApi);
    }

    [TestMethod]
    [DataRow("4.0.0 Production", "production")]
    [DataRow("4.0.0 Snapshot", "snapshot")]
    [DataRow("4.0.0", "production")]
    public void ExistingLabyMod_ResolvesVersionAndChannelSeparately(string installed, string channel)
    {
        var instance = new MinecraftInstance(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()));
        instance.ApplyCachedInfo(
            new MinecraftInstanceInfo { VanillaName = "1.20.1", HasLabyMod = true, LabyMod = installed },
            DateTime.UnixEpoch);
        var hydrator = new ExistingInstanceSelectionHydrator();
        var selection = new InstallLoaderSelection();
        hydrator.ApplyExistingLoaders(instance, selection, new InstallLoaderAutoSelectFlags());

        Assert.AreEqual("4.0.0", selection.LabyModVersion);
        Assert.AreEqual(channel, selection.LabyModChannel);

        var catalog = new JsonObject();
        foreach (var name in new[] { "production", "snapshot" })
            catalog[name] = new JsonObject
            {
                ["minecraftVersions"] = new JsonArray(new JsonObject { ["version"] = "1.20.1" }),
                ["labyModVersion"] = "4.0.0",
                ["commitReference"] = $"{name}-ref"
            };

        Assert.IsTrue(hydrator.TryResolveExistingLabyMod(instance, selection, catalog));
        Assert.AreEqual($"{channel}-ref", selection.LabyModCommitRef);
    }

    [TestMethod]
    public void InstanceDefaultNameGenerator_AppendsIncrementalSuffixOnCollision()
    {
        IInstanceDefaultNameGenerator generator = new InstanceDefaultNameGenerator();
        var selection = new InstallLoaderSelection
        {
            FabricVersion = "0.16.10+build.1"
        };

        var tempRoot = Path.Combine(
            Path.GetTempPath(),
            "pcl-test-default-name-" + Guid.NewGuid().ToString("N"));
        try
        {
            var versionsDir = Path.Combine(tempRoot, "versions");
            Directory.CreateDirectory(Path.Combine(versionsDir, "26.3-Fabric_0.16.10.1"));
            Directory.CreateDirectory(Path.Combine(versionsDir, "26.3-Fabric_0.16.10.1 (2)"));

            var generated = generator.Generate("26.3", selection, tempRoot);
            Assert.AreEqual("26.3-Fabric_0.16.10.1 (3)", generated);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, true);
        }
    }

    [TestMethod]
    public void AddInstallSelection_RegistersAll11CardModulesAndValidatesDiContainer()
    {
        var services = new ServiceCollection();
        services.AddDownloadLoaders();
        services.AddInstallSelection();
        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });

        Assert.IsNotNull(provider.GetRequiredService<IInstallLoaderSelectorFactory>());
        Assert.IsNotNull(provider.GetRequiredService<IExistingInstanceSelectionHydrator>());
        Assert.IsNotNull(provider.GetRequiredService<IInstanceLocalApiManager>());
        Assert.IsNotNull(provider.GetRequiredService<IInstanceDefaultNameGenerator>());

        var modules = provider
            .GetServices<IInstallLoaderCardModule>()
            .OrderBy(module => module.Metadata.DisplayOrder)
            .ToList();
        var expectedKinds = Enum.GetValues<InstallLoaderKind>();
        Assert.HasCount(expectedKinds.Length, modules);
        Assert.AreSequenceEqual(
            expectedKinds,
            [.. modules.Select(module => module.Metadata.Kind)]);
    }

    private static Comp.CompFile CreateCompFile(
        string id,
        string displayName,
        DateTime releaseDate,
        params string[] gameVersions)
    {
        var versions = new JsonArray();
        foreach (var version in gameVersions)
            versions.Add(version);

        return new Comp.CompFile(
            new JsonObject
            {
                ["FromCurseForge"] = false,
                ["Id"] = id,
                ["DisplayName"] = displayName,
                ["ReleaseDate"] = releaseDate,
                ["Status"] = 1,
                ["GameVersions"] = versions
            },
            Comp.CompType.Mod);
    }
}
