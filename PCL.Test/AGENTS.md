# PCL.Test

本项目使用 MSTest，集中维护整个解决方案的测试用例、测试替身和共用测试工具。新增测试按被测功能归类。

## 测试范围与断言

单元测试应能稳定检出容易被忽略的回归。设计用例时，先明确触发条件和调用方可观察的结果，再选择输入和断言。

- 直接调用被测代码，验证返回值、状态变化或副作用。涉及失败和取消时，应检查数据是否完整、资源是否释放。
- 修复缺陷时，优先复用或扩展已有用例。尽可能验证同一用例在修复前失败、修复后通过。仅能在真实窗口或特定设备上复现的问题，应记录复现步骤、预期结果与实际结果。
- 仅覆盖仍需保留的行为。不得为已删除或即将删除的功能编写测试，也不得仅为提高覆盖率而重复已有用例。
- 单元测试不承担冒烟测试、构建验证或依赖检查。项目级架构检查、格式检查和源码扫描应由静态分析工具、CI 或代码审查完成。
- 调整或删除已有测试时，说明原用例验证的行为、调整原因及后续验证方式。不得以跳过失败用例或放宽断言的方式掩盖缺陷。

## 测试隔离与可重复性

仅对外部依赖使用测试替身。时间、随机数或执行顺序会影响结果时，应在测试中控制这些因素。异步测试应等待任务完成或明确的同步信号，避免用固定延时推断执行进度。

涉及文件操作的用例应各自使用独立的临时目录，并确保测试失败时仍能清理。修改进程级共享状态的用例须标注 `[DoNotParallelize]`，并在清理阶段恢复原状态。初始化与清理可参考 [ApplicationRuntimeTest](Platform/ApplicationRuntimeTest.cs)。替换服务时可复用 [TestServiceProvider](TestServiceProvider.cs)。

单元测试不得依赖外网。已有的联网集成测试由 [IntegrationTestGate](IntegrationTestGate.cs) 控制，默认跳过。确需执行时，将环境变量 `PCL_TEST_NETWORK=1` 的作用范围限定在本次测试进程内。

## 静态检查与行为测试

[分析器](../PCL.Analyzers/AGENTS.md)和[源生成器](../PCL.SourceGenerators/AGENTS.md)检查代码中的调用与声明。[仓库检查工具](../tools/PCL.Checks/AGENTS.md)检查程序集引用、平台服务注册和资源一致性。

测试编译诊断时，使用独立的 C# 片段验证违规代码触发的诊断编号和报错位置，并确认合法写法不会误报。

测试文件系统和缓存时，只检查本用例产生的数据。缓存过期测试使用可控时钟，SQLite 用例应先释放服务，再清理本用例的连接池和临时目录。并发用例应能区分操作交错与串行执行，超时仅用于限制等待时长。

## 按范围运行测试

从仓库根目录执行以下命令，按需替换 `--filter` 的参数。Debug 与 CI 配置共用测试输出目录，切换配置后须重新构建，以免运行上一次构建的程序集。

```sh
dotnet test PCL.Test/PCL.Test.csproj -c Debug --filter "FullyQualifiedName~PCL.Test.Analyzers" -- RunConfiguration.TreatNoTestsAsError=true
```

| 验证范围                                                                           | 筛选条件                                       |
|------------------------------------------------------------------------------------|------------------------------------------------|
| [分析器和源生成器的诊断行为](Architecture/)                                        | `FullyQualifiedName~PCL.Test.Analyzers`        |
| [缓存过期和读写](IO/Storage/Cache/)、[哈希缓存](Hash/HashCacheTest.cs)             | `FullyQualifiedName~Cache`                     |
| [系统服务与平台能力](Platform/)                                                    | `FullyQualifiedName~PCL.Test.Platform.`        |
| [渲染器选择](Launch/GameRendererLaunchTest.cs)                                     | `FullyQualifiedName~GameRendererLaunchTest`    |
| [GPU 偏好设置](Launch/GpuPreferenceSettingsTest.cs)                                | `FullyQualifiedName~GpuPreference`             |
| [加密配置恢复](App/Configuration/Storage/FileConfigStorageTest.cs)                 | `FullyQualifiedName~FileConfigStorageTest`     |
| [密钥迁移与重试](Utils/Secret/EncryptHelperKeyTest.cs)                             | `FullyQualifiedName~EncryptHelperKeyTest`      |
| [页面导航与视图创建](Navigation/)                                                  | `FullyQualifiedName~PCL.Test.Navigation.`      |
| [语言别名与字体选择](LocalizationTest.cs)、缺译回退                                | `FullyQualifiedName~Localization`              |
| [自定义主页校验](XamlSecurityValidatorTest.cs)与[渲染](RuntimeXamlRendererTest.cs) | `FullyQualifiedName~Xaml`                      |
| [对话框与界面交互](UI/)                                                            | `FullyQualifiedName~PCL.Test.UI.`              |
| [动画时序与状态变化](Animation/)                                                   | `FullyQualifiedName~PCL.Test.Animation.`       |
| [事件发布与订阅](App/EventBus/EventBusServiceTest.cs)                              | `FullyQualifiedName~EventBusServiceTest`       |
| [主页预设与选择规则](HomepagePresetCatalogTest.cs)                                 | `FullyQualifiedName~HomepagePresetCatalogTest` |

`FullyQualifiedName~` 按测试的完全限定名进行子串匹配。命名空间以源码声明为准。例如，`Launch/GameRendererLaunchTest.cs` 声明的命名空间是 `PCL.Test`。启用 `TreatNoTestsAsError` 后，若未选中任何用例，命令将返回非零退出码。即使命令成功，也应核对实际执行的用例。

调整渲染器或 GPU 偏好设置时，还应运行[平台能力测试](Platform/PlatformCapabilitiesTest.cs)和[启动环境测试](Platform/LaunchEnvironmentTest.cs)。

## 运行完整测试套件

[CI 工作流](../.github/workflows/build-test.yml)依次执行仓库检查和测试。CI 配置将编译警告视为错误。

```sh
dotnet run --project tools/PCL.Checks -c CI
dotnet test PCL.Test/PCL.Test.csproj -c CI -p:Platform=AnyCPU --nologo --blame-hang --blame-hang-timeout 120s
```

报告测试结果时，注明操作系统、构建配置及通过、失败、跳过的用例数。对跳过的用例说明原因，例如当前平台不适用或未启用联网测试。
