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
using PCL.SourceGenerators;

namespace PCL.Test.Analyzers;

internal static class DiagnosticTestHost
{
    private static readonly MetadataReference[] References =
    [
        MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
        MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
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
        return CSharpCompilation.Create(
            "Sample",
            [CSharpSyntaxTree.ParseText(source, path: "Input.cs")],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }

    internal static Diagnostic[] Generate(string source, params IIncrementalGenerator[] generators)
    {
        var compilation = Compile(source);
        if (generators.Any(g => g is ConfigGenerator))
            compilation = compilation.AddSyntaxTrees(
                CSharpSyntaxTree.ParseText(
                    /* language=CSHARP */
                    """
                    using System.Collections.Generic;
                    namespace PCL.Core.App.Configuration;
                    public sealed partial class ConfigService
                    {
                        static readonly HashSet<string> _KeySet = [];
                        static readonly Dictionary<string, ConfigItem> _Items = [];
                        public static ConfigItem<T> GetConfigItem<T>(string key) => (ConfigItem<T>)_Items[key];
                        public static void RegisterObserver(IConfigScope scope, ConfigObserver observer) { }
                    }
                    """,
                    path: "ConfigService.cs"));
        if (generators.Any(g => g is DependencyCollectorGenerator))
            compilation = compilation.AddSyntaxTrees(
                CSharpSyntaxTree.ParseText(
                    /* language=CSHARP */
                    """
                    namespace PCL.Core.App.IoC;
                    public static partial class DependencyGroups
                    {
                        public static bool InvokeInjection(System.Delegate injection, string id, System.AttributeTargets targets)
                            => _GroupMap.ContainsKey(id);
                    }
                    """,
                    path: "DependencyGroups.cs"));

        var result = CSharpGeneratorDriver
            .Create(generators)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _)
            .GetRunResult();
        foreach (var generator in result.Results)
            Assert.IsNull(generator.Exception, generator.Exception?.ToString());
        var errors = output
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Where(d => d.Id != "CS9248" || !result.Diagnostics.Any(r => r.Location == d.Location))
            .ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
        return [.. result.Diagnostics.OrderBy(d => d.Location.SourceSpan.Start)];
    }

    internal static async Task<Diagnostic[]> Analyze(
        string source,
        DiagnosticAnalyzer analyzer,
        string? dictionary = null)
    {
        var options =
            new AnalyzerOptions(dictionary == null ? [] : [new DictionaryFile(dictionary)]);
        var compilation = Compile(source);
        var errors = compilation
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS9248")
            .ToArray();
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors.Select(d => d.ToString())));
        var diagnostics = await compilation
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