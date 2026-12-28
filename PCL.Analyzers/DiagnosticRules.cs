using System;
using Microsoft.CodeAnalysis;

namespace PCL.Diagnostics;

internal static class DiagnosticRules
{
    internal static readonly DiagnosticDescriptor ProcessRule = Rule(
        "PCL1001",
        "限制界面层的进程操作",
        "请通过 IExternalCommandRunner 执行外部命令，避免在 PCL.Core.UI 中直接创建或启动进程");

    internal static readonly DiagnosticDescriptor DetectionRule = Rule(
        "PCL1002",
        "限制业务层的平台判断",
        "业务代码不得直接调用 {0} 判断操作系统。请使用相应的平台服务");

    internal static readonly DiagnosticDescriptor KindRule = Rule(
        "PCL1003",
        "限制平台类型的使用范围",
        "此处不得直接使用 PlatformKind。请通过平台服务获取所需的能力");

    internal static readonly DiagnosticDescriptor InvalidException = Rule(
        "PCL1004",
        "检查平台访问例外",
        "请说明平台访问的具体原因，并确认所声明的例外与受限 API 的签名一致");

    internal static readonly DiagnosticDescriptor SuppressionRule = Rule(
        "PCL1005",
        "禁止直接抑制平台访问诊断",
        "不得使用通用诊断抑制特性关闭 {0}。请改用平台服务，或在符合条件的成员上声明平台访问例外");

    internal static readonly DiagnosticDescriptor OsVersionRule = Rule(
        "PCL1006",
        "限制通过系统版本判断平台",
        "请通过平台服务处理系统差异，不要读取 Environment.OSVersion.Platform");

    internal static readonly DiagnosticDescriptor NativeImportRule = Rule(
        "PCL1007",
        "限制业务层的原生接口声明",
        "请将原生接口 {0} 的声明及其调用移至 PCL.Platform");

    internal static readonly DiagnosticDescriptor UnusedException = Rule(
        "PCL1008",
        "移除未使用的平台访问例外",
        "此成员未使用 {0} 声明的权限，请删除该特性",
        DiagnosticSeverity.Warning,
        WellKnownDiagnosticTags.CompilationEnd);

    internal static readonly DiagnosticDescriptor DuplicateException = Rule(
        "PCL1009",
        "移除重复的平台访问例外",
        "同一成员已声明此平台访问例外，请删除重复的特性");

    internal static readonly DiagnosticDescriptor DuplicateKey = Rule(
        "PCL2001",
        "配置键重复",
        "配置键“{0}”已由 {1} 声明，请为 {2} 指定唯一的键");

    internal static readonly DiagnosticDescriptor EmptyKey = Rule(
        "PCL2002",
        "配置键为空",
        "请为 {0} 指定非空的配置键");

    internal static readonly DiagnosticDescriptor ValueType = Rule(
        "PCL2003",
        "配置值类型不一致",
        "配置特性声明的类型为 {0}，属性 {1} 对应的值类型为 {2}");

    internal static readonly DiagnosticDescriptor PartialConfig = Rule(
        "PCL2004",
        "配置声明不完整",
        "请将 {0} 声明为分部属性，并将其所在的类声明为 partial");

    internal static readonly DiagnosticDescriptor Constructor = Rule(
        "PCL2005",
        "无法创建配置默认值",
        "无法通过 new {0}() 创建默认值，请使用可实例化且具有公共无参构造函数的类型");

    internal static readonly DiagnosticDescriptor ConfigEvent = Rule(
        "PCL2006",
        "配置事件声明无效",
        "{0} 必须是类型为 ConfigEventRegistry 且具有公共 getter 的公共静态属性");

    internal static readonly DiagnosticDescriptor Callback = Rule(
        "PCL3001",
        "生命周期回调签名无效",
        "{0} 的签名不符合生命周期要求：{1}");

    internal static readonly DiagnosticDescriptor AsyncCommand = Rule(
        "PCL3002",
        "命令处理器不支持异步执行",
        "请将命令处理器 {0} 声明为同步 void 方法");

    internal static readonly DiagnosticDescriptor Injection = Rule(
        "PCL3003",
        "依赖注入入口签名无效",
        "{0} 的参数与依赖项不匹配，应为 {1}");

    internal static readonly DiagnosticDescriptor ConflictingRoles = Rule(
        "PCL3004",
        "生命周期特性冲突",
        "请让 {0} 只承担一种回调职责，并确保各注入点生成的方法名互不重复");

    internal static readonly DiagnosticDescriptor AsyncVoid = Rule(
        "PCL3005",
        "生命周期无法等待 async void 方法",
        "请让 {0} 返回 Task，确保生命周期能等待回调完成");

    internal static readonly DiagnosticDescriptor LocalizedProperty = Rule(
        "PCL4001",
        "本地化属性声明无效",
        "请在分部类中将 {0} 声明为 public partial string 类型的只读实例属性");

    internal static readonly DiagnosticDescriptor UnknownResourceKey = Rule(
        "PCL4002",
        "找不到语言资源",
        "简体中文字典中没有资源键“{0}”");

    internal static readonly DiagnosticDescriptor FormatArguments = Rule(
        "PCL4003",
        "本地化格式参数不足",
        "资源“{0}”至少需要 {1} 个格式参数，实际提供了 {2} 个");

    internal static readonly DiagnosticDescriptor EmptyResourceKey = Rule(
        "PCL4004",
        "资源键为空",
        "请指定非空的本地化资源键");


    internal static readonly DiagnosticDescriptor LostSubscription = Rule(
        "PCL5001",
        "未保存事件订阅",
        "请保存 Subscribe 返回的订阅对象，并在结束订阅时释放",
        DiagnosticSeverity.Warning);

    internal static readonly DiagnosticDescriptor AsyncAction = Rule(
        "PCL5002",
        "UI 调度器无法等待 async void 委托",
        "请使用返回 Task 的委托并等待内部任务完成");

    internal static readonly DiagnosticDescriptor NestedTask = Rule(
        "PCL5003",
        "未等待 UI 调度返回的内部任务",
        "请等待 InvokeAsync 返回的内部任务或将其传给调用方",
        DiagnosticSeverity.Warning);

    private static DiagnosticDescriptor Rule(
        string id,
        string title,
        string message,
        DiagnosticSeverity severity = DiagnosticSeverity.Error,
        params string[] tags)
    {
        var category = id[3] switch
        {
            '1' => "Architecture",
            '2' => "Configuration",
            '3' => "Lifecycle",
            '4' => "Localization",
            '5' => "Reliability",
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        return new DiagnosticDescriptor(
            id,
            title,
            message,
            category,
            severity,
            true,
            helpLinkUri: $"https://docs.pclc.cc/ce/developers/diagnostics#{id.ToLowerInvariant()}",
            customTags: category == "Architecture" && severity == DiagnosticSeverity.Error
                ? [WellKnownDiagnosticTags.NotConfigurable]
                : tags);
    }
}