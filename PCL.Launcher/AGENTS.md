# PCL.Launcher

- **启动**　从 [Program.Main](Program.cs) 跟进平台初始化、[服务装配](Composition/LauncherServiceRegistration.cs)、命令行提前退出和 `Lifecycle.OnInitialize()`。窗口初始化再看 [App.axaml.cs](App.axaml.cs) 和 [MainWindow](Views/MainWindow.axaml.cs)。
- **导航**　在 [Navigation/Catalog](Navigation/Catalog/) 找同组 `IPageModule`，对照 [SetupPageModule](Navigation/Catalog/SetupPageModule.cs) 核对页面 ID、父页面、默认项、可见条件及创建委托。新增模块还要加入 [PageCatalog](Navigation/PageCatalog.cs)。按创建委托的实际需要注册构造依赖，使用 `ActivatorUtilities.CreateInstance` 的视图本身无需重复注册。
- **页面**　配对检查 [Views](Views/) 和 [ViewModels](ViewModels/) 中的绑定与命令。动态文案参考 [LocalizedText](UI/Localization/LocalizedText.cs)，切换语言后检查显示。订阅和清理成对处理，验证离开页面再返回不会重复触发。
- **渲染器设置**　全局页和实例页共用 [RendererComboBoxHelper](UI/Controls/Inputs/RendererComboBoxHelper.cs)。平台会过滤选项，按选项的 `Tag` 读写配置，不能直接保存 `SelectedIndex`。实例值 `0` 表示跟随全局。
- **窗口快捷键**　修改 [KeyboardHandler](Views/Shell/KeyboardHandler.cs) 时检查长按、松开重按和窗口失焦后重按。需要抑制 Alt 系统菜单的平台应先处理 Alt，再过滤重复按键。
- **样式和资源**　启动器控件在 [UI/Controls](UI/Controls/)。从 [App.axaml](App.axaml) 跟进 `StyleInclude` 与资源字典，检查主题切换、窄窗口和较长译文下的换行与裁切。图标和方块图片的引用可用 [AssetUsageTest](../PCL.Core.Test/AssetUsageTest.cs) 检查。
- **自定义主页**　从 [PageLaunchRight](Views/Pages/Launch/PageLaunchRight.axaml.cs) 跟进格式识别。保持 [UI/Xaml](UI/Xaml/) 渲染器与[对应校验器](../PCL.Launcher.Core/Xaml/) 一致，分别检查支持的内容和应拒绝的输入。
