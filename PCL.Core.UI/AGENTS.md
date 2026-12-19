# PCL.Core.UI

- 面向 [PCL.Core 的接口](../PCL.Core/Platform/) 实现 Avalonia 服务。在 [AddAvaloniaUi](AvaloniaUiServiceRegistration.cs) 注册实现。[UiModuleFactory](UiModuleFactory.cs) 仅创建模块。启动器特有控件和页面样式见 [PCL.Launcher](../PCL.Launcher/AGENTS.md)。
- 使用 [IUiDispatcher](../PCL.Core/Platform/IUiDispatcher.cs) 切换 UI 线程。只排队用 `Post`，后续逻辑依赖结果时等待 `InvokeAsync`。考虑窗口已关闭或 UI 不可用的情况。弹窗行为可对照[异步弹窗测试](../PCL.Core.Test/UI/)。
- 通过 `IExternalCommandRunner` 执行外部命令，保持本项目独立于 `PCL.Platform`。边界由 [PlatformArchitectureTest](../PCL.Core.Test/Architecture/PlatformArchitectureTest.cs) 检查。
- [LocalizationBackend](Localization/LocalizationBackend.cs) 先合并基础字典，再用当前语言覆盖。改加载逻辑时检查早期启动、切换语言和缺译回退。资源源文件在 [PCL.Localization](../PCL.Localization/AGENTS.md)。
