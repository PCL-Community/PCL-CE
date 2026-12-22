# PCL.Checks

[本工具](PCL.Checks.csproj)由开发者在本地运行，也由 [CI](../../.github/workflows/build-test.yml) 在 Windows、Linux 和 macOS 上执行。请从仓库根目录运行。

```sh
dotnet run --project tools/PCL.Checks -c CI
```

构建失败、检查无法完成或发现违规时，命令均应以非零状态退出。报告错误时应指明程序集、平台服务或资源文件。能确定行号时一并输出。

## 检查范围

- [程序集与服务检查](Program.cs)读取构建产物的直接引用。禁止依赖 Avalonia 的项目须同时检查 `Avalonia` 和 `Avalonia.` 开头的程序集。新增平台服务时，确认容器能在目标平台解析所需接口。
- 目录读写权限接口应支持多个系统。调整平台声明时，分别验证元数据和[实际目录操作](../../PCL.Test/IO/DirectoriesTest.cs)。
- [资源检查](ResourceChecks.cs)核对[语言字典](../../PCL.Localization/AGENTS.md)和 AXAML 中的语言资源引用，并检查图标、方块图片和可重置的提示配置。仅要求简体中文和美式英语字典完整。C# 中的语言资源引用由[本地化分析器](../../PCL.Analyzers/LocalizationAnalyzer.cs)检查。

能够根据单次编译中的符号确定的调用限制应交给 [PCL.Analyzers](../../PCL.Analyzers/AGENTS.md)。验证功能行为的用例放在 [PCL.Test](../../PCL.Test/AGENTS.md)。

## 验证检查逻辑

修改规则后，先用当前仓库验证正常输入，再在独立临时副本中构造违规输入，确认错误能定位到对应文件或程序集。涉及翻译完整性时，应验证美式英语缺键会失败、其他语言缺键可以通过，且任一译文使用未知键都会失败。
