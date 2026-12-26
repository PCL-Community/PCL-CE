# PCL.Core

本项目是新增业务模型、业务规则和核心服务的首选项目。模型应能独立于界面运行，视图状态、数据绑定和交互命令由 [PCL.Core.UI](../PCL.Core.UI/AGENTS.md) 中的视图模型处理。

通过[平台接口](Platform/)访问系统服务。不得直接引用 Avalonia、`PCL.Core.UI`、`PCL.Platform` 或两个旧版项目。

## 平台判断与例外

业务代码应通过平台服务获取所需能力。若算法只依赖路径比较方式、文件扩展名等信息，由调用方传入所需的值，避免将整个平台类型传给业务模型。

[编译分析器](../PCL.Analyzers/AGENTS.md)检查操作系统判断、平台类型的使用和原生接口声明。确需在核心库内直接访问平台时，在相应成员上使用[平台访问特性](Attributes/PlatformAccessAttributes.cs)说明原因。

- `AllowPlatformApi` 指定声明类型、方法名、理由和参数类型。每条声明只允许调用指定重载。带参数的示例见 [Files.ArePathsEqual](IO/Files.cs)。
- `AllowPlatformKind` 仅允许成员使用平台类型。适用场景包括[识别宿主系统](Platform/PlatformDetector.cs)、记录平台元数据及[选择平台依赖包](Link/Scaffolding/EasyTier/EasyTierPlatform.cs)。
- `AllowNativeImport` 仅允许在指定方法上使用 `DllImport` 或 `LibraryImport`。新增原生接口优先在 [PCL.Platform](../PCL.Platform/AGENTS.md) 中实现。

各项例外相互独立。修改成员时，删除重复或已无必要的声明。

本项目的[特性定义](Attributes/)按用途集中存放。新增特性时，沿用所属模块的命名空间。

## 配置声明与兼容性

在 [Config.cs](App/Config.cs) 中使用 `[ConfigGroup]` 声明配置分组，使用 `[ConfigItem<T>]` 标注分部属性。持久化键名与属性名可以不同。仅重命名属性时，应保留原键名，确保既有配置仍可读取。

修改配置项的数据类型、存储位置或默认值时，核对 [ConfigService](App/Configuration/ConfigService.cs) 对旧值的读取与迁移逻辑。配置变更事件同步执行，事件处理程序应避免耗时操作。

## 加密配置恢复

[EncryptedFileConfigStorage](App/Configuration/Storage/EncryptedFileConfigStorage.cs) 根据读取失败的原因确定恢复范围。

| 故障情形             | 恢复策略                     |
|----------------------|------------------------------|
| 密钥暂时不可访问     | 保留原数据，待密钥可用后重试 |
| 单个配置项的格式损坏 | 仅重置该项                   |
| 密钥失效             | 仅重置受该密钥影响的加密项   |

重置配置时，[FileConfigStorage](App/Configuration/Storage/FileConfigStorage.cs) 先备份已有文件，再清除相关键的待写入记录并删除对应条目。修改这一流程时，须确保后续写入不会恢复已清除的值。

## 服务生命周期

通过 `[LifecycleService]` 指定服务的[运行阶段](App/IoC/LifecycleState.cs)。对照 [LifecycleFlow](App/IoC/LifecycleFlow.cs) 核对初始化与退出顺序。依赖项采用异步初始化时，须等其初始化完成后再访问。

依赖项可独立处理且允许集合为空时，可用 `[DependencyInjectionPoint]` 逐项注入。示例见 [RpcService](App/Essentials/RpcService.cs) 中的 `rpc-property`。

通过 [EventBusService](App/EventBus/EventBusService.cs) 订阅事件时，保存 `Subscribe` 返回的 `IDisposable`，在订阅方退出时释放。`PublishAsync` 等待匹配的处理程序执行完毕，但处理程序抛出的异常由事件总线记录。因此，验证事件处理结果时应检查预期的状态变化。

## 源文件与命名约定

[项目文件](PCL.Core.csproj) 已通过通配符纳入常规 `.cs` 文件。私有成员的命名遵循本项目的 [.editorconfig](.editorconfig)。

- 私有实例字段采用 `_camelCase`，包括只读实例字段。
- 私有静态只读字段、私有实例属性及私有方法采用 `_PascalCase`。

共用正则表达式见 [RegexPatterns](Utils/RegexPatterns.cs)。

## 游戏运行环境

核心库负责 [Java 环境探测](Minecraft/Java/)和[游戏进程监控与日志处理](Minecraft/Watcher/)。修改 Java 版本选择或游戏启动顺序时，应检查启动器核心库中的 [GameLaunch](../PCL.Launcher.Core/Launch/Core.cs)。
