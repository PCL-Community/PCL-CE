# PCL.Localization

- 先在 [Languages](Languages/) 查找可复用的键。C# 使用 `Lang.Text("Select.Instance.Loading")`，AXAML 使用
  `{loc:Loc Select.Instance.Loading}`
  。需要随语言切换刷新的属性参考 [PageDownloadInstallViewModel](../PCL.Launcher/ViewModels/Download/PageDownloadInstallViewModel.cs)。
- 以 [zh-CN.axaml](Languages/zh-CN.axaml) 为基准。键按功能用点分组，不含空格且在字典内唯一。新增键同步到 `zh-TW`、`en-US`、
  `en-GB`，检查格式占位符编号与 XML 转义。
- [LocalizationTest](../PCL.Test/LocalizationTest.cs) 定义完整和部分翻译的范围。当前 `fr-FR`、`ja-JP`、`es-ES`
  可缺译，其余字典保持与基准字典相同的键集合。改名或删除时搜遍所有字典和调用点。
- [LocalizationUsageTest](../PCL.Test/LocalizationUsageTest.cs) 只扫描部分静态写法。另查 `[LocalizedProperty]`
  、导航描述符和动态拼接的键。新增语言时核对 [SupportedLanguages](../PCL.Core/App/Localization/LocalizationService.cs)
  及字体配置。
- 实际 UI 由 [PCL.Core.UI.csproj](../PCL.Core.UI/PCL.Core.UI.csproj) 链接语言字典。验证资源加载时构建启动器或解决方案，检查切换语言和缺译回退。
