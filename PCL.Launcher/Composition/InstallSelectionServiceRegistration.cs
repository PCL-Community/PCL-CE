using Microsoft.Extensions.DependencyInjection;
using PCL.Install.Selection;
using PCL.Views.Pages.Download;

namespace PCL.Composition;

/// <summary>注册安装配置页与实例修改页所需的领域服务、11 个加载器卡片模块与选择器工厂。</summary>
public static class InstallSelectionServiceRegistration
{
    public static IServiceCollection AddInstallSelection(this IServiceCollection services)
    {
        // 核心领域服务（无 UI 依赖）
        services.AddSingleton<IGameVersionNormalizer, GameVersionNormalizer>();
        services.AddSingleton<ICompFileCompatibilityFilter, CompFileCompatibilityFilter>();
        services.AddSingleton<ILoaderCompatibilityEvaluator, LoaderCompatibilityEvaluator>();
        services.AddSingleton<IAutoApiSelector, AutoApiSelector>();
        services.AddSingleton<IExistingInstanceSelectionHydrator, ExistingInstanceSelectionHydrator>();
        services.AddSingleton<IInstanceLocalApiManager, InstanceLocalApiManager>();
        services.AddSingleton<IInstanceDefaultNameGenerator, InstanceDefaultNameGenerator>();

        // UI 基础设施与 11 个卡片模块
        services.AddSingleton<IInstallLoaderItemFactory, InstallLoaderItemFactory>();
        services.AddSingleton<IInstallLoaderCardModule, ForgeCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, CleanroomCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, NeoForgeCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, FabricCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, LegacyFabricCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, FabricApiCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, LegacyFabricApiCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, LabyModCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, OptiFineCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, OptiFabricCardModule>();
        services.AddSingleton<IInstallLoaderCardModule, LiteLoaderCardModule>();

        services.AddSingleton<IInstallLoaderSelectorFactory, InstallLoaderSelectorFactory>();
        return services;
    }
}
