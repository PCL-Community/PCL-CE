using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Composition;
using PCL.Views.Pages.Download;

namespace PCL.Test.Download;

[TestClass]
public sealed class LoaderPageRegistryTest
{
    [TestMethod]
    public void AddDownloadLoaders_RegistersAllModulesAndValidatesDiContainer()
    {
        var services = new ServiceCollection();
        services.AddDownloadLoaders();
        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true
            });

        var registry = provider.GetRequiredService<ILoaderPageRegistry>();

        foreach (var kind in Enum.GetValues<DownloadLoaderKind>())
        {
            var module = registry.Get(kind);
            Assert.AreEqual(kind, module.Kind);
            Assert.IsFalse(string.IsNullOrWhiteSpace(module.Metadata.TitleKey));
            Assert.IsFalse(string.IsNullOrWhiteSpace(module.Metadata.DescriptionKey));
            Assert.IsFalse(string.IsNullOrWhiteSpace(module.Metadata.LoadingKey));
            Assert.IsFalse(string.IsNullOrWhiteSpace(module.Metadata.WebsiteUrl));
            Assert.IsNotNull(module.GetListLoader());
            Assert.IsNotNull(module.CreatePresenter());
        }
    }

    [TestMethod]
    public void LoaderPageRegistry_RejectsDuplicateAndMissingKinds()
    {
        var services = new ServiceCollection();
        services.AddDownloadLoaders();
        using var provider = services.BuildServiceProvider();

        var optiModule = provider
            .GetRequiredService<ILoaderPageRegistry>()
            .Get(DownloadLoaderKind.OptiFine);

        Assert.ThrowsExactly<InvalidOperationException>(() =>
            _ = new LoaderPageRegistry([optiModule, optiModule]));

        var emptyRegistry = new LoaderPageRegistry([]);
        Assert.ThrowsExactly<KeyNotFoundException>(() =>
            _ = emptyRegistry.Get(DownloadLoaderKind.OptiFine));
    }
}
