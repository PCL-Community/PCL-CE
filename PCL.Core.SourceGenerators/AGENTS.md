# PCL.Core.SourceGenerators

本项目是 [netstandard2.0 的 Roslyn 分析器项目](PCL.Core.SourceGenerators.csproj)
。生成结果有误时，先区分输入声明错误和生成器错误。修正输入声明或生成器逻辑，并通过构建重新生成 `.g.cs` 产物。

- **配置**　[ConfigGenerator](ConfigGenerator.cs)
  同时生成分部属性和配置注册逻辑。核对 [Config.cs](../PCL.Core/App/Config.cs) 的分组、键、类型与默认值。
- **生命周期**　[LifecycleScopeGenerator](LifecycleScopeGenerator.cs)
  生成服务实现，[LifecycleServiceTypesGenerator](LifecycleServiceTypesGenerator.cs) 收集各阶段服务。后者按文件名匹配
  `LifecycleState.cs`，移动或更名时同步检查 [PCL.Core.csproj](../PCL.Core/PCL.Core.csproj) 的 `AdditionalFiles`。
- **本地化**　[LocalizedPropertyGenerator](LocalizedPropertyGenerator.cs) 要求标注属性和包含类型均为 `partial`。检查传给
  `Lang.Text` 的键是否存在。
- **验证**　构建解决方案，让 [PCL.Core](../PCL.Core/PCL.Core.csproj)
  和 [PCL.Launcher](../PCL.Launcher/PCL.Launcher.csproj) 实际消费生成结果。核对受影响的调用点能解析生成成员。
