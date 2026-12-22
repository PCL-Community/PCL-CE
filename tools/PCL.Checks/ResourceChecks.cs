using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;

internal static partial class ResourceChecks
{
    private const string Languages = "PCL.Localization/Languages";
    private const string Assets = "PCL.Launcher/Assets";

    private static readonly XName Key = XName.Get(
        "Key",
        "http://schemas.microsoft.com/winfx/2006/xaml");

    public static void Run(List<string> errors, string[][] symbols)
    {
        if (symbols.Length == 0)
            throw new InvalidDataException("未获取启动器的条件编译符号。");
        var configurations = symbols
            .Select(set =>
                new CSharpParseOptions(LanguageVersion.Preview, preprocessorSymbols: set))
            .ToArray();
        var keys = CheckLanguages(errors);
        var hints = typeof(States)
            .GetNestedType("HintStatesGroup", BindingFlags.Public | BindingFlags.NonPublic)!
            .GetProperties()
            .SelectMany(property => property.CustomAttributes)
            .Where(attr => attr.AttributeType.IsGenericType
                && attr.AttributeType.GetGenericTypeDefinition() == typeof(ConfigItemAttribute<>))
            .Select(attr => (string)attr.ConstructorArguments[0].Value!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (
            var project in new[]
            {
                "PCL.Launcher",
                "PCL.Launcher.Core",
                "PCL.Core",
                "PCL.Core.UI",
                "PCL.Platform"
            })
        foreach (var file in Sources(project))
        {
            if (file.EndsWith(".axaml", StringComparison.Ordinal))
            {
                var document = XDocument.Load(file, LoadOptions.SetLineInfo);
                foreach (var attr in document.Descendants().Attributes())
                {
                    var line = ((IXmlLineInfo)attr).LineNumber;
                    if (attr.Name.LocalName == "RelativeSetup" && !hints.Contains(attr.Value))
                        errors.Add($"{file}({line}) 提示 {attr.Value} 未在 Hint 组中注册。");
                    foreach (Match match in LocalizationExpression().Matches(attr.Value))
                        CheckKey(match.Groups[1].Value, line);
                    CheckAsset(attr.Value, line);
                }
            }
            else if (project == "PCL.Launcher")
            {
                var text = File.ReadAllText(file);
                var seen = new HashSet<int>();
                foreach (var configuration in configurations)
                {
                    var root = CSharpSyntaxTree.ParseText(text, configuration).GetRoot();
                    foreach (var literal in
                             root.DescendantNodes().OfType<LiteralExpressionSyntax>())
                        if (literal.IsKind(SyntaxKind.StringLiteralExpression)
                            && seen.Add(literal.SpanStart))
                            CheckAsset(literal.Token.ValueText, Line(literal));
                    if (!root.ContainsDirectives) break;
                }
            }

            continue;

            void CheckKey(string key, int line)
            {
                if (!keys.Contains(key))
                    errors.Add($"{file}({line}) 简体中文字典中缺少 {key}。");
            }

            void CheckAsset(string value, int line)
            {
                if (project != "PCL.Launcher")
                    return;
                var path = value switch
                {
                    _ when value.StartsWith("lucide/", StringComparison.Ordinal) =>
                        $"{Assets}/IconPacks/{value}.svg",
                    _ when value.StartsWith("Blocks/", StringComparison.Ordinal) =>
                        $"{Assets}/Images/{value}",
                    _ => null
                };
                if (path != null && !File.Exists(path))
                    errors.Add($"{file}({line}) 找不到资源 {path}。");
            }
        }
    }

    private static int Line(SyntaxNode node)
    {
        return node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    }

    private static IEnumerable<string> Sources(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
            if (Path.GetExtension(file) is ".cs" or ".axaml")
                yield return file;

        foreach (var child in Directory.EnumerateDirectories(directory))
            if (Path.GetFileName(child) is not ("bin" or "obj" or "publish"))
                foreach (var file in Sources(child))
                    yield return file;
    }

    private static HashSet<string> CheckLanguages(List<string> errors)
    {
        var dictionaries = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Languages, "*.axaml"))
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            dictionaries.Add(Path.GetFileNameWithoutExtension(file), keys);
            var document = XDocument.Load(file, LoadOptions.SetLineInfo);
            foreach (var element in document.Root!.Elements())
            {
                var key = element.Attribute(Key)?.Value;
                var line = ((IXmlLineInfo)element).LineNumber;
                if (element.Name.LocalName != "String")
                {
                    if (key != null)
                        errors.Add(
                            $"{file}({line}) 语言资源 {key} 应为字符串，实际为 {element.Name.LocalName}。");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(key)
                    || !key.Contains('.')
                    || key.Any(char.IsWhiteSpace))
                    errors.Add($"{file}({line}) 资源键“{key}”应以句点分组，且不得含空白字符。");
                else if (!keys.Add(key))
                    errors.Add($"{file}({line}) 资源键 {key} 重复。");
            }
        }

        foreach (var language in LocalizationService.SupportedLanguages)
        {
            _ = CultureInfo.GetCultureInfo(language.CultureName);
            if (!dictionaries.ContainsKey(language.Code))
                errors.Add($"缺少语言字典 {Languages}/{language.Code}.axaml。");
        }

        if (LocalizationService.DefaultLanguageCode != "zh-CN"
            || !dictionaries.TryGetValue("zh-CN", out var basis)
            || basis.Count == 0
            || !dictionaries.TryGetValue("en-US", out var english))
            throw new InvalidDataException("请确认 zh-CN 是基础语言，并提供 zh-CN 和 en-US 字典。");

        errors.AddRange(
            basis
                .Except(english)
                .Select(missing => $"en-US 缺少资源键 {missing}。"));
        foreach (var (language, keys) in dictionaries)
            errors.AddRange(
                keys
                    .Except(basis)
                    .Select(extra => $"{language} 使用了基础字典中不存在的键 {extra}。"));
        return basis;
    }

    [GeneratedRegex(@"\{loc:Loc\s+([A-Za-z0-9_.]+)\s*\}")]
    private static partial Regex LocalizationExpression();
}