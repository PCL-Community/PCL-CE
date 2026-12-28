using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace PCL.Core.Minecraft.ModParser.Metadata;

/// <summary>Helpers for forward-only, allocation-light reading of lenient JSON with <see cref="Utf8JsonReader"/>.</summary>
internal static class Json
{
    private static readonly JsonReaderOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Creates a reader positioned on the root value.</summary>
    /// <exception cref="InvalidDataException">The content is empty.</exception>
    public static Utf8JsonReader ReadRoot(ReadOnlySpan<byte> utf8)
    {
        var reader = new Utf8JsonReader(utf8.StartsWith(Encoding.UTF8.Preamble) ? utf8[3..] : utf8, Options);
        if (!reader.Read())
        {
            throw new InvalidDataException("The JSON document is empty.");
        }

        return reader;
    }

    /// <summary>Creates a reader positioned inside the root object.</summary>
    /// <exception cref="InvalidDataException">The root value is not an object.</exception>
    public static Utf8JsonReader ReadRootObject(ReadOnlySpan<byte> utf8)
    {
        var reader = ReadRoot(utf8);
        return reader.TokenType == JsonTokenType.StartObject ? reader : throw new InvalidDataException("The JSON root is not an object.");
    }

    /// <summary>Advances to the next property name of the current object; <see langword="false"/> at its end.</summary>
    public static bool NextProperty(ref Utf8JsonReader reader) =>
        reader.Read() && reader.TokenType == JsonTokenType.PropertyName;

    /// <summary>Advances to the next item of the current array; <see langword="false"/> at its end.</summary>
    public static bool NextItem(ref Utf8JsonReader reader) =>
        reader.Read() && reader.TokenType != JsonTokenType.EndArray;

    /// <summary>Reads a property value; enters it when it is an object, otherwise skips it.</summary>
    public static bool EnterObject(ref Utf8JsonReader reader) => Enter(ref reader, JsonTokenType.StartObject);

    /// <summary>Reads a property value; enters it when it is an array, otherwise skips it.</summary>
    public static bool EnterArray(ref Utf8JsonReader reader) => Enter(ref reader, JsonTokenType.StartArray);

    /// <summary>Reads a property value as text: strings, numbers and booleans; <see langword="null"/> otherwise.</summary>
    public static string? ReadString(ref Utf8JsonReader reader)
    {
        reader.Read();
        return GetString(ref reader);
    }

    /// <summary>The current scalar token as text; containers are skipped and yield <see langword="null"/>.</summary>
    public static string? GetString(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number or JsonTokenType.True or JsonTokenType.False:
                return Encoding.UTF8.GetString(reader.ValueSpan);
            default:
                reader.Skip();
                return null;
        }
    }

    /// <summary>Reads a property value as strings: a string, or the string items of an array.</summary>
    public static List<string> ReadStrings(ref Utf8JsonReader reader)
    {
        var strings = new List<string>();
        reader.Read();
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            AddIfNotEmpty(strings, GetString(ref reader));
            return strings;
        }

        while (NextItem(ref reader))
        {
            AddIfNotEmpty(strings, GetString(ref reader));
        }

        return strings;
    }

    /// <summary>
    /// Reads a list of people: a string, an array of strings or <c>{"name": ...}</c> objects (Fabric <c>authors</c>),
    /// or an object keyed by name (Quilt <c>contributors</c>).
    /// </summary>
    public static List<string> ReadPeople(ref Utf8JsonReader reader)
    {
        var people = new List<string>();
        reader.Read();
        switch (reader.TokenType)
        {
            case JsonTokenType.StartArray:
                while (NextItem(ref reader))
                {
                    AddIfNotEmpty(people, reader.TokenType == JsonTokenType.StartObject ? ReadNameProperty(ref reader) : GetString(ref reader));
                }

                break;
            case JsonTokenType.StartObject:
                while (NextProperty(ref reader))
                {
                    AddIfNotEmpty(people, reader.GetString());
                    SkipValue(ref reader);
                }

                break;
            default:
                AddIfNotEmpty(people, GetString(ref reader));
                break;
        }

        return people;
    }

    /// <summary>
    /// Reads a version range: a string, an array of alternatives (joined with <c> || </c>), or a Quilt
    /// <c>{"any": [...]}</c> / <c>{"all": [...]}</c> object.
    /// </summary>
    public static string? ReadVersionRange(ref Utf8JsonReader reader)
    {
        reader.Read();
        switch (reader.TokenType)
        {
            case JsonTokenType.StartArray:
                return Join(" || ", ReadItems(ref reader));
            case JsonTokenType.StartObject:
                string? range = null;
                while (NextProperty(ref reader))
                {
                    var separator = reader.ValueTextEquals("any"u8) ? " || " : reader.ValueTextEquals("all"u8) ? " " : null;
                    if (separator is null)
                    {
                        SkipValue(ref reader);
                    }
                    else if (EnterArray(ref reader))
                    {
                        range = Join(separator, ReadItems(ref reader));
                    }
                }

                return range;
            default:
                return GetString(ref reader);
        }

        static List<string> ReadItems(ref Utf8JsonReader reader)
        {
            var items = new List<string>();
            while (NextItem(ref reader))
            {
                AddIfNotEmpty(items, GetString(ref reader));
            }

            return items;
        }

        static string? Join(string separator, List<string> items) => items.Count == 0 ? null : string.Join(separator, items);
    }

    /// <summary>
    /// Reads an icon path: a string, or a size-keyed object such as <c>{"32": "small.png", "128": "large.png"}</c>
    /// (picking the largest declared size).
    /// </summary>
    public static string? ReadIconPath(ref Utf8JsonReader reader)
    {
        reader.Read();
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                var single = reader.GetString();
                return string.IsNullOrWhiteSpace(single) ? null : single.Trim();
            case JsonTokenType.StartObject:
                string? best = null;
                var bestSize = -1;
                while (NextProperty(ref reader))
                {
                    var parsedSize = int.TryParse(reader.GetString(), out var size) ? size : 0;
                    var value = ReadString(ref reader);
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }

                    if (best is null || parsedSize >= bestSize)
                    {
                        best = value.Trim();
                        bestSize = parsedSize;
                    }
                }

                return best;
            default:
                reader.Skip();
                return null;
        }
    }

    /// <summary>Skips a property value.</summary>
    public static void SkipValue(ref Utf8JsonReader reader)
    {
        reader.Read();
        reader.Skip();
    }

    private static string? ReadNameProperty(ref Utf8JsonReader reader)
    {
        string? name = null;
        while (NextProperty(ref reader))
        {
            if (reader.ValueTextEquals("name"u8))
            {
                name = ReadString(ref reader);
            }
            else
            {
                SkipValue(ref reader);
            }
        }

        return name;
    }

    private static void AddIfNotEmpty(List<string> list, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            list.Add(value.Trim());
        }
    }

    private static bool Enter(ref Utf8JsonReader reader, JsonTokenType start)
    {
        reader.Read();
        if (reader.TokenType == start)
        {
            return true;
        }

        reader.Skip();
        return false;
    }
}
