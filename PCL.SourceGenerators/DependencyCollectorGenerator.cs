using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PCL.Diagnostics;

namespace PCL.SourceGenerators;

public readonly record struct CollectorInfo(
    INamedTypeSymbol CollectorAttrSymbol,
    ITypeSymbol DependencyType,
    string Identifier,
    AttributeTargets Targets
);

public readonly record struct DependencyMatchResult(
    ISymbol Target,
    AttributeTargets TargetType,
    AttributeData CollectorAttr,
    CollectorInfo Info
);

public readonly record struct InjectionPointInfo(
    IMethodSymbol Target,
    string Identifier
);

public readonly record struct InjectionPointMatchResult(
    InjectionPointInfo Info,
    ImmutableArray<DependencyMatchResult> Dependencies
);

[Generator(LanguageNames.CSharp)]
public sealed class DependencyCollectorGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // 收集被标记为 collector 的注解
        var collectorAttrs = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                AttributeNames.DependencyCollector,
                predicate: static (node, _) => node is ClassDeclarationSyntax, 
                transform: static (ctx, _) =>
                {
                    if (ctx.TargetSymbol is not INamedTypeSymbol attr || !attr.IsAttribute()) return default;
                    var infos = new List<CollectorInfo>();
                    foreach (var attrData in ctx.Attributes)
                    {
                        var attrClass = attrData.AttributeClass;
                        if (attrClass is null) continue;
                        // 收集注解信息
                        var dependencyType = attrClass.TypeArguments.FirstOrDefault();
                        if (dependencyType is null) continue;
                        var ctorArgs = attrData.ConstructorArguments;
                        if (ctorArgs.Length < 2
                            || ctorArgs[0].Value is not string identifier
                            || ctorArgs[1].Value is not int targets)
                            continue;
                        infos.Add(new CollectorInfo(attr, dependencyType, identifier, (AttributeTargets)targets));
                    }
                    return new KeyValuePair<INamedTypeSymbol, List<CollectorInfo>>(attr, infos);
                })
            .Where(x => x.Key is not null)
            .Collect()
            // 此处合并到 dictionary 以优化后续查找性能
            .Select(static (pairs, _) =>
            {
                var dict = new Dictionary<INamedTypeSymbol, List<CollectorInfo>>(SymbolEqualityComparer.Default);
                foreach (var pair in pairs)
                {
                    if (dict.TryGetValue(pair.Key, out var list)) list.AddRange(pair.Value);
                    else dict[pair.Key] = pair.Value;
                }
                return dict.ToImmutableDictionary(SymbolEqualityComparer.Default);
            });
        
        // 收集所有带注解的 static member
        var potentialTargets = context.SyntaxProvider.CreateSyntaxProvider(
            predicate: static (node, _) =>
            {
                // 仅支持 class, property, method
                if (node is not MemberDeclarationSyntax { AttributeLists.Count: > 0 } member) return false;
                if (node is ClassDeclarationSyntax) return true;
                if (node is PropertyDeclarationSyntax or MethodDeclarationSyntax
                    && member.Modifiers.Any(x => x.IsKind(SyntaxKind.StaticKeyword))) return true;
                return false;
            },
            transform: static (ctx, _) => ctx);
        
        // 筛选出被 collector 标记的 member
        var matches = potentialTargets.Combine(collectorAttrs)
            .SelectMany(static (pair, cancelToken) =>
            {
                var (ctx, validAttrs) = pair;
                // 从 syntax node 获取对应语义 symbol
                var symbol = ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, cancelToken);
                if (symbol is null) return [];
                // 确定目标类型
                AttributeTargets targetType = default;
                if (symbol is INamedTypeSymbol) targetType = AttributeTargets.Class;
                else if (symbol is IPropertySymbol) targetType = AttributeTargets.Property;
                else if (symbol is IMethodSymbol) targetType = AttributeTargets.Method;
                // 筛选目标所有符合条件的注解
                var results = new List<DependencyMatchResult>();
                foreach (var attrData in symbol.GetAttributes())
                {
                    if (attrData.ApplicationSyntaxReference is not { } syntax
                        || syntax.SyntaxTree != ctx.Node.SyntaxTree
                        || !ctx.Node.Span.Contains(syntax.Span))
                        continue;
                    var attr = attrData.AttributeClass;
                    if (attr is null) continue;
                    if (!validAttrs.TryGetValue(attr, out var infos)) continue;
                    results.AddRange(
                        from info in infos
                        where info.Targets.HasFlag(targetType)
                        select new DependencyMatchResult(symbol, targetType, attrData, info)
                    );
                }
                return results;
            })
            .Collect();

        var points = context
            .SyntaxProvider.CreateSyntaxProvider(
                static (node, _) => SharedExtensions.IsCallbackCandidate(node),
                static (ctx, token) =>
                {
                    var method =
                        ctx.SemanticModel.GetDeclaredSymbol(ctx.Node, token) as IMethodSymbol;
                    return (Method: method, ctx.SemanticModel.Compilation);
                })
            .SelectMany(static (input, _) =>
            {
                var (method, compilation) = input;
                var result = new List<(IMethodSymbol, AttributeData, string, Compilation)>();
                if (method == null) return result;
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var attr in method.GetAttributes())
                {
                    var role = attr.AttributeClass?.GetSimplifiedTypeName();
                    if (role is not (AttributeNames.DependencyInjectionPoint
                            or AttributeNames.LifecycleDependencyInjection)
                        || attr.ConstructorArguments.Length == 0
                        || attr.ConstructorArguments[0].Value is not string id
                        || string.IsNullOrWhiteSpace(id))
                        continue;
                    if (role == AttributeNames.DependencyInjectionPoint
                        && (id.InjectionMethodSuffix() is not { } suffix || !names.Add(suffix)))
                        continue;
                    result.Add((method, attr, id, compilation));
                }

                return result;
            })
            .Combine(collectorAttrs.Combine(matches))
            .Select(static (input, _) =>
            {
                var (method, attr, id, compilation) = input.Left;
                var batch = attr.AttributeClass!.GetSimplifiedTypeName()
                    != AttributeNames.DependencyInjectionPoint;
                var targets =
                    batch
                    && attr.ConstructorArguments.Length > 1
                    && attr.ConstructorArguments[1].Value is int mask
                        ? (AttributeTargets)mask
                        : AttributeTargets.All;
                var (collectors, registrations) = input.Right;
                var dependencies = registrations
                    .Where(d => d.Info.Identifier == id && (d.TargetType & targets) != 0)
                    .ToImmutableArray();
                var signatures = dependencies.IsEmpty
                    ?
                    from definitions in collectors.Values
                    from collector in definitions
                    where collector.Identifier == id
                    from kind in TargetKinds
                    where (collector.Targets & targets & kind) != 0
                    select (collector, kind)
                    : dependencies.Select(d => (d.Info, d.TargetType)).Distinct();
                var error = ValidateParameters(
                    compilation,
                    method,
                    signatures,
                    batch,
                    dependencies.IsEmpty);
                var match = new InjectionPointMatchResult(
                    new InjectionPointInfo(method, id),
                    error == null ? dependencies : []);
                return (Match: match, Batch: batch, Error: error);
            });
        context.RegisterSourceOutput(
            points.Where(static p => p.Error != null),
            static (spc, p) => spc.ReportDiagnostic(p.Error!));
        var injectionPointMatches = points
            .Where(static p => !p.Batch)
            .Select(static (p, _) => p.Match)
            .Collect();
        
        // 生成注入实现
        context.RegisterSourceOutput(injectionPointMatches, _GenerateDependencyInjectionMethods);

        // 保留旧生成模式以供旧组件兼容
        context.RegisterSourceOutput(matches, _GenerateDependencyGroup);
    }

    private static readonly AttributeTargets[] TargetKinds =
    [
        AttributeTargets.Method,
        AttributeTargets.Property,
        AttributeTargets.Class
    ];

    private static Diagnostic? ValidateParameters(
        Compilation compilation,
        IMethodSymbol method,
        IEnumerable<(CollectorInfo Info, AttributeTargets Kind)> signatures,
        bool batch,
        bool allowAny)
    {
        var parameters = method.Parameters;
        if (parameters.IsEmpty
            || (batch
                && (parameters.Length != 1
                    || parameters[0].Type.GetSimplifiedTypeName()
                    != "System.Collections.Immutable.ImmutableList")))
            return null;

        Diagnostic? mismatch = null;
        foreach (var ((collectorAttrSymbol, type, _, _), kind) in signatures)
        {
            var constructor = collectorAttrSymbol.InstanceConstructors.FirstOrDefault();
            if (constructor == null) continue;
            var args = constructor.Parameters.Select(p => p.Type).ToImmutableArray();
            var value = kind switch
            {
                AttributeTargets.Property => compilation
                    .GetTypeByMetadataName(
                        "PCL.Core.App.IoC.PropertyAccessor`1")
                    ?.Construct(type),
                AttributeTargets.Class => compilation
                    .GetTypeByMetadataName("System.Func`1")
                    ?.Construct(type),
                _ => type
            };
            if (value == null) continue;
            ImmutableArray<ITypeSymbol> expected;
            if (batch)
            {
                if (!args.IsEmpty)
                {
                    var metadata = args.Length == 1
                        ? args[0]
                        : compilation.CreateTupleTypeSymbol(args);
                    value = compilation.CreateTupleTypeSymbol([value, metadata]);
                }

                var list = compilation.GetTypeByMetadataName(
                    "System.Collections.Immutable.ImmutableList`1");
                if (list == null) continue;
                expected = [list.Construct(value)];
            }
            else
            {
                expected = args.Insert(0, value);
            }

            if (parameters.Length == expected.Length
                && Enumerable
                    .Range(0, parameters.Length)
                    .All(i =>
                        compilation.ClassifyConversion(parameters[i].Type, expected[i]).IsIdentity))
            {
                if (allowAny) return null;
                continue;
            }

            mismatch ??= Diagnostic.Create(
                DiagnosticRules.Injection,
                method.Locations[0],
                method.Name,
                string.Join(", ", expected.Select(t => t.ToDisplayString())));
            if (!allowAny) return mismatch;
        }

        return mismatch;
    }

    private static void _GenerateDependencyGroup(SourceProductionContext spc, ImmutableArray<DependencyMatchResult> matches)
    {
        var dependencyMap = new Dictionary<CollectorInfo, Dictionary<AttributeTargets, List<DependencyMatchResult>>>();
        foreach (var dep in matches)
        {
            var info = dep.Info;
            if (!dependencyMap.TryGetValue(info, out var map))
            {
                map = new Dictionary<AttributeTargets, List<DependencyMatchResult>>
                {
                    [AttributeTargets.Class] = [],
                    [AttributeTargets.Method] = [],
                    [AttributeTargets.Property] = []
                };
                dependencyMap[info] = map;
            }
            map[dep.TargetType].Add(dep);
        }

        var sb = new StringBuilder(1024);
        
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("// 此文件由 Source Generator 自动生成，请勿手动修改");
        sb.AppendLine();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Collections.Immutable;");
        sb.AppendLine();
        sb.AppendLine("namespace PCL.Core.App.IoC;");
        sb.AppendLine();
        sb.AppendLine("#nullable enable");
        sb.AppendLine();
        sb.AppendLine("public static partial class DependencyGroups");
        sb.AppendLine("{");
        
        sb.AppendLine("    private static readonly Dictionary<string, Dictionary<AttributeTargets, DependencyGroup>> _GroupMap = new()");
        sb.AppendLine("    {");
        
        foreach (var (info, map) in dependencyMap
            .Select(x => (x.Key, x.Value)))
        {
            sb.Append("        [").Append(info.Identifier.ToLiteral()).AppendLine("] = new()");
            sb.AppendLine("        {");
            string? typeStr = null;
            string? argTypeList = null;
            foreach (var (target, deps) in map
                .Where(x => x.Value.Count > 0)
                .Select(x => (x.Key, x.Value)))
            {
                sb.Append("            [AttributeTargets.").Append(target).Append("] = new DependencyGroup<");
                typeStr ??= info.DependencyType.GetFullyQualifiedName();
                switch (target)
                {
                    case AttributeTargets.Class:
                        sb.Append("Func<").Append(typeStr).Append(">");
                        break;
                    case AttributeTargets.Method:
                        sb.Append(typeStr);
                        break;
                    case AttributeTargets.Property:
                        sb.Append("PropertyAccessor<").Append(typeStr).Append(">");
                        break;
                }
                argTypeList ??= ((Func<string>)(() =>
                {
                    var ctor = info.CollectorAttrSymbol.InstanceConstructors.FirstOrDefault();
                    if (ctor is null) return string.Empty;
                    var args = ctor.Parameters.Select(para => para.Type.GetFullyQualifiedName()).ToList();
                    var cnt = args.Count;
                    if (cnt == 0) return string.Empty;
                    if (cnt == 1) return args[0];
                    return "(" + string.Join(", ", args) + ")";
                }))();
                if (argTypeList != string.Empty) sb.Append(", ").Append(argTypeList);
                sb.AppendLine("> { Items = [");
                foreach (var dep in deps)
                {
                    sb.Append("                (");
                    var depRef = dep.Target.GetQualifiedSymbolName();
                    switch (target)
                    {
                        case AttributeTargets.Class:
                            sb.Append("static () => new ")
                              .Append(depRef).Append("()");
                            break;
                        case AttributeTargets.Method:
                            sb.Append(depRef);
                            break;
                        case AttributeTargets.Property:
                            sb.Append("new(getter: ");
                            var prop = (IPropertySymbol)dep.Target;
                            if (prop.IsWriteOnly) sb.Append("null");
                            else sb.Append("static () => ").Append(depRef);
                            sb.Append(", setter: ");
                            if (prop.IsReadOnly) sb.Append("null");
                            else sb.Append("static value => ").Append(depRef).Append(" = value");
                            sb.Append(")");
                            break;
                    }
                    if (argTypeList != string.Empty)
                    {
                        sb.Append(", ");
                        var args = dep.CollectorAttr.ConstructorArguments.Select(arg => arg.ToCSharpString()).ToList();
                        if (args.Count == 1) sb.Append(args[0]);
                        else sb.Append("(").Append(string.Join(", ", args)).Append(")");
                    }
                    sb.AppendLine("),");
                }
                sb.AppendLine("            ] },");
            }
            sb.AppendLine("        },");
        }
        
        sb.AppendLine("    };");
        sb.AppendLine("}");
        
        spc.AddSource("DependencyGroups.g.cs", sb.ToString());
    }

    private static void _GenerateDependencyInjectionMethods(SourceProductionContext spc, ImmutableArray<InjectionPointMatchResult> matches)
    {
        foreach (var match in matches)
        {
            var sb = new StringBuilder(1024);

            // file header
            sb.AppendLine("// 此文件由 Source Generator 自动生成，请勿手动修改");
            sb.AppendLine("// <auto-generated />");
            sb.AppendLine();
            sb.AppendLine("using System;");
            sb.AppendLine("using System.Threading.Tasks;");
            sb.AppendLine($"using {AttributeNames.IocNamespace};");
            sb.AppendLine();
            sb.AppendLine("#nullable enable");
            sb.AppendLine();

            // type header
            var targetMethod = match.Info.Target;
            var indent = targetMethod.ContainingType.GenerateTypeHeader(sb);

            // method
            var indentStr = new string(' ', indent * 4);
            var targetMethodName = targetMethod.Name;
            var isStatic = targetMethod.IsStatic;
            var isAwaitable = targetMethod.IsAwaitable();
            sb
                .Append(indentStr)
                .AppendLine(
                    "[global::System.CodeDom.Compiler.GeneratedCode(\"PCL.SourceGenerators.DependencyCollectorGenerator\", \"1.0.0.0\")]");
            sb.Append(indentStr).AppendLine("[global::System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]");
            var idCode = match.Info.Identifier.InjectionMethodSuffix();
            sb.Append(indentStr).Append("private ");
            if (isStatic) sb.Append("static ");
            if (isAwaitable && !match.Dependencies.IsEmpty) sb.Append("async ");
            sb.Append(isAwaitable ? "Task " : "void ");
            sb.Append(targetMethodName).Append("_InvokeInjection_").Append(idCode).AppendLine("()");
            sb.Append(indentStr).AppendLine("{");
            if (isAwaitable && match.Dependencies.IsEmpty)
                sb.Append(indentStr).AppendLine("    return Task.CompletedTask;");
            foreach (var dep in match.Dependencies)
            {
                sb.Append(indentStr).Append("    ");
                if (isAwaitable) sb.Append("await ");
                sb.Append(targetMethodName).Append("(");
                var depRef = dep.Target.GetQualifiedSymbolName();
                switch (dep.TargetType)
                {
                    case AttributeTargets.Class:
                        sb.Append("static () => new ").Append(depRef).Append("()");
                        break;
                    case AttributeTargets.Method:
                        sb.Append(depRef);
                        break;
                    case AttributeTargets.Property:
                        sb
                            .Append("new PropertyAccessor<")
                            .Append(dep.Info.DependencyType.GetFullyQualifiedName())
                            .Append(">(getter: ");
                        var prop = (IPropertySymbol)dep.Target;
                        if (prop.IsWriteOnly) sb.Append("null");
                        else sb.Append("static () => ").Append(depRef);
                        sb.Append(", setter: ");
                        if (prop.IsReadOnly) sb.Append("null");
                        else sb.Append("static value => ").Append(depRef).Append(" = value");
                        sb.Append(")");
                        break;
                }
                foreach (var arg in dep.CollectorAttr.ConstructorArguments)
                    sb.Append(", ").Append(arg.ToCSharpString());
                sb.AppendLine(");");
            }
            sb.Append(indentStr).AppendLine("}");

            // type footer
            while (indent-- > 0) sb.Append(' ', indent * 4).AppendLine("}");

            // register source code
            spc.AddSource($"{targetMethod.GetQualifiedSymbolName()}.{idCode}.g.cs", sb.ToString());
        }
    }
}
