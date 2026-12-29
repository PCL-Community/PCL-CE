using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Composition;
using PCL.Install.Selection;
using PCL.Views.Pages.Download;

namespace PCL.Test.Download;

[TestClass]
public sealed class InstallSelectionServicesTest
{
    [TestMethod]
    public async Task LoaderCardShowsTheSelectedLogoAndHidesItWhenCleared()
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var card = new InstallLoaderCard();
            const string source = "avares://PCL.Launcher/Assets/Images/Blocks/Fabric.png";
            card.SetLogo(source, 18d, new Thickness(0d, 0d, 7d, 0d));

            Assert.IsNotNull(card.Logo.Parent);
            Assert.IsTrue(card.Logo.IsVisible);
            Assert.AreEqual(source, card.Logo.Source);
            card.SetLogo(null, 18d, default);
            Assert.IsFalse(card.Logo.IsVisible);
        });
    }

    [TestMethod]
    public void GameVersionNormalizer_NormalizesSpecialVersions()
    {
        IGameVersionNormalizer normalizer = new GameVersionNormalizer();
        Assert.AreEqual("20w14infinite", normalizer.Normalize("20w14∞"));
        Assert.AreEqual("1.16_combat-3", normalizer.Normalize("Combat Test 7c"));
        Assert.AreEqual("26.3", normalizer.Normalize("26.3"));
    }

    [TestMethod]
    public void LatestApiUsesRawVersionsAndKeepsFirstMatchOnTies()
    {
        var filter = new CompFileCompatibilityFilter(new GameVersionNormalizer());
        var date = new DateTime(2026, 1, 1);
        var first = CreateCompFile("first", "First", date, "1.16");
        first.RawGameVersions.Add("Combat Test 7c");
        var second = CreateCompFile("second", "Second", date, "1.16_combat-3");
        var other = CreateCompFile("other", "Other", date.AddDays(1), "1.20");
        Comp.CompFile[] files = [first, other, second];

        Assert.IsTrue(filter.HasCompatible(files, "1.16_combat-3"));
        Assert.AreSame(first, filter.FindLatest(files, "1.16_combat-3"));
        Assert.IsFalse(filter.HasCompatible(files, "1.21"));
        Assert.IsNull(filter.FindLatest(files, "1.21"));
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
        var selection = new InstallLoaderSelection
        {
            FabricVersion = "0.16.10"
        };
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