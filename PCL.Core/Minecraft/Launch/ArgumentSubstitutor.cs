using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using PCL.Core.Minecraft.Instance;

namespace PCL.Core.Minecraft.Launch;

/// <summary>按占位符替换启动参数 token。</summary>
public sealed class ArgumentSubstitutor(IReadOnlyDictionary<string, string> replacements)
{
    public string Replace(string text)
    {
        var result = text;
        foreach (var (key, value) in replacements)
            result = result.Replace(key, value, StringComparison.Ordinal);
        return result;
    }

    public IReadOnlyList<string> Replace(IEnumerable<string> arguments)
    {
        return [.. arguments.Select(Replace)];
    }
}

/// <summary>将命令行文本拆分为 token，支持单双引号与反斜杠转义。</summary>
public static class ArgumentTokenizer
{
    public static IReadOnlyList<string> Split(string text)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inSingle = false;
        var inDouble = false;
        var tokenStarted = false;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];

            switch (inSingle, inDouble, character)
            {
                case (_, true, '\\'):
                {
                    if (index + 1 < text.Length && text[index + 1] is '"' or '\\')
                        current.Append(text[++index]);
                    else
                        current.Append(character);
                    tokenStarted = true;
                    break;
                }

                case (_, true, '"'):
                {
                    inDouble = false;
                    break;
                }

                case (false, false, '"'):
                {
                    inDouble = true;
                    tokenStarted = true;
                    break;
                }

                case (true, _, '\''):
                {
                    inSingle = false;
                    break;
                }

                case (false, false, '\''):
                {
                    inSingle = true;
                    tokenStarted = true;
                    break;
                }

                case (true, _, _) or (_, true, _):
                {
                    current.Append(character);
                    break;
                }

                case (false, false, _) when char.IsWhiteSpace(character):
                {
                    if (tokenStarted)
                    {
                        result.Add(current.ToString());
                        current.Clear();
                        tokenStarted = false;
                    }

                    break;
                }

                default:
                {
                    current.Append(character);
                    tokenStarted = true;
                    break;
                }
            }
        }

        if (tokenStarted) result.Add(current.ToString());
        return result;
    }
}

/// <summary>检查版本 JSON 的 game 参数中是否包含某个参数。</summary>
public sealed class LaunchArgumentFeatures(MinecraftInstance instance)
{
    private readonly HashSet<string> _features =
    [
        with(StringComparer.Ordinal),
        .. _ParseFeatures(instance)
    ];

    public bool Has(string argument)
    {
        return _features.Contains(argument);
    }

    private static IEnumerable<string> _ParseFeatures(MinecraftInstance instance)
    {
        return instance switch
        {
            { IsOldJson: true }
                => ArgumentTokenizer.Split(instance.Json["minecraftArguments"]!.ToString()),

            { Json: var json } when json["arguments"]?["game"] is JsonArray array
                => array
                    .SelectMany<JsonNode?, string>(static node => node switch
                    {
                        JsonValue value
                            => [value.ToString()],
                        JsonObject obj when obj["value"] is JsonArray values
                            => values
                                .Where(static item => item is not null)
                                .Select(static item => item!.ToString()),
                        _ => []
                    }),

            _ => []
        };
    }
}