# PCL.Core

- 本项目定义[平台契约](Platform/)，由外层提供实现。使用已有接口获取系统能力，保持核心库独立于 Avalonia、`PCL.Core.UI` 和
  `PCL.Platform`。平台分支的例外见 [PlatformArchitectureTest](../PCL.Test/Architecture/PlatformArchitectureTest.cs)。
- **配置**　在 [Config.cs](App/Config.cs) 用 `[ConfigGroup]` 和 `[ConfigItem<T>]`
  声明分组及分部属性。持久化键与属性名可以不同。更名时保留旧键，变更类型、存储来源或默认值时检查 [ConfigService](App/Configuration/ConfigService.cs)
  的迁移路径。配置事件同步执行，回调保持轻量。
- **加密配置**　改动 [EncryptedFileConfigStorage](App/Configuration/Storage/EncryptedFileConfigStorage.cs)
  时区分三种失败。密钥暂时不可访问时保留数据供重试，单项格式损坏只重置该项，密钥失效时才重置受影响的加密项。重置前由 [FileConfigStorage](App/Configuration/Storage/FileConfigStorage.cs)
  备份原文件并清除对应的待写入项。
- **生命周期**　用 `[LifecycleService]` 指定[运行阶段](App/IoC/LifecycleState.cs)
  ，对照 [LifecycleFlow](App/IoC/LifecycleFlow.cs)
  检查启动和退出顺序。依赖异步初始化的服务时等到后续阶段再使用。依赖允许为空且可逐项处理时，参考 [RpcService](App/Essentials/RpcService.cs)
  的 `rpc-property`，用 `[DependencyInjectionPoint]` 逐项注入。
- **游戏基础能力**　Java 探测看 [Minecraft/Java](Minecraft/Java/)，进程监控和日志看 [Watcher](Minecraft/Watcher/)
  。游戏启动流程由 [PCL.Launcher.Core](../PCL.Launcher.Core/AGENTS.md) 编排。
- [项目文件](PCL.Core.csproj) 虽关闭默认包含项，仍以通配符收录普通 `.cs`。按 [.editorconfig](.editorconfig) 使用
  `_camelCase` 私有实例字段（含只读）和 `_PascalCase`
  私有静态只读字段、私有实例属性及私有方法。共用正则见 [RegexPatterns](Utils/RegexPatterns.cs)。
