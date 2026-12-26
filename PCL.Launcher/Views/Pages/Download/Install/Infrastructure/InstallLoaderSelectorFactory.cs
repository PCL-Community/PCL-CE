using Avalonia.Controls;
using Microsoft.Extensions.DependencyInjection;
using PCL.Composition;
using PCL.Install.Selection;

namespace PCL.Views.Pages.Download;

/// <summary>由 DI 装配全部卡片模块与领域服务，按需创建 <see cref="InstallLoaderSelector" />。</summary>
internal sealed class InstallLoaderSelectorFactory(
    IEnumerable<IInstallLoaderCardModule> cardModules,
    ILoaderCompatibilityEvaluator compatibility,
    IAutoApiSelector autoApiSelector,
    IExistingInstanceSelectionHydrator hydrator) : IInstallLoaderSelectorFactory
{
    private static readonly Lazy<IInstallLoaderSelectorFactory> DefaultInstance = new(() =>
    {
        var services = new ServiceCollection();
        services.AddDownloadLoaders();
        services.AddInstallSelection();
        return services.BuildServiceProvider().GetRequiredService<IInstallLoaderSelectorFactory>();
    });

    private readonly IReadOnlyList<IInstallLoaderCardModule> _orderedModules =
        [.. cardModules.OrderBy(module => module.Metadata.DisplayOrder)];

    public static IInstallLoaderSelectorFactory CreateDefault() => DefaultInstance.Value;

    public InstallLoaderSelector Create(
        StackPanel host,
        Action onChanged,
        InstallLoaderSelection? selection = null)
    {
        return new InstallLoaderSelector(
            host,
            onChanged,
            _orderedModules,
            compatibility,
            autoApiSelector,
            hydrator,
            new ForgeVersionLoaderController(),
            selection);
    }
}
