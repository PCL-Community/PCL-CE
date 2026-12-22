using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using static PCL.Diagnostics.DiagnosticRules;

namespace PCL.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncUsageAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    [
        LostSubscription,
        AsyncAction,
        NestedTask
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            var compilation = start.Compilation;
            var bus = compilation.GetTypeByMetadataName("PCL.Core.App.EventBus.EventBusService");
            var dispatcher = compilation.GetTypeByMetadataName("PCL.Core.Platform.IUiDispatcher");
            var facade = compilation.GetTypeByMetadataName("PCL.Core.UI.Threading.UiDispatcher");
            var task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            var taskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
            var action = compilation.GetTypeByMetadataName("System.Action");
            var symbols = SymbolEqualityComparer.Default;

            start.RegisterOperationAction(
                ctx =>
                {
                    var call = (IInvocationOperation)ctx.Operation;
                    var method = call.TargetMethod;
                    if (method.Name == "Subscribe"
                        && symbols.Equals(method.ContainingType, bus)
                        && Discarded(call))
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(LostSubscription, call.Syntax.GetLocation()));

                    if (method.Name != "InvokeAsync"
                        || call.Arguments.Length != 1
                        || !(symbols.Equals(method.ContainingType, dispatcher)
                            || symbols.Equals(method.ContainingType, facade)
                            || method.ContainingType.AllInterfaces.Any(i =>
                                symbols.Equals(i, dispatcher))))
                        return;

                    var argument = call.Arguments[0];
                    if (symbols.Equals(argument.Parameter?.Type, action)
                        && IsAsyncDelegate(argument.Value))
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(AsyncAction, argument.Syntax.GetLocation()));

                    if (method.ReturnType is INamedTypeSymbol { Arity: 1 } result
                        && symbols.Equals(result.OriginalDefinition, taskOfT)
                        && result.TypeArguments[0] is INamedTypeSymbol inner
                        && (symbols.Equals(inner, task)
                            || symbols.Equals(inner.OriginalDefinition, taskOfT))
                        && DropsInnerTask(call, task))
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(NestedTask, call.Syntax.GetLocation()));
                },
                OperationKind.Invocation);
        });
    }

    private static bool IsAsyncDelegate(IOperation value)
    {
        return value switch
        {
            IConversionOperation conversion => IsAsyncDelegate(conversion.Operand),
            IDelegateCreationOperation creation => IsAsyncDelegate(creation.Target),
            IAnonymousFunctionOperation lambda => lambda.Symbol.IsAsync,
            IMethodReferenceOperation reference => reference.Method.IsAsync,
            _ => false
        };
    }

    private static bool DropsInnerTask(IOperation call, INamedTypeSymbol? task)
    {
        while (call.Parent is ICoalesceOperation or IConditionalOperation
               || (call.Parent is IConditionalAccessOperation access && access.WhenNotNull == call))
        {
            call = call.Parent;
            if (SymbolEqualityComparer.Default.Equals(call.Type, task))
                return true;
        }

        switch (call.Parent)
        {
            case IConversionOperation conversion
                when SymbolEqualityComparer.Default.Equals(conversion.Type, task):
                return true;
            case IInvocationOperation { TargetMethod.Name: "ConfigureAwait" } configured:
                call = configured;
                break;
        }

        return Discarded(call.Parent as IAwaitOperation ?? call);
    }

    private static bool Discarded(IOperation operation)
    {
        return operation.Parent
            is IExpressionStatementOperation
            or ISimpleAssignmentOperation { Target: IDiscardOperation };
    }
}