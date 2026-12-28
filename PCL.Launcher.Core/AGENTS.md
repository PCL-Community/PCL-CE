# PCL.Launcher.Core

本项目维护旧版业务模型及游戏启动、下载、安装和整合包处理流程。新增模型和业务规则优先在 [PCL.Core](../PCL.Core/AGENTS.md) 中实现，由现有流程调用。确需在此新增代码时，遵循[旧项目中的例外处理](../AGENTS.md#旧项目中的例外处理)。

本项目在解决方案内的运行时依赖仅限于 `PCL.Core`。通过平台服务处理系统差异。根据[平台访问规则](https://docs.pclc.cc/ce/developers/diagnostics#pcl1002)，不得直接判断操作系统、使用 `PlatformKind` 或声明原生接口。若需要按平台选择依赖包，复用 [EasyTierPlatform](../PCL.Core/Link/Scaffolding/EasyTier/EasyTierPlatform.cs) 等已有的解析逻辑。通过 [Ui](Ui/) 中的接口请求用户交互，具体实现由[启动器](../PCL.Launcher/Composition/UiServiceRegistration.cs)注册。

## 游戏启动

[GameLaunch](Launch/Core.cs) 的各阶段分布在不同的分部类文件中，主要包括 [Java 环境选择](Launch/Java.cs)、[JVM 参数](Launch/ArgumentsJvm.cs)、[游戏参数](Launch/ArgumentsGame.cs)与[进程创建](Launch/Run.cs)。涉及登录信息或启动参数的日志，应通过 [LogFilter](Ui/LogFilter.cs) 隐去用户名和访问令牌等敏感信息。不得将含有凭据的原始命令行写入日志。

目录路径由 [LauncherPaths](LauncherPaths.cs) 提供。各属性对末尾目录分隔符的处理不完全一致，组合路径时应使用 `Path.Combine`。

[GPU 偏好](Launch/GpuPreferenceSettings.cs)仅在平台支持时生效。用户未设置时采用平台默认值，显式关闭时保留用户的选择。

[GameRendererLaunch](Launch/GameRendererLaunch.cs) 在启动开始时确定当前实例使用的渲染器。下载支持文件、构造 JVM 参数和设置进程环境变量时须使用相同的结果。`BeginLaunch` 与 `EndLaunch` 应成对调用，在 `finally` 中清除状态，避免失败或取消影响后续启动。

## 任务状态与异常处理

[加载器](Loading/LoadingContracts.cs)用 `LoadState` 表示任务状态，用 `LoadingState` 控制界面显示。判断任务是否成功、失败或取消时，以任务状态为准。

修改 [LoaderTask](Loading/LoaderTask.cs) 时，应区分用户取消与任务重新启动。旧任务退出时不得覆盖新任务的状态。对于已通过 `UserAlreadyNotifiedException` 标记的错误，上层应避免重复提示或记录。

## 下载与安装恢复

[GameDownload](Download/Core.cs) 负责获取版本列表并确定待补全的文件。[NetFacade](Network/Facade/NetFacade.cs) 提供网络请求接口，[下载器](Network/Downloader/)负责文件传输。修改下载流程时，应检查失败重试、取消响应、文件完整性校验及临时文件清理。

[McInstallRequest](Download/McInstallRequest.cs) 描述安装选项，[McInstallPipeline](Install/McInstallPipeline.cs) 校验选项之间的兼容性并创建安装任务。各类整合包的格式解析见 [Modpack](Modpack/)。

调整文件写入顺序时，核对 [McInstallRecovery](Install/McInstallRecovery.cs) 记录目录初始状态、登记新增路径和备份实例文件的时机。分别验证全新安装与覆盖安装。安装失败或取消后，回滚范围应限于本次安装涉及的路径，并恢复被覆盖的原有文件。
