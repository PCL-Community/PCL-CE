using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using PCL.Diagnostics;
using static PCL.Diagnostics.DiagnosticRules;

namespace PCL.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class LocalizationAnalyzer : DiagnosticAnalyzer
{
    private static readonly Regex FormatItem =
        new(@"\{\{|\{([0-9]+) *(?:, *-?[0-9]+ *)?(?::[^{}]*)?\}");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    [
        UnknownResourceKey,
        FormatArguments,
        EmptyResourceKey
    ];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            const string ns = "PCL.Core.App.Localization.";
            var lang = start.Compilation.GetTypeByMetadataName(ns + "Lang");
            var attribute =
                start.Compilation.GetTypeByMetadataName(AttributeNames.LocalizedProperty);
            if (lang == null && attribute == null) return;

            var resources = ReadResources(start.Options, start.CancellationToken);
            start.RegisterOperationAction(
                ctx =>
                {
                    var call = (IInvocationOperation)ctx.Operation;
                    var method = call.TargetMethod;
                    if (method.Name is not ("Text" or "Template")
                        || !SymbolEqualityComparer.Default.Equals(method.ContainingType, lang))
                        return;

                    var key = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
                    if (key?.ConstantValue is not { HasValue: true } constant) return;
                    var count = method.Name == "Template" ? null : ArgumentCount(call);
                    Check(
                        constant.Value as string,
                        key.Syntax.GetLocation(),
                        count,
                        resources,
                        ctx.ReportDiagnostic);
                },
                OperationKind.Invocation);

            if (attribute == null) return;
            start.RegisterSymbolAction(
                ctx =>
                {
                    foreach (var data in ctx.Symbol.GetAttributes())
                    {
                        if (!SymbolEqualityComparer.Default.Equals(data.AttributeClass, attribute)
                            || data.ConstructorArguments.Length != 1
                            || data.ApplicationSyntaxReference is not { } syntax)
                            continue;
                        var key = data.ConstructorArguments[0].Value as string;
                        if (!string.IsNullOrWhiteSpace(key))
                            Check(
                                key,
                                Location.Create(syntax.SyntaxTree, syntax.Span),
                                0,
                                resources,
                                ctx.ReportDiagnostic);
                    }
                },
                SymbolKind.Property);
        });
    }

    private static Dictionary<string, int>? ReadResources(
        AnalyzerOptions options,
        CancellationToken token)
    {
        var file = options.AdditionalFiles.FirstOrDefault(f =>
            string.Equals(
                Path.GetFileName(f.Path),
                "zh-CN.axaml",
                StringComparison.OrdinalIgnoreCase));
        if (file?.GetText(token) is not { } text)
            return null;

        XDocument document;
        try
        {
            document = XDocument.Parse(text.ToString());
        }
        catch (XmlException)
        {
            // PCL.Checks reports malformed dictionaries. Avoid one missing-key error per call.
            return null;
        }

        var name = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
        var entries = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var entry in document.Root!.Elements())
        {
            if (entry.Attribute(name)?.Value is not { } key) continue;
            var required = 0;
            foreach (Match match in FormatItem.Matches(entry.Value))
                if (int.TryParse(
                        match.Groups[1].Value,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var index)
                    && index < int.MaxValue)
                    required = Math.Max(required, index + 1);
            entries[key] = required;
        }

        return entries;
    }

    private static int? ArgumentCount(IInvocationOperation call)
    {
        if (call.TargetMethod.Parameters.Length == 1) return 0;
        var args = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 1)?.Value;
        while (args is IConversionOperation conversion)
            args = conversion.Operand;
        return args switch
        {
            IArrayCreationOperation { Initializer: { } items }
                => items.ElementValues.Length,
            IArrayCreationOperation { DimensionSizes.Length: 1 } array
                => array.DimensionSizes[0].ConstantValue.Value as int?,
            ICollectionExpressionOperation collection
                when !collection.Elements.Any(e => e is ISpreadOperation)
                => collection.Elements.Length,
            IInvocationOperation
                {
                    TargetMethod:
                    {
                        Name: "Empty",
                        ContainingType.SpecialType: SpecialType.System_Array
                    }
                }
                => 0,
            _
                => null
        };
    }

    private static void Check(
        string? key,
        Location location,
        int? count,
        Dictionary<string, int>? resources,
        Action<Diagnostic> report)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            report(Diagnostic.Create(EmptyResourceKey, location));
        }
        else if (resources != null)
        {
            if (!resources.TryGetValue(key!, out var required))
                report(Diagnostic.Create(UnknownResourceKey, location, key));
            else if (count < required)
                report(Diagnostic.Create(FormatArguments, location, key, required, count));
        }
    }
}