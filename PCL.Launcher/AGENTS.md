# PCL.Launcher

本项目是启动器的主项目，负责应用入口、服务注册和页面导航，维护旧版界面的[视图](Views/)与[视图模型](ViewModels/)。

新增页面、控件和视图模型优先在 [PCL.Core.UI](../PCL.Core.UI/AGENTS.md) 中实现。主项目仅保留必须由应用入口或导航模块完成的注册与调用。确需在此新增代码时，遵循[旧项目中的例外处理](../AGENTS.md#旧项目中的例外处理)。

## 启动流程

[Program.Main](Program.cs) 完成平台初始化和[服务注册](Composition/LauncherServiceRegistration.cs)后处理命令行参数。若命令已处理，程序会在创建窗口前退出。若已进入 `Lifecycle.OnInitialize()`，再检查 [App](App.axaml.cs) 和[主窗口](Views/MainWindow.axaml.cs)的初始化过程。

## 页面注册与导航

参照 [SetupPageModule](Navigation/Catalog/SetupPageModule.cs) 在所属的[导航模块](Navigation/Catalog/)中声明页面标识、父子关系和可见条件。新增模块须在 [PageCatalog](Navigation/PageCatalog.cs) 中注册。创建视图所需的参数应由创建委托提供或由依赖注入容器解析。

## 数据绑定与界面交互

- 核对视图绑定与命令，及时解除事件订阅。离开页面再返回后，一次操作应只触发一次回调。
- 动态文本可参考 [LocalizedText](UI/Localization/LocalizedText.cs)。切换语言后，检查已打开的页面是否更新。
- 修改[控件](UI/Controls/)或样式时，核对 [App.axaml](App.axaml) 中的资源加载顺序，验证主题切换、窄窗口和长译文下的显示效果。修改图标、方块图片或提示控件的 `RelativeSetup` 后，运行[仓库检查](../tools/PCL.Checks/AGENTS.md)。
- 修改[快捷键](Views/Shell/KeyboardHandler.cs)时，验证长按、释放后再次按键及窗口重新获得焦点后的行为。若平台要求阻止 Alt 键唤起系统菜单，须先处理 Alt 键，再过滤重复按键事件。

## 配置值与界面选项

持久化配置应使用稳定的标识符。列表顺序可能因平台、语言或版本而变化，不能用显示文本或列表索引标识用户的选择。

- 渲染器选项的配置值由 [RendererComboBoxHelper](UI/Controls/Inputs/RendererComboBoxHelper.cs) 写入 `Tag`。全局配置直接存储枚举值，实例配置用 `0` 表示沿用全局设置，其余值为枚举值加一。修改时须与[启动时的解析规则](../PCL.Launcher.Core/Launch/GameRendererLaunch.cs)保持一致。
- [主页预设](Resources/homepage-presets.json)以 `id` 标识。调整顺序应保留原有选择。删除预设后，不得将旧标识符指向无关内容。修改标识符时，核对[旧配置迁移规则](../PCL.Core/App/HomepagePresetMigration.cs)和[预设查找逻辑](Views/Pages/Homepage/HomepagePresetCatalog.cs)。

## 自定义主页

[PageLaunchRight](Views/Pages/Launch/PageLaunchRight.axaml.cs) 负责识别主页格式。变更支持的 XAML 语法时，须保持[校验器](../PCL.Launcher.Core/Xaml/)与[渲染器](UI/Xaml/)的处理规则一致。分别验证合法输入能否正确渲染，以及受限输入能否在渲染前被拒绝。
