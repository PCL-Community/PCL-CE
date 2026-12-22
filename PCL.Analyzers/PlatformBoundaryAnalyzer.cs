using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using PCL.Diagnostics;
using static PCL.Diagnostics.DiagnosticRules;

namespace PCL.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PlatformBoundaryAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    [
        ProcessRule,
        DetectionRule,
        KindRule,
        InvalidException,
        SuppressionRule,
        OsVersionRule,
        NativeImportRule,
        UnusedException,
        DuplicateException
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze
            | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            switch (compilation.AssemblyName)
            {
                case "PCL.Core.UI":
                    RegisterProcessChecks(start);
                    break;
                case "PCL.Core":
                case "PCL.Launcher.Core":
                    new PlatformChecks(compilation).Register(start);
                    break;
                default:
                    return;
            }

            RegisterSuppressionChecks(start);
        });
    }

    private void RegisterSuppressionChecks(CompilationStartAnalysisContext start)
    {
        var suppress = start.Compilation.GetTypeByMetadataName(
            "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute");
        var unconditional = start.Compilation.GetTypeByMetadataName(
            "System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessageAttribute");
        start.RegisterSyntaxNodeAction(
            context =>
            {
                var attribute = (AttributeSyntax)context.Node;
                if (attribute.ArgumentList is not { Arguments.Count: >= 2 } list)
                    return;

                var model = context.SemanticModel;
                var type = model.GetSymbolInfo(attribute, context.CancellationToken)
                    .Symbol?.ContainingType;
                if (!Same(type, suppress) && !Same(type, unconditional))
                    return;

                var argument = list.Arguments.FirstOrDefault(a =>
                        a.NameColon?.Name.Identifier.ValueText == "checkId")
                    ?? list.Arguments[1];
                if (model.GetConstantValue(argument.Expression, context.CancellationToken).Value is
                    not string check)
                    return;

                var id = check.Split(':')[0].Trim();
                if (SupportedDiagnostics.Any(rule =>
                        rule.Id == id && rule.DefaultSeverity == DiagnosticSeverity.Error))
                    context.ReportDiagnostic(
                        Diagnostic.Create(SuppressionRule, attribute.GetLocation(), id));
            },
            SyntaxKind.Attribute);
    }

    private static bool Same(ISymbol? left, ISymbol? right)
    {
        return left != null && SymbolEqualityComparer.Default.Equals(left, right);
    }

    private static IMethodSymbol? Method(IOperation operation)
    {
        return operation switch
        {
            IInvocationOperation call => call.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null
        };
    }

    private static Location MethodLocation(IOperation operation)
    {
        var node = operation.Syntax;
        if (node is InvocationExpressionSyntax invocation)
            node = invocation.Expression;
        return (node is MemberAccessExpressionSyntax access ? access.Name : node).GetLocation();
    }

    private static void RegisterProcessChecks(CompilationStartAnalysisContext start)
    {
        var process = start.Compilation.GetTypeByMetadataName("System.Diagnostics.Process");
        var info = start.Compilation.GetTypeByMetadataName("System.Diagnostics.ProcessStartInfo");

        start.RegisterOperationAction(
            context =>
            {
                var operation = context.Operation;
                var method = Method(operation);
                if (method?.Name == "Start" && Same(method.ContainingType, process))
                    context.ReportDiagnostic(
                        Diagnostic.Create(ProcessRule, MethodLocation(operation)));
                else if ((operation is IObjectCreationOperation && Same(operation.Type, process))
                         || Same(operation.Type, info))
                    context.ReportDiagnostic(
                        Diagnostic.Create(ProcessRule, operation.Syntax.GetLocation()));
            },
            OperationKind.Invocation,
            OperationKind.MethodReference,
            OperationKind.ObjectCreation,
            OperationKind.PropertyReference,
            OperationKind.FieldReference,
            OperationKind.ParameterReference,
            OperationKind.LocalReference);

        start.RegisterSyntaxNodeAction(
            context =>
            {
                var node = (IdentifierNameSyntax)context.Node;
                if (node.FirstAncestorOrSelf<UsingDirectiveSyntax>() != null)
                    return;
                if (node
                        .FirstAncestorOrSelf<ObjectCreationExpressionSyntax>()
                        ?.Type.Span.Contains(node.Span)
                    == true)
                    return;
                if (Same(
                        context.SemanticModel.GetSymbolInfo(node, context.CancellationToken).Symbol,
                        info))
                    context.ReportDiagnostic(Diagnostic.Create(ProcessRule, node.GetLocation()));
            },
            SyntaxKind.IdentifierName);
    }

    private sealed class PlatformChecks(Compilation compilation)
    {
        private readonly INamedTypeSymbol? _apiAccess = compilation.AssemblyName == "PCL.Core"
            ? compilation.GetTypeByMetadataName(AttributeNames.AllowPlatformApi)
            : null;

        private readonly ConcurrentDictionary<Location, string> _declared = new();

        private readonly INamedTypeSymbol? _dllImport =
            compilation.GetTypeByMetadataName("System.Runtime.InteropServices.DllImportAttribute");

        private readonly INamedTypeSymbol? _kind =
            compilation.GetTypeByMetadataName("PCL.Core.Platform.PlatformKind");

        private readonly INamedTypeSymbol? _kindAccess = compilation.AssemblyName == "PCL.Core"
            ? compilation.GetTypeByMetadataName(AttributeNames.AllowPlatformKind)
            : null;

        private readonly INamedTypeSymbol? _libraryImport =
            compilation.GetTypeByMetadataName(
                "System.Runtime.InteropServices.LibraryImportAttribute");

        private readonly INamedTypeSymbol? _nativeAccess = compilation.AssemblyName == "PCL.Core"
            ? compilation.GetTypeByMetadataName(AttributeNames.AllowNativeImport)
            : null;

        private readonly INamedTypeSymbol? _os =
            compilation.GetTypeByMetadataName("System.OperatingSystem");

        private readonly INamedTypeSymbol? _runtime =
            compilation.GetTypeByMetadataName("System.Runtime.InteropServices.RuntimeInformation");

        private readonly ConcurrentDictionary<Location, byte> _used = new();

        public void Register(CompilationStartAnalysisContext start)
        {
            start.RegisterOperationAction(
                CheckCall,
                OperationKind.Invocation,
                OperationKind.MethodReference);
            start.RegisterOperationAction(CheckOsVersion, OperationKind.PropertyReference);
            start.RegisterSymbolAction(
                ctx => CheckAttributes(ctx.Symbol, ctx.ReportDiagnostic, ctx.CancellationToken),
                SymbolKind.Method,
                SymbolKind.Property,
                SymbolKind.Field);
            start.RegisterOperationAction(
                ctx =>
                {
                    // LibraryImport generates a local DllImport stub inside the partial
                    // implementation.
                    if (ctx.IsGeneratedCode
                        && ctx
                            .ContainingSymbol.GetAttributes()
                            .Any(a => Same(a.AttributeClass, _libraryImport)))
                        return;
                    CheckAttributes(
                        ((ILocalFunctionOperation)ctx.Operation).Symbol,
                        ctx.ReportDiagnostic,
                        ctx.CancellationToken);
                },
                OperationKind.LocalFunction);
            start.RegisterCompilationEndAction(ctx =>
            {
                foreach (var entry in _declared)
                    if (!_used.ContainsKey(entry.Key))
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(UnusedException, entry.Key, entry.Value));
            });

            start.RegisterSyntaxNodeAction(CheckKind, SyntaxKind.IdentifierName);
            start.RegisterOperationAction(
                CheckKindValue,
                OperationKind.PropertyReference,
                OperationKind.Invocation,
                OperationKind.FieldReference);
        }

        private bool IsDetection(IMethodSymbol method)
        {
            return (Same(method.ContainingType, _os)
                    && method.IsStatic
                    && method.Name.StartsWith("Is", StringComparison.Ordinal))
                || (Same(method.ContainingType, _runtime) && method.Name == "IsOSPlatform");
        }

        private static bool HasReason(TypedConstant argument)
        {
            return argument.Value is string reason && !string.IsNullOrWhiteSpace(reason);
        }

        private bool Matches(AttributeData attribute, IMethodSymbol method)
        {
            var args = attribute.ConstructorArguments;
            if (!Same(attribute.AttributeClass, _apiAccess)
                || args.Length != 4
                || !Same(args[0].Value as ITypeSymbol, method.ContainingType)
                || args[1].Value as string != method.Name
                || !HasReason(args[2])
                || args[3].IsNull
                || args[3].Kind != TypedConstantKind.Array)
                return false;

            var types = args[3].Values;
            if (types.Length != method.Parameters.Length)
                return false;
            return !types
                .Where((t, i) => !Same(t.Value as ITypeSymbol, method.Parameters[i].Type))
                .Any();
        }

        private void CheckOsVersion(OperationAnalysisContext context)
        {
            var reference = (IPropertyReferenceOperation)context.Operation;
            if (reference.Property.Name != "Platform"
                || !Same(reference.Property.ContainingType, _os))
                return;

            var receiver = reference.Instance switch
            {
                IConditionalAccessInstanceOperation
                    => ConditionalReceiver(reference),
                IInstanceReferenceOperation
                    when reference.Parent is IPropertySubpatternOperation subpattern
                    => PatternInput(subpattern.Parent),
                _
                    => reference.Instance
            };
            if (receiver is IPropertyReferenceOperation { Property.Name: "OSVersion" } version
                && Same(
                    version.Property.ContainingType,
                    compilation.GetTypeByMetadataName("System.Environment")))
                context.ReportDiagnostic(
                    Diagnostic.Create(OsVersionRule, MethodLocation(reference)));
        }

        private static IOperation? ConditionalReceiver(IOperation operation)
        {
            for (var parent = operation.Parent; parent != null; parent = parent.Parent)
                if (parent is IConditionalAccessOperation access)
                    return access.Operation;
            return null;
        }

        private static IOperation? PatternInput(IOperation? pattern)
        {
            while (pattern is IPatternOperation)
                pattern = pattern.Parent;
            return pattern switch
            {
                IIsPatternOperation test
                    => test.Value,
                ISwitchExpressionArmOperation { Parent: ISwitchExpressionOperation expression }
                    => expression.Value,
                IPatternCaseClauseOperation { Parent.Parent: ISwitchOperation statement }
                    => statement.Value,
                IPropertySubpatternOperation property
                    => property.Member,
                _
                    => null
            };
        }

        private void CheckAttributes(
            ISymbol symbol,
            Action<Diagnostic> report,
            CancellationToken token)
        {
            var attributes = symbol.GetAttributes();
            if (attributes.IsEmpty || symbol is IMethodSymbol { PartialDefinitionPart: not null })
                return;

            var import = attributes.FirstOrDefault(a => Same(a.AttributeClass, _libraryImport))
                ?? attributes.FirstOrDefault(a => Same(a.AttributeClass, _dllImport));
            HashSet<ISymbol>? permissions = null;
            foreach (var attribute in attributes)
            {
                var type = attribute.AttributeClass;
                if (!Same(type, _apiAccess)
                    && !Same(type, _kindAccess)
                    && !Same(type, _nativeAccess))
                    continue;
                if (attribute.ApplicationSyntaxReference is not { } syntax)
                    continue;

                var location = syntax.GetSyntax(token).GetLocation();
                var args = attribute.ConstructorArguments;
                ISymbol? permission = null;
                if (Same(type, _apiAccess))
                {
                    if (args.Length == 4
                        && args[0].Value is INamedTypeSymbol owner
                        && args[1].Value is string name)
                        permission = owner
                            .GetMembers(name)
                            .OfType<IMethodSymbol>()
                            .FirstOrDefault(method =>
                                IsDetection(method) && Matches(attribute, method));
                }
                else if (args.Length == 1 && HasReason(args[0]))
                {
                    permission = type;
                }

                if (permission == null)
                    report(Diagnostic.Create(InvalidException, location));
                else if (!(permissions ??= new HashSet<ISymbol>(SymbolEqualityComparer.Default))
                         .Add(permission))
                    report(Diagnostic.Create(DuplicateException, location));
                else if (!Same(type, _nativeAccess) || import == null)
                    _declared.TryAdd(location, type!.Name);
            }

            if (import?.ApplicationSyntaxReference is { } declaration
                && (_nativeAccess == null || permissions?.Contains(_nativeAccess) != true))
                report(
                    Diagnostic.Create(
                        NativeImportRule,
                        declaration.GetSyntax(token).GetLocation(),
                        symbol.Name));
        }

        private bool Use(AttributeData? permission)
        {
            if (permission?.ApplicationSyntaxReference is not { } syntax)
                return false;
            _used.TryAdd(Location.Create(syntax.SyntaxTree, syntax.Span), 0);
            return true;
        }

        private bool HasPermission(ISymbol? symbol, Func<AttributeData, bool> matches)
        {
            if (symbol is IParameterSymbol parameter)
                symbol = parameter.ContainingSymbol;
            return Use(symbol?.GetAttributes().FirstOrDefault(matches))
                || (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol property }
                    && Use(property.GetAttributes().FirstOrDefault(matches)));
        }

        private static ISymbol Owner(OperationAnalysisContext context)
        {
            for (var current = context.Operation.Parent; current != null; current = current.Parent)
                if (current is ILocalFunctionOperation local)
                    return local.Symbol;
            return context.ContainingSymbol;
        }

        private void CheckCall(OperationAnalysisContext context)
        {
            var method = Method(context.Operation);
            if (method == null || !IsDetection(method))
                return;
            if (HasPermission(Owner(context), attr => Matches(attr, method)))
                return;
            context.ReportDiagnostic(
                Diagnostic.Create(
                    DetectionRule,
                    MethodLocation(context.Operation),
                    method.ContainingType.Name + "." + method.Name));
        }

        private bool AllowsKind(ISymbol? symbol)
        {
            return HasPermission(
                symbol,
                attr => Same(attr.AttributeClass, _kindAccess)
                    && attr.ConstructorArguments.Length == 1
                    && HasReason(attr.ConstructorArguments[0]));
        }

        private void CheckKind(SyntaxNodeAnalysisContext context)
        {
            var name = (IdentifierNameSyntax)context.Node;
            if (name.IsVar
                || name.FirstAncestorOrSelf<UsingDirectiveSyntax>() != null
                || !Same(
                    context.SemanticModel.GetSymbolInfo(name, context.CancellationToken).Symbol,
                    _kind))
                return;

            var declaration = name
                .Ancestors()
                .FirstOrDefault(node =>
                    node is MemberDeclarationSyntax
                        or LocalFunctionStatementSyntax
                        or AccessorDeclarationSyntax);
            var member = declaration is BaseMethodDeclarationSyntax
                or PropertyDeclarationSyntax
                or AccessorDeclarationSyntax
                or LocalFunctionStatementSyntax
                ? context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken)
                : context.ContainingSymbol;
            if (!AllowsKind(member))
                context.ReportDiagnostic(Diagnostic.Create(KindRule, name.GetLocation()));
        }

        private void CheckKindValue(OperationAnalysisContext context)
        {
            var operation = context.Operation;
            if (!Same(operation.Type, _kind)
                || (operation is IFieldReferenceOperation
                    {
                        Field.ContainingType.TypeKind: TypeKind.Enum
                    }
                    && operation.Syntax is MemberAccessExpressionSyntax)
                || AllowsKind(Owner(context)))
                return;
            context.ReportDiagnostic(Diagnostic.Create(KindRule, operation.Syntax.GetLocation()));
        }
    }
}