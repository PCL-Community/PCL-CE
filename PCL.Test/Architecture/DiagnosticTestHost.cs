using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;

namespace PCL.Test.Analyzers;

internal static class DiagnosticTestHost
{
    private static readonly MetadataReference[] References =
    [
        MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(ImmutableList<>).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Lang).Assembly.Location),
        MetadataReference.CreateFromFile(
            Path.Combine(
                Path.GetDirectoryName(typeof(object).Assembly.Location)!,
                "System.Runtime.dll")),
        MetadataReference.CreateFromFile(
            Path.Combine(
                Path.GetDirectoryName(typeof(object).Assembly.Location)!,
                "System.Collections.dll"))
    ];

    private static CSharpCompilation Compile(string source)
    {
        var compilation = CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(source, path: "Input.cs")],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS9248")
            .ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
        return compilation;
    }

    internal static Diagnostic[] Generate(string source, params IIncrementalGenerator[] generators)
    {
        var driver = CSharpGeneratorDriver.Create(generators);
        var result = driver.RunGenerators(Compile(source)).GetRunResult();
        foreach (var generator in result.Results)
            Assert.IsNull(generator.Exception, generator.Exception?.ToString());
        return [.. result.Diagnostics.OrderBy(d => d.Location.SourceSpan.Start)];
    }

    internal static async Task<Diagnostic[]> Analyze(
        string source,
        DiagnosticAnalyzer analyzer,
        string? dictionary = null)
    {
        var options =
            new AnalyzerOptions(dictionary == null ? [] : [new DictionaryFile(dictionary)]);
        var diagnostics = await Compile(source)
            .WithAnalyzers([analyzer], options)
            .GetAnalyzerDiagnosticsAsync();
        return [.. diagnostics.OrderBy(d => d.Location.SourceSpan.Start)];
    }

    private sealed class DictionaryFile(string xml) : AdditionalText
    {
        public override string Path => "Languages/zh-CN.axaml";

        public override SourceText GetText(CancellationToken cancellationToken = default)
        {
            return SourceText.From(xml);
        }
    }
}