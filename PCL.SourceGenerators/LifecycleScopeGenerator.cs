using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PCL.Diagnostics;

namespace PCL.SourceGenerators;

[Generator(LanguageNames.CSharp)]
public class LifecycleScopeGenerator : IIncrementalGenerator
{
    private static readonly HashSet<string> _MethodAttributeTypes = [
        AttributeNames.LifecycleStart, AttributeNames.LifecycleStop,
        AttributeNames.LifecycleCommandHandler, AttributeNames.LifecycleDependencyInjection,
        AttributeNames.DependencyInjectionPoint
    ];

    private record ScopeMethodModel
    {
        public string MethodName { get; init; } = null!;
        public bool Awaitable { get; init; }
    }

    private record StartMethodModel : ScopeMethodModel;

    private record StopMethodModel : ScopeMethodModel;

    private record CommandHandlerMethodModel(
        string Command,
        bool HasCommandModelArg,
        bool HasIsCallbackArg,
        (string Name, string TypeName, bool hasDefaultValue, object? DefaultValue)[] SplitArgs
    ) : ScopeMethodModel;

    private record DependencyInjectionMethodModel(
        string Identifier,
        int Targets,
        string ParameterType
    ) : ScopeMethodModel;

    private record NewDependencyInjectionPointModel(
        string Identifier
    ) : ScopeMethodModel;

    private class ScopeModel
    {
        public string Namespace { get; init; } = null!;
        public string TypeName { get; init; } = null!;
        public string QualifiedTypeName => $"{Namespace}.{TypeName}";
        public string Identifier { get; init; } = null!;
        public string Name { get; init; } = null!;
        public bool SupportAsync { get; init; }
        public List<ScopeMethodModel> Methods { get; } = [];
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var unscoped = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => SharedExtensions.IsCallbackCandidate(node),
            static (ctx, token) =>
            {
                var method = ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, token) as IMethodSymbol;
                if (method == null
                    || !method.GetAttributes().Any(IsCallback)
                    || method
                        .ContainingType.GetAttributes()
                        .Any(a =>
                            a.AttributeClass?.GetSimplifiedTypeName()
                            == AttributeNames.LifecycleScope))
                    return null;

