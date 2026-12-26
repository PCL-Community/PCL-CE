using Microsoft.Extensions.DependencyInjection;
using PCL.Download.Loaders;
using PCL.Views.Pages.Download;

namespace PCL.Composition;

/// <summary>注册下载页与安装选择器所需的加载器领域服务、UI 模块与注册表。</summary>
public static class DownloadLoaderServiceRegistration
{
    public static IServiceCollection AddDownloadLoaders(this IServiceCollection services)
    {
        // 核心领域服务（无 UI 依赖）
        services.AddSingleton<IMcReleaseVersionParser, McReleaseVersionParser>();
        services.AddSingleton<IOptiFineOfficialLinkFetcher, OptiFineOfficialLinkFetcher>();
        services.AddSingleton<IOptiFineDownloadUrlResolver, OptiFineDownloadUrlResolver>();

        services.AddSingleton<ILoaderVersionGrouper<GameDownload.DlOptiFineListEntry>, OptiFineVersionGrouper>();
        services.AddSingleton<ILoaderVersionGrouper<GameDownload.DlLiteLoaderListEntry>, LiteLoaderVersionGrouper>();
        services.AddSingleton<ILoaderVersionGrouper<GameDownload.DlNeoForgeListEntry>>(
            _ => new MinecraftVersionGrouper<GameDownload.DlNeoForgeListEntry>(entry => entry.Inherit));
        services.AddSingleton<ILoaderVersionGrouper<GameDownload.DlCleanroomListEntry>>(
            _ => new MinecraftVersionGrouper<GameDownload.DlCleanroomListEntry>(entry => entry.Inherit));

        services.AddSingleton<ILoaderFeaturedSelector<GameDownload.DlForgeVersionEntry>, ForgeFeaturedSelector>();
        services.AddSingleton<ILoaderFeaturedSelector<GameDownload.DlNeoForgeListEntry>, NeoForgeFeaturedSelector>();

        services.AddSingleton<ILoaderInstallerSpecProvider<GameDownload.DlOptiFineListEntry>, OptiFineInstallerSpecProvider>();
        services.AddSingleton<ILoaderInstallerSpecProvider<GameDownload.DlForgeVersionEntry>, ForgeInstallerSpecProvider>();
        services.AddSingleton<ILoaderInstallerSpecProvider<GameDownload.DlNeoForgeListEntry>, NeoForgeInstallerSpecProvider>();
        services.AddSingleton<ILoaderInstallerSpecProvider<GameDownload.DlCleanroomListEntry>, CleanroomInstallerSpecProvider>();
        services.AddSingleton<ILoaderInstallerSpecProvider<GameDownload.DlLiteLoaderListEntry>, LiteLoaderInstallerSpecProvider>();
        services.AddSingleton<ILoaderInstallerSpecProvider<FabricInstallerEntry>, FabricInstallerSpecProvider>();
        services.AddSingleton<ILoaderInstallerSpecProvider<LabyModChannelEntry>, LabyModInstallerSpecProvider>();

        services.AddSingleton<ILoaderEntryFormatter<GameDownload.DlOptiFineListEntry>, OptiFineEntryFormatter>();
        services.AddSingleton<ILoaderEntryFormatter<GameDownload.DlForgeVersionEntry>, ForgeEntryFormatter>();
        services.AddSingleton<ILoaderEntryFormatter<GameDownload.DlNeoForgeListEntry>, NeoForgeEntryFormatter>();
        services.AddSingleton<ILoaderEntryFormatter<GameDownload.DlCleanroomListEntry>, CleanroomEntryFormatter>();
        services.AddSingleton<ILoaderEntryFormatter<GameDownload.DlLiteLoaderListEntry>, LiteLoaderEntryFormatter>();
        services.AddSingleton<ILoaderEntryFormatter<FabricInstallerEntry>, FabricEntryFormatter>();
        services.AddSingleton<ILoaderEntryFormatter<LabyModChannelEntry>, LabyModEntryFormatter>();

        // UI 公共服务
        services.AddSingleton<ILoaderInstallerSaver, LoaderInstallerSaver>();
        services.AddSingleton<ILoaderRowFactory, LoaderRowFactory>();

        // 各加载器下载子页模块（按开闭原则增量注册）
        services.AddSingleton<ILoaderPageModule, OptiFineLoaderModule>();
        services.AddSingleton<ILoaderPageModule, ForgeLoaderModule>();
        services.AddSingleton<ILoaderPageModule, NeoForgeLoaderModule>();
        services.AddSingleton<ILoaderPageModule, CleanroomLoaderModule>();
        services.AddSingleton<ILoaderPageModule>(sp => new FabricLoaderModule(
            false,
            sp.GetRequiredService<ILoaderEntryFormatter<FabricInstallerEntry>>(),
            sp.GetRequiredService<ILoaderInstallerSpecProvider<FabricInstallerEntry>>(),
            sp.GetRequiredService<ILoaderInstallerSaver>(),
            sp.GetRequiredService<ILoaderRowFactory>()));
        services.AddSingleton<ILoaderPageModule>(sp => new FabricLoaderModule(
            true,
            sp.GetRequiredService<ILoaderEntryFormatter<FabricInstallerEntry>>(),
            sp.GetRequiredService<ILoaderInstallerSpecProvider<FabricInstallerEntry>>(),
            sp.GetRequiredService<ILoaderInstallerSaver>(),
            sp.GetRequiredService<ILoaderRowFactory>()));
        services.AddSingleton<ILoaderPageModule, LabyModLoaderModule>();
        services.AddSingleton<ILoaderPageModule, LiteLoaderModule>();

        services.AddSingleton<ILoaderPageRegistry, LoaderPageRegistry>();
        return services;
    }
}
