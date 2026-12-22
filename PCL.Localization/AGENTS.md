# PCL.Localization

本项目集中存放启动器各语言的 AXAML 资源字典。资源键及译文在此维护，字典的加载、切换与缺译回退由 [PCL.Core.UI](../PCL.Core.UI/AGENTS.md) 负责。

## 语言字典与翻译范围

[`zh-CN`](Languages/zh-CN.axaml)是基础语言，其字典定义全部资源键。[`en-US`](Languages/en-US.axaml)必须包含相同的键。其余语言允许缺译，但不得使用基础字典中不存在的键。修改字典后，在仓库根目录运行 `dotnet run --project tools/PCL.Checks -c CI`。

- 新增资源键时，同步添加 `zh-CN` 和 `en-US` 文本。其他语言的译文可后续补充。
- 重命名或删除资源键时，同步更新代码中的引用和各字典中已有的对应条目。
- 译文中的占位符可按语序调整位置，但编号及其对应的参数含义必须与原文一致。按 XML 语法转义特殊字符。

## 资源键的命名与引用

在[语言字典](Languages/)中查找可复用的资源键。仅当文本含义与使用场景均一致时，才复用已有键。键名按功能分组，各级之间以英文句点分隔。键名不得含空格，且在同一字典中必须唯一。

以 `Select.Instance.Loading` 为例，C# 代码通过 `Lang.Text("Select.Instance.Loading")` 读取文本，AXAML 使用 `{loc:Loc Select.Instance.Loading}`。需要随语言切换更新的属性，可参考 [PageDownloadInstallViewModel](../PCL.Launcher/ViewModels/Download/PageDownloadInstallViewModel.cs) 中的 `[LocalizedProperty]` 声明。

[本地化分析器](../PCL.Analyzers/LocalizationAnalyzer.cs)根据 `zh-CN` 字典核对 `Lang.Text`、`Lang.Template` 和 `[LocalizedProperty]` 中编译时可确定的键名。调用 `Lang.Text` 时，若参数个数可确定，还会检查格式参数是否足够。需要保留占位符以便稍后格式化时，使用 `Lang.Template`。

[仓库检查](../tools/PCL.Checks/ResourceChecks.cs)核对各语言字典及 AXAML 属性中的 `{loc:Loc ...}`。修改键名时，另行核对页面导航描述符、间接引用和运行时拼接的键名。

## 资源加载与界面验证

[PCL.Core.UI](../PCL.Core.UI/PCL.Core.UI.csproj) 将语言字典编译为 Avalonia 资源。构建启动器或整个解决方案后，在 `zh-CN` 和 `en-US` 之间切换。确认已打开的页面随之更新，新打开的页面使用当前语言。

新增语言时，核对 [LocalizationService](../PCL.Core/App/Localization/LocalizationService.cs) 中的 `SupportedLanguages` 和字体配置，确认所选字体能够显示该语言所需的字符。
