# PCL.Test

本项目以 MSTest 单元测试验证可独立控制的逻辑。新增测试时，在被测行为附近找同类测试，优先测试真实边界、状态转换、失败处理和回归条件。

## 测试设计

- **写单元测试**
  　测试一个清晰的行为，直接调用被测类或方法，用小型测试替身控制依赖，并断言公开结果或状态变化。可参考 [GameRendererLaunchTest](Launch/GameRendererLaunchTest.cs)、[PageCatalogBuilderTest](Navigation/PageCatalogBuilderTest.cs) 和 [FileConfigStorageTest](App/Configuration/Storage/FileConfigStorageTest.cs)。
- **保持确定性**　固定时钟、随机数、输入顺序和外部返回值。文件操作使用唯一临时目录并负责清理。异步测试等待任务完成，不用固定延时碰运气。改动进程级静态状态时使用
  `[DoNotParallelize]`，并在清理阶段恢复状态。
- **保证测试有价值**　每个测试应覆盖一个可说明的行为，并能在行为回归时失败。断言检查结果或状态，不只检查调用发生或实例成功创建。沿用现有
  MSTest 断言与测试替身。
- **覆盖真实代码路径**　测试直接覆盖被测逻辑并验证行为。单元测试项目只收录单元测试；Smoke Test、构建状态检查和依赖存在性检查不作为测试用例。界面变更通过手动启动应用验证操作和布局。
- **联网测试**　单元测试使用本地替身。需要真实网络的既有集成测试通过 [IntegrationTestGate](IntegrationTestGate.cs) 显式开启，默认结果为跳过。按需运行时设置 `PCL_TEST_NETWORK=1`，报告中分别说明通过和跳过数量。
- **编写注释**　测试名称和断言应说明验证内容。只在测试数据含义不直观、隔离方式有特殊约束或忽略后会导致严重副作用时写注释。

## 运行

从仓库根目录执行，并确认筛选器匹配了预期测试。测试项目的 Debug 与 CI 产物共用 `bin/`，每次运行让 `dotnet test` 重新构建。

~~~sh
# 按完全限定名筛选，再把筛选表达式替换为本次改动对应的测试
dotnet test PCL.Test/PCL.Test.csproj -c Debug --filter "FullyQualifiedName~ArchitectureTest"

# 需要完整验证时使用 CI 配置，CI 将警告视为错误
dotnet test PCL.Test/PCL.Test.csproj -c CI -p:Platform=AnyCPU --nologo --blame-hang --blame-hang-timeout 120s
~~~

| 改动                                                                                    | 建议的筛选表达式                               |
|-----------------------------------------------------------------------------------------|------------------------------------------------|
| [程序集引用](ArchitectureTest.cs)和[平台边界](Architecture/PlatformArchitectureTest.cs) | `FullyQualifiedName~ArchitectureTest`          |
| [系统服务](Platform/)                                                                   | `FullyQualifiedName~PCL.Test.Platform.`   |
| [渲染器解析](Launch/GameRendererLaunchTest.cs)                                          | `FullyQualifiedName~GameRendererLaunchTest`    |
| [GPU 偏好](Launch/GpuPreferenceSettingsTest.cs)                                         | `FullyQualifiedName~GpuPreference`             |
| [加密配置恢复](App/Configuration/Storage/FileConfigStorageTest.cs)                      | `FullyQualifiedName~FileConfigStorageTest`     |
| [密钥迁移与重试](Utils/Secret/EncryptHelperKeyTest.cs)                                  | `FullyQualifiedName~EncryptHelperKeyTest`      |
| [导航和页面工厂](Navigation/)                                                           | `FullyQualifiedName~PCL.Test.Navigation.` |
| [语言字典](LocalizationTest.cs)、[静态引用](LocalizationUsageTest.cs)和回退             | `FullyQualifiedName~Localization`              |
| [主页校验](XamlSecurityValidatorTest.cs)和[渲染](RuntimeXamlRendererTest.cs)            | `FullyQualifiedName~Xaml`                      |

`Launch/GameRendererLaunchTest.cs` 使用 `PCL.Test` 命名空间，所以筛选器按完全限定名匹配，目录名可能不同。修改渲染器或 GPU
偏好时一并检查 [平台能力](Platform/PlatformCapabilitiesTest.cs) 和 [启动环境](Platform/LaunchEnvironmentTest.cs) 测试。

修复缺陷时，新增能稳定复现问题并验证修复的单元测试。需要替换服务时复用 [TestServiceProvider](TestServiceProvider.cs)。修改全局运行时状态时参照 [ApplicationRuntimeTest](Platform/ApplicationRuntimeTest.cs)，在初始化和清理阶段恢复隔离。
