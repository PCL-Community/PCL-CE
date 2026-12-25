# PCL.Analyzers

分析器与[源生成器](../PCL.SourceGenerators/AGENTS.md)共用 [DiagnosticRules.cs](DiagnosticRules.cs)。新增诊断时，在此定义编号、标题、消息和默认级别，并同步更新[编译诊断](https://docs.pclc.cc/ce/developers/diagnostics)的中英文条目。

按 Roslyn 解析的符号判断调用目标。项目特性的元数据名称统一维护在 [AttributeNames.cs](AttributeNames.cs)。[平台访问例外](../PCL.Core/AGENTS.md#平台判断与例外)仅对标注的成员生效。修改规则后，用[独立的代码片段](../PCL.Test/Architecture/)验证应当报告诊断和允许通过的用法。
