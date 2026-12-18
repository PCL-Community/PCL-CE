# PCL.Core.Test

从仓库根目录执行。按改动选用筛选条件，确认实际命中的测试和跳过数。
[测试项目](PCL.Core.Test.csproj) 将不同配置的产物写进同一 `bin/` 目录，切换 Debug 和 CI 后让 `dotnet test` 重新构建，避免 `--no-build` 使用旧产物。

```sh
# 定向示例，替换引号内的表达式即可
dotnet test PCL.Core.Test/PCL.Core.Test.csproj -c Debug --filter "FullyQualifiedName~ArchitectureTest"

# 需要完整验证时使用与 CI 相同的命令，CI 将警告视为错误
dotnet test PCL.Core.Test/PCL.Core.Test.csproj -c CI -p:Platform=AnyCPU --nologo --blame-hang --blame-hang-timeout 120s
```

| 改动 | 建议的 `--filter` 表达式 |
| --- | --- |
| [程序集引用](ArchitectureTest.cs)和[平台边界](Architecture/PlatformArchitectureTest.cs) | `FullyQualifiedName~ArchitectureTest` |
| [系统服务](Platform/) | `FullyQualifiedName~PCL.Core.Test.Platform.` |
| [渲染器解析](Launch/GameRendererLaunchTest.cs) | `FullyQualifiedName~GameRendererLaunchTest` |
| [GPU 偏好](Launch/GpuPreferenceSettingsTest.cs) | `FullyQualifiedName~GpuPreference` |
| [加密配置恢复](App/Configuration/Storage/FileConfigStorageTest.cs) | `FullyQualifiedName~FileConfigStorageTest` |
| [密钥迁移与重试](Utils/Secret/EncryptHelperKeyTest.cs) | `FullyQualifiedName~EncryptHelperKeyTest` |
| [导航和页面工厂](Navigation/) | `FullyQualifiedName~PCL.Core.Test.Navigation.` |
| [语言字典](LocalizationTest.cs)、[静态引用](LocalizationUsageTest.cs)和回退 | `FullyQualifiedName~Localization` |
| [主页校验](XamlSecurityValidatorTest.cs)和[渲染](RuntimeXamlRendererTest.cs) | `FullyQualifiedName~Xaml` |

- 按测试的完全限定名筛选，目录名可能与命名空间不同。例如 `Launch/GameRendererLaunchTest.cs` 使用 `PCL.Test`。修改渲染器或 GPU 偏好时一并检查 [平台能力](Platform/PlatformCapabilitiesTest.cs) 和 [启动环境](Platform/LaunchEnvironmentTest.cs) 测试。
- 修复缺陷时尽可能让回归测试先复现问题，再验证修复。用 MSTest 断言可观察行为。调整已有断言时说明预期行为为何改变。
- 需要替换服务时复用 [TestServiceProvider](TestServiceProvider.cs)。修改全局运行时状态的测试参照 [ApplicationRuntimeTest](Platform/ApplicationRuntimeTest.cs)，在初始化和清理阶段恢复隔离。
- 修改进程级静态状态时用 `[DoNotParallelize]` 隔离并在清理阶段恢复。密钥测试使用临时目录和独立密钥文件，参照 `EncryptHelperKeyTest` 重置缓存。
- 真实外网测试调用 [IntegrationTestGate.RequireNetwork](IntegrationTestGate.cs)，默认跳过。确需联网验证时为本次测试进程设置 `PCL_TEST_NETWORK=1`，报告中区分跳过与通过。
