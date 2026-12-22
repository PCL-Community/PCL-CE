using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PCL.Diagnostics;

namespace PCL.SourceGenerators;

/// <summary>为 <see cref="LocalizedPropertyAttribute" /> 标注的 partial 属性生成本地化 getter。</summary>
[Generator(LanguageNames.CSharp)]
public sealed class LocalizedPropertyGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var properties = context
            .SyntaxProvider
            .ForAttributeWithMetadataName(
                AttributeNames.LocalizedProperty,
                static (node, _) => node is PropertyDeclarationSyntax,
                static (ctx, _) => (Property: (IPropertySymbol)ctx.TargetSymbol,
                    Attribute: ctx.Attributes[0]));

        context.RegisterSourceOutput(
            properties,
            static (spc, input) =>
            {
                var (property, attribute) = input;
                if (attribute.ConstructorArguments.Length == 0) return;
                var key = attribute.ConstructorArguments[0].Value as string;
                if (string.IsNullOrWhiteSpace(key))
                {
                    spc.ReportDiagnostic(
                        Diagnostic.Create(
                            DiagnosticRules.EmptyResourceKey,
                            attribute
                                .ApplicationSyntaxReference?.GetSyntax(spc.CancellationToken)
                                .GetLocation()));
                    return;
                }

                var type = property.ContainingType;
                if (!property.IsPartialDefinition
                    || !SharedExtensions.IsPartialClassChain(type)
                    || property.DeclaredAccessibility != Accessibility.Public
                    || property.IsStatic
                    || property.Type.SpecialType != SpecialType.System_String
                    || !property.IsReadOnly)
                {
                    spc.ReportDiagnostic(
                        Diagnostic.Create(
                            DiagnosticRules.LocalizedProperty,
                            property.Locations[0],
                            property.Name));
                    return;
                }

                var source = new StringBuilder();
                var indent = type.GenerateTypeHeader(source);
                source
                    .Append(' ', indent * 4)
                    .Append("public partial ")
                    .Append(property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))
                    .Append(' ')
                    .Append(property.Name)
                    .AppendLine();
                source.Append(' ', indent * 4).AppendLine("{");
                source
                    .Append(' ', (indent + 1) * 4)
                    .Append("get => global::PCL.Core.App.Localization.Lang.Text(")
                    .Append(key!.ToLiteral())
                    .AppendLine(");");
                source.Append(' ', indent * 4).AppendLine("}");
                for (var i = indent - 1; i >= 0; i--)
                    source.Append(' ', i * 4).AppendLine("}");

                spc.AddSource(
                    $"{type.Name}.{property.Name}.Localized.g.cs",
                    source.ToString());
            });
    }
}