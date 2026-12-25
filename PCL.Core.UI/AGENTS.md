# PCL.Core.UI

本项目是新增视图、视图模型和控件的首选项目。视图负责布局与数据绑定，视图模型管理界面状态和交互命令，业务规则由 [PCL.Core](../PCL.Core/AGENTS.md) 实现。新界面不得反向引用启动器主项目或旧版业务层。

使用 Avalonia 实现 [PCL.Core 定义的界面服务接口](../PCL.Core/Platform/)。[UiModuleFactory](UiModuleFactory.cs) 创建界面模块，[AddAvaloniaUi](AvaloniaUiServiceRegistration.cs) 注册服务。

## UI 线程调度

通过 [IUiDispatcher](../PCL.Core/Platform/IUiDispatcher.cs) 将界面操作调度至 UI 线程。无需等待操作完成时使用 `Post`。后续逻辑依赖操作完成或其返回值时，使用 `await` 等待 `InvokeAsync`。

异步委托应返回 `Task`。使用 `InvokeAsync<Task>` 时，等待外层任务后，若返回的内部任务非空，还须等待它完成。示例见[异步调度诊断](https://docs.pclc.cc/ce/developers/diagnostics#pcl5003)。

应用开始退出后，[AvaloniaUiDispatcher](Threading/AvaloniaUiDispatcher.cs) 会跳过新提交的操作。此时 `InvokeAsync` 返回已完成的任务，泛型重载的任务结果为 `default(T)`。调用方不能仅凭任务已完成就认定委托已执行。

修改对话框逻辑时，应分别验证窗口已关闭、用户取消和对话框无法显示时的返回值及清理行为。相关用例见 [DialogServiceAsyncTest](../PCL.Test/UI/DialogServiceAsyncTest.cs) 和 [SystemDialogsAsyncTest](../PCL.Test/UI/SystemDialogsAsyncTest.cs)。

## 外部命令与程序集引用

外部命令统一通过 [IExternalCommandRunner](../PCL.Core/Platform/IExternalCommandRunner.cs) 执行。[编译规则 PCL1001](https://docs.pclc.cc/ce/developers/diagnostics#pcl1001)禁止直接创建进程、调用 `Process.Start` 或使用 `ProcessStartInfo`。读取当前进程信息不受此限制。

本项目不得直接引用 `PCL.Platform` 或旧版项目。修改引用后运行[仓库检查](../tools/PCL.Checks/AGENTS.md)，核对编译产物的直接依赖。

## 动画与主题资源

调整[动画调度](Animation/Core/AnimationService.cs)时，须分别验证启用和禁用动画时的行为。禁用动画后，控件应直接达到目标状态，组合动画仍应保持回调的执行顺序。

若颜色来自动态主题资源，动画结束后应通过 [ThemeResourceRestorer](Animation/ThemeResourceRestorer.cs) 恢复资源绑定。此时切换主题，确认控件颜色仍随主题更新。

## 语言资源加载

[LocalizationBackend](Localization/LocalizationBackend.cs) 先合并基础语言字典，再合并当前语言字典。查找资源时，当前语言中的同名条目优先。当前语言缺少该键时，使用基础语言中的条目。

修改加载逻辑后，验证启动初期能否读取基础语言资源、切换语言后已显示的文本能否更新，以及缺译时能否正确回退。字典维护规则见[本地化指南](../PCL.Localization/AGENTS.md)。