                return ValidateCallback(
                    method,
                    method.GetAttributes().Where(IsCallback).ToArray(),
                    false);
            });
        context.RegisterSourceOutput(
            unscoped.Where(static d => d != null),
            static (spc, error) => spc.ReportDiagnostic(error!));

        var candidates = context.SyntaxProvider.ForAttributeWithMetadataName(
            AttributeNames.LifecycleScope,
            static (node, _) => node is ClassDeclarationSyntax,
            static (INamedTypeSymbol, ScopeModel)? (ctx, _) =>
            {
                if (ctx.TargetSymbol is not INamedTypeSymbol typeSymbol) return null;
                var attr = ctx.Attributes[0];
                var args = attr.ConstructorArguments;
                if (args.Length < 2
                    || args[0].Value is not string scopeIdentifier
                    || args[1].Value is not string scopeName) return null;
                var scopeAsyncStart = true;
                if (args.Length > 2 && args[2].Value is bool v) scopeAsyncStart = v;
                var ns = typeSymbol.ContainingNamespace.ToDisplayString();
                var typeName = typeSymbol.Name;
                return (typeSymbol, new ScopeModel
                {
                    Namespace = ns,
                    TypeName = typeName,
                    Identifier = scopeIdentifier,
                    Name = scopeName,
                    SupportAsync = scopeAsyncStart
                });
            }
        ).Where(static i => i is not null).Select(static (i, _) => i.GetValueOrDefault());
        var collected = candidates.Collect();
        context.RegisterSourceOutput(collected, _CollectSources);
    }

    private static bool IsCallback(AttributeData attribute)
    {
        return attribute.AttributeClass is { } type
            && _MethodAttributeTypes.Contains(type.GetSimplifiedTypeName());
    }

    private static Diagnostic? ValidateCallback(
        IMethodSymbol method,
        AttributeData[] roles,
        bool scoped)
    {
        var location = method.Locations[0];
        var role = roles[0].AttributeClass!.GetSimplifiedTypeName();
        if (roles.Length > 1
            && roles.Any(a =>
                a.AttributeClass!.GetSimplifiedTypeName()
                != AttributeNames.DependencyInjectionPoint))
            return Diagnostic.Create(DiagnosticRules.ConflictingRoles, location, method.Name);

        var manual = role == AttributeNames.DependencyInjectionPoint
            && roles.All(a =>
                a.ConstructorArguments.Length > 1 && a.ConstructorArguments[1].Value is false);
        if ((!scoped && !manual) || !SharedExtensions.IsPartialClassChain(method.ContainingType))
            return Invalid(manual ? "所在类型必须是分部类" : "所在分部类必须声明 LifecycleScope");
        if (role == AttributeNames.LifecycleCommandHandler
            && (method.IsAsync || !method.ReturnsVoid))
            return Diagnostic.Create(DiagnosticRules.AsyncCommand, location, method.Name);
        if (method.IsAsync && method.ReturnsVoid)
            return Diagnostic.Create(DiagnosticRules.AsyncVoid, location, method.Name);
        if (method.IsGenericMethod
            || method.IsAbstract
            || method.ReturnsByRef
            || method.ReturnsByRefReadonly
            || (!method.ReturnsVoid && !method.IsAwaitable()))
            return Invalid("请使用返回 void 或 Task 的非泛型方法");

        if (role is AttributeNames.LifecycleStart or AttributeNames.LifecycleStop)
            return method.Parameters.IsEmpty ? null : Invalid("启动和停止回调必须无参数");
        var names = roles.Length > 1 ? new HashSet<string>(StringComparer.Ordinal) : null;
        foreach (var attribute in roles)
        {
            var args = attribute.ConstructorArguments;
            if (args.Length == 0 || args[0].Value is not string id || string.IsNullOrWhiteSpace(id))
                return Invalid("请指定非空的命令名或依赖标识符");
            if (role != AttributeNames.DependencyInjectionPoint) continue;
            if (id.InjectionMethodSuffix() is not { } suffix)
                return Invalid("依赖标识符必须能转换为有效的方法名");
            if (names != null && !names.Add(suffix))
                return Diagnostic.Create(DiagnosticRules.ConflictingRoles, location, method.Name);
        }

        if (role == AttributeNames.LifecycleCommandHandler)
            return method.Parameters.Any(p => p.RefKind != RefKind.None)
                ? Invalid("命令参数必须按值传递")
                : null;
        var batch = role == AttributeNames.LifecycleDependencyInjection;
        if (method.Parameters.IsEmpty
            || method.Parameters.Any(p => p.RefKind != RefKind.None)
            || (batch
                && (method.Parameters.Length != 1
                    || method.Parameters[0].Type is not INamedTypeSymbol { Arity: 1 } list
                    || list.GetSimplifiedTypeName()
                    != "System.Collections.Immutable.ImmutableList")))
            return Diagnostic.Create(
                DiagnosticRules.Injection,
                location,
                method.Name,
                batch ? "一个 ImmutableList<T> 参数" : "依赖对象及收集器的构造参数");
        return null;

        Diagnostic Invalid(string reason)
        {
            return Diagnostic.Create(DiagnosticRules.Callback, location, method.Name, reason);
        }
    }

    private static void _CollectSources(SourceProductionContext spc, ImmutableArray<(INamedTypeSymbol TypeSymbol, ScopeModel Model)> models)
    {
        foreach (var (symbol, model) in models)
        {
            model.Methods.Clear();
            foreach (var member in symbol.GetMembers())
            {
                if (member is not IMethodSymbol method) continue;
                var roles = method.GetAttributes().Where(IsCallback).ToArray();
                if (roles.Length == 0) continue;
                if (ValidateCallback(method, roles, true) is { } error)
                {
                    spc.ReportDiagnostic(error);
                    continue;
                }

                foreach (var attribute in roles)
                    if (CreateCallback(method, attribute) is { } callback)
                        model.Methods.Add(callback);
            }

            if (symbol.IsPartial())
                spc.AddSource($"{model.QualifiedTypeName}.g.cs", _GenerateScopeSource(model));
        }
    }

    private static ScopeMethodModel? CreateCallback(IMethodSymbol method, AttributeData attr)
    {
        var attrTypeName = attr.AttributeClass!.GetSimplifiedTypeName();
        var methodName = method.Name;
        var awaitable = method.IsAwaitable();
        return attrTypeName switch
        {
            AttributeNames.LifecycleStart => new StartMethodModel
            {
                MethodName = methodName,
                Awaitable = awaitable
            },
            AttributeNames.LifecycleStop => new StopMethodModel
            {
                MethodName = methodName,
                Awaitable = awaitable
            },
            AttributeNames.LifecycleCommandHandler => GetCommandHandlerMethodModel(),
            AttributeNames.LifecycleDependencyInjection => GetDependencyInjectionMethodModel(),
            AttributeNames.DependencyInjectionPoint => GetNewDependencyInjectionPointModel(),
            _ => null
        };

        CommandHandlerMethodModel? GetCommandHandlerMethodModel()
        {
            var command = attr.ConstructorArguments[0].Value!.ToString();
            var paraArray = method.Parameters;
            var skip = 0;
            var hasCommandModelArg = paraArray.Length > 0
                && paraArray[0].Type.GetSimplifiedTypeName() == "PCL.Core.App.Cli.CommandLine";
            if (hasCommandModelArg) skip++;
            var hasIsCallbackArgIndex = hasCommandModelArg ? 1 : 0;
            var hasIsCallbackArg = paraArray.Length > hasIsCallbackArgIndex
                && paraArray[hasIsCallbackArgIndex].Type.SpecialType == SpecialType.System_Boolean
                && paraArray[hasIsCallbackArgIndex].Name == "isCallback";
            if (hasIsCallbackArg) skip++;
            var splitArgs = (
                from para in paraArray.Skip(skip)
                let name = para.Name
                let typeName = para.Type.GetFullyQualifiedName()
                let hasDefaultValue = para.HasExplicitDefaultValue
                select (name, typeName, hasDefaultValue,
                    hasDefaultValue ? para.ExplicitDefaultValue : null)
            ).ToArray();
            return new CommandHandlerMethodModel(
                command,
                hasCommandModelArg,
                hasIsCallbackArg,
                splitArgs)
            {
                MethodName = methodName,
                Awaitable = false
            };
        }

        DependencyInjectionMethodModel? GetDependencyInjectionMethodModel()
        {
            var args = attr.ConstructorArguments;
            var identifier = args[0].Value!.ToString();
            var targets = (int)args[1].Value!;
            if (method.Parameters.FirstOrDefault() is not { } param) return null;
            var paramType = param.Type.GetFullyQualifiedName();
            return new DependencyInjectionMethodModel(identifier, targets, paramType)
            {
                MethodName = methodName,
                Awaitable = awaitable
            };
        }

        NewDependencyInjectionPointModel? GetNewDependencyInjectionPointModel()
        {
            var args = attr.ConstructorArguments;
            if (args.Length > 1 && args[1].Value is false) return null;
            var identifier = args[0].Value!.ToString();
            return new NewDependencyInjectionPointModel(identifier)
            {
                MethodName = methodName,
                Awaitable = awaitable
            };
        }
    }

    private static readonly HashSet<Type> _TypesIncludingInStartMethod = [
        typeof(StartMethodModel),
        typeof(CommandHandlerMethodModel),
        typeof(DependencyInjectionMethodModel),
        typeof(NewDependencyInjectionPointModel),
    ];

    private static string _GenerateScopeSource(ScopeModel model)
    {
        var sb = new StringBuilder();

        // head
        sb.AppendLine("// 此文件由 Source Generator 自动生成，请勿手动修改");
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine($"using {AttributeNames.AppNamespace};");
        sb.AppendLine($"using {AttributeNames.IocNamespace};");
        sb.AppendLine();
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine($"namespace {model.Namespace};");
        sb.AppendLine();

        // basic structure
        sb.AppendLine($"partial class {model.TypeName} : ILifecycleService");
        sb.AppendLine("{");
        sb.AppendLine($"    public string Identifier => {model.Identifier.ToLiteral()};");
        sb.AppendLine($"    public string Name => {model.Name.ToLiteral()};");
        sb.AppendLine($"    public bool SupportAsync => {(model.SupportAsync ? "true" : "false")};");
        sb.AppendLine();
        sb.AppendLine("    private static LifecycleContext Context { get => field ?? throw new InvalidOperationException(\"Not initialized\"); set; } = null!;");
        if (model.TypeName != "Service")
            sb.AppendLine(
                "    private static ILifecycleService Service => Context.ServiceInstance;");
        sb.AppendLine($"    public {model.TypeName}() {{ Context = Lifecycle.GetContext(this); }}");
        sb.AppendLine();

        // StopAsync() implementation
        sb.AppendLine("    public async Task StopAsync()");
        sb.AppendLine("    {");
        var stopCount = AppendMethodInvokes(2, model.Methods.Where(x => x is StopMethodModel));
        sb.AppendLine("    }");
        sb.AppendLine();

        // StartAsync() implementation
        sb.AppendLine("    public async Task StartAsync()");
        sb.AppendLine("    {");
        AppendMethodInvokes(2, model.Methods.Where(x => _TypesIncludingInStartMethod.Contains(x.GetType())));
        if (stopCount == 0) sb.AppendLine("        Context.DeclareStopped();");
        sb.AppendLine("    }");

        // structure tail
        sb.AppendLine("}");

        return sb.ToString();

        // method invokes implementation
        int AppendMethodInvokes(int indent, IEnumerable<ScopeMethodModel> models)
        {
            var count = 0;
            var indentStr = new string(' ', indent * 4);
            foreach (var methodModel in models)
            {
                count++;
                sb.Append(indentStr).AppendLine("{");
                foreach (var line in _EmitMethod(methodModel)) sb.Append(indentStr).Append("    ").AppendLine(line);
                sb.Append(indentStr).AppendLine("}");
            }
            return count;
        }
    }

    private static IEnumerable<string> _EmitMethod(ScopeMethodModel model)
    {
        if (model is StartMethodModel or StopMethodModel)
        {
            yield return MethodInvoke();
        }
        else if (model is CommandHandlerMethodModel argModel)
        {
            var actionParamModel = argModel.HasCommandModelArg || argModel.SplitArgs.Length > 0
                ? "model"
                : "_";
            var actionParamIsCallback = argModel.HasIsCallbackArg ? "isCallback" : "_";
            yield return $"Essentials.StartupService.TryHandleCommand(" +
                $"{argModel.Command.ToLiteral()}, ({actionParamModel}, {actionParamIsCallback}) => {{";
            var argTexts = new List<string>();
            if (argModel.HasCommandModelArg) argTexts.Add(actionParamModel);
            if (argModel.HasIsCallbackArg) argTexts.Add(actionParamIsCallback);
            foreach (var (name, typeName, hasDefaultValue, defaultValue) in argModel.SplitArgs)
            {
                var existsText = "exists_" + name;
                var isTypeMatchText = "isTypeMatch_" + name;
                var valueText = "value_" + name;
                yield return $"    var ({(hasDefaultValue ? existsText : "_")}, {isTypeMatchText}) = model.TryGetArgumentValue<{typeName}>(\"{name}\", out var {valueText});";
                yield return $"    if (!{isTypeMatchText}) throw new InvalidCastException(\"Argument type mismatch\");";
                argTexts.Add(hasDefaultValue ? $"{existsText} ? {valueText} : {defaultValue.ToPrimitive() ?? "default"}" : valueText);
            }
            yield return MethodInvoke("    ", argTexts);
            yield return "}, true);";
        }
        else if (model is DependencyInjectionMethodModel diModel)
        {
            var awaitable = diModel.Awaitable;
            if (awaitable) yield return "await Task.Run(() => {";
            var indentStr = awaitable ? "    " : "";
            if (awaitable) yield return $"{indentStr}Func<{diModel.ParameterType}, Task>";
            else yield return $"{indentStr}Action<{diModel.ParameterType}>";
            yield return $"{indentStr}    action = {diModel.MethodName};";
            yield return $"{indentStr}var result = DependencyGroups.InvokeInjection(action, " +
                         $"{diModel.Identifier.ToLiteral()}, " +
                         $"(AttributeTargets){diModel.Targets});";
            var logStr = diModel.Identifier + "@" + diModel.Targets;
            yield return $"{indentStr}if (result) Context.Trace(\"Dependency injection success: {logStr}\");";
            yield return $"{indentStr}else Context.Warn(\"Dependency injection failed: {logStr}\");";
            if (awaitable) yield return "});";
        }
        else if (model is NewDependencyInjectionPointModel newDiModel)
        {
            yield return $"{(model.Awaitable ? "await " : "")}" + $"{model.MethodName}_InvokeInjection_{newDiModel.Identifier.InjectionMethodSuffix()}();";
        }
        yield break;
        string MethodInvoke(string prefix = "", params IEnumerable<string> args)
            => $"{prefix}{(model.Awaitable ? "await " : "")}{model.MethodName}({string.Join(", ", args)});";
    }
}
