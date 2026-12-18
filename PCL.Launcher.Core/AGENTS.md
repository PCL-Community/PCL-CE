# PCL.Launcher.Core

- **启动游戏**　[GameLaunch](Launch/Core.cs) 是分部类。Java 选择、JVM 参数、游戏参数和进程启动分别看 [Java.cs](Launch/Java.cs)、[ArgumentsJvm.cs](Launch/ArgumentsJvm.cs)、[ArgumentsGame.cs](Launch/ArgumentsGame.cs) 和 [Run.cs](Launch/Run.cs)。路径优先用 [LauncherPaths](LauncherPaths.cs) 与 `Path.Combine`，各目录属性的末尾分隔符约定不同。
- **GPU 与渲染器**　用 [GpuPreferenceSettings](Launch/GpuPreferenceSettings.cs) 区分平台不支持、沿用平台默认值和用户显式设置。[GameRendererLaunch](Launch/GameRendererLaunch.cs) 统一解析全局与实例配置。下载支持文件、构造 JVM 参数和设置进程环境时复用本次启动的渲染器快照，确保所有退出路径都调用 `EndLaunch()`。
- **下载**　版本列表和补全文件清单看 [GameDownload](Download/Core.cs)，实际传输看 [Network/Downloader](Network/Downloader/)，请求入口看 [NetFacade](Network/Facade/NetFacade.cs)。修改下载流程时核对取消、重试、文件校验和临时文件清理。
- **安装及整合包**　从 [McInstallRequest](Download/McInstallRequest.cs) 跟进 [McInstallPipeline](Install/McInstallPipeline.cs) 的组合校验和任务创建。格式解析见 [Modpack](Modpack/)。调整文件写入时同步检查 [McInstallRecovery](Install/McInstallRecovery.cs) 的会话记录、备份与回滚，确保失败或取消后保留原实例文件。
- **界面交互**　业务层通过 [Ui](Ui/) 中的接口请求交互，例如 `ILaunchUi`。具体实现由 [UiServiceRegistration](../PCL.Launcher/Composition/UiServiceRegistration.cs) 连接到启动器。保持本项目只引用 `PCL.Core` 这一内部项目，系统差异交给平台服务。
