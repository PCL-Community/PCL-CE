# PCL.SourceGenerators

[本项目](PCL.SourceGenerators.csproj) 包含面向 `netstandard2.0` 的 Roslyn 源生成器。输入声明不符合生成条件时，应在原始声明处报告诊断。诊断统一在 [DiagnosticRules.cs](../PCL.Analyzers/DiagnosticRules.cs) 中定义。若预期成员未生成或生成结果有误，先核对输入声明，再检查生成逻辑。修正后重新构建，不直接编辑 `.g.cs` 文件。

## 配置属性

[ConfigGenerator](ConfigGenerator.cs) 根据 [Config.cs](../PCL.Core/App/Config.cs) 中的声明生成分部属性及相应的注册代码。修改生成规则时，逐项核对配置分组、持久化键名、属性类型和默认值，确保属性实现与注册信息一致。

## 生命周期代码生成

[LifecycleScopeGenerator](LifecycleScopeGenerator.cs) 为服务生成 `ILifecycleService` 的实现。[LifecycleServiceTypesGenerator](LifecycleServiceTypesGenerator.cs) 按运行阶段汇总服务类型，并按文件名匹配 `LifecycleState.cs`。

移动或重命名该文件时，须更新 [PCL.Core.csproj](../PCL.Core/PCL.Core.csproj) 中的 `AdditionalFiles` 路径。重命名时还须修改生成器中的匹配条件。

[DependencyCollectorGenerator](DependencyCollectorGenerator.cs) 按标识符将依赖项与注入点匹配。若注入方法未按预期调用，核对收集器与注入点的标识符、允许标注的成员类型及方法签名。

## 本地化属性

[LocalizedPropertyGenerator](LocalizedPropertyGenerator.cs) 为分部类中的 `public partial string` 只读实例属性生成 getter。`[LocalizedProperty]` 的参数须为[简体中文字典](../PCL.Localization/Languages/zh-CN.axaml)中已有的非空资源键。生成的 getter 调用 `Lang.Text`，因此应选用无需格式参数的文本。

## 构建时的环境变量

仅当构建属性 `PCL_WRITE_SECRET` 的值为 `1` 时，[EnvironmentInteropGenerator](EnvironmentInteropGenerator.cs) 才会读取指定的环境变量，并将非空值写入生成代码。常规构建中不得设置该属性。诊断输出不得包含密钥或含有密钥的生成代码。

## 验证生成结果

构建完整解决方案，确认 [PCL.Core](../PCL.Core/PCL.Core.csproj) 和 [PCL.Launcher](../PCL.Launcher/PCL.Launcher.csproj) 均能编译各自使用的生成代码。按改动范围核对生成成员的类型、可访问性、配置默认值及服务注册结果。
