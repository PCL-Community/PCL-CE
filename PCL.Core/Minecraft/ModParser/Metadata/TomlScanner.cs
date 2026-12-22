using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Text;

namespace PCL.Core.Minecraft.ModParser.Metadata;

internal enum TomlToken
{
    /// <summary>A <c>[table]</c> header.</summary>
    Table,

    /// <summary>A <c>[[array.of.tables]]</c> header.</summary>
    ArrayTable,

    /// <summary>A <c>key = value</c> pair.</summary>
    KeyValue,
}

/// <summary>
/// A forward-only, allocation-free and error-tolerant scanner for the TOML used by <c>mods.toml</c>.
/// It reports table headers and key/value pairs; values are decoded only on demand.
/// Malformed lines are skipped rather than rejected, because real-world mod metadata is often sloppy.
/// </summary>
internal ref struct TomlScanner
{
    private readonly ReadOnlySpan<byte> _text;
    private int _position;
    private ReadOnlySpan<byte> _value;
    private ValueKind _valueKind;

    public TomlScanner(ReadOnlySpan<byte> text) =>
        _text = text.StartsWith(Encoding.UTF8.Preamble) ? text[3..] : text;

    private enum ValueKind
    {
        Other,
        Scalar,
        Array,
        Basic,
        Literal,
        MultilineBasic,
        MultilineLiteral,
    }

    public TomlToken Token { get; private set; }

    /// <summary>The table name of a header, or the key of a key/value pair (surrounding quotes removed).</summary>
    public ReadOnlySpan<byte> Name { get; private set; }

    /// <summary>Advances to the next header or key/value pair.</summary>
    public bool Read()
    {
        while (_position < _text.Length)
        {
            switch (_text[_position])
            {
                case (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n':
                    _position++;
                    continue;
                case (byte)'#':
                    SkipLine();
                    continue;
                case (byte)'[':
                    ReadHeader();
                    return true;
            }

            if (TryReadKeyValue())
            {
                return true;
            }

            SkipLine();
        }

        return false;
    }

    /// <summary>The value of the current pair when it is a string; otherwise <see langword="null"/>.</summary>
    public readonly string? GetString() => _valueKind switch
    {
        ValueKind.Basic => Unescape(_value),
        ValueKind.MultilineBasic => Unescape(TrimLeadingNewline(_value)),
        ValueKind.Literal => Encoding.UTF8.GetString(_value),
        ValueKind.MultilineLiteral => Encoding.UTF8.GetString(TrimLeadingNewline(_value)),
        _ => null,
    };

    /// <summary>The value of the current pair when it is a boolean; otherwise <see langword="null"/>.</summary>
    public readonly bool? GetBoolean() =>
        _valueKind != ValueKind.Scalar ? null
        : _value.SequenceEqual("true"u8) ? true
        : _value.SequenceEqual("false"u8) ? false
        : null;

    /// <summary>The strings of the current pair: the string itself, or the string items of an array.</summary>
    public readonly List<string> GetStrings()
    {
        var strings = new List<string>();
        if (GetString() is { } single)
        {
            strings.Add(single);
        }
        else if (_valueKind == ValueKind.Array)
        {
            var items = new TomlScanner(_value[1..]);
            while (items._position < items._text.Length)
            {
                switch (items._text[items._position])
                {
                    case (byte)'"' or (byte)'\'':
                        items.ReadValue();
                        strings.Add(items.GetString()!);
                        break;
                    case (byte)'[' or (byte)'{':
                        items.SkipCompound(); // Nested arrays and tables carry no plain strings.
                        break;
                    case (byte)'#':
                        items._position = items.LineEnd();
                        break;
                    default:
                        items._position++;
                        break;
                }
            }
        }

        return strings;
    }

    private void ReadHeader()
    {
        var isArray = _position + 1 < _text.Length && _text[_position + 1] == '[';
        var line = _text[(_position + (isArray ? 2 : 1))..LineEnd()];
        var close = line.IndexOf((byte)']');
        Name = (close < 0 ? line : line[..close]).Trim(" \t"u8);
        Token = isArray ? TomlToken.ArrayTable : TomlToken.Table;
        SkipLine();
    }

    private bool TryReadKeyValue()
    {
        var line = _text[_position..LineEnd()];
        var keyEnd = line[0] is (byte)'"' or (byte)'\'' ? line[1..].IndexOf(line[0]) + 2 : 0;
        var equals = keyEnd > 0 ? line[keyEnd..].IndexOf((byte)'=') : -1;
        equals = equals < 0 ? line.IndexOf((byte)'=') : equals + keyEnd;
        if (equals <= 0)
        {
            return false;
        }

        Name = Unquote(line[..equals].Trim(" \t"u8));
        Token = TomlToken.KeyValue;
        _position += equals + 1;
        ReadValue();
        SkipLine();
        return true;
    }

    private void ReadValue()
    {
        while (_position < _text.Length && _text[_position] is (byte)' ' or (byte)'\t')
        {
            _position++;
        }

        var rest = _text[_position..];
        _valueKind = ValueKind.Other;
        if (rest.StartsWith("\"\"\""u8))
        {
            ReadString(3, ValueKind.MultilineBasic);
        }
        else if (rest.StartsWith("'''"u8))
        {
            ReadString(3, ValueKind.MultilineLiteral);
        }
        else if (rest.StartsWith("\""u8))
        {
            ReadString(1, ValueKind.Basic);
        }
        else if (rest.StartsWith("'"u8))
        {
            ReadString(1, ValueKind.Literal);
        }
        else if (!rest.IsEmpty && rest[0] is (byte)'[' or (byte)'{')
        {
            SkipCompound();
        }
        else
        {
            var end = rest.IndexOfAny("#\r\n"u8);
            _value = (end < 0 ? rest : rest[..end]).Trim(" \t"u8);
            _valueKind = ValueKind.Scalar;
        }
    }

    private void ReadString(int quotes, ValueKind kind)
    {
        var delimiter = _text.Slice(_position, quotes);
        var escapes = kind is ValueKind.Basic or ValueKind.MultilineBasic;
        var multiline = quotes == 3;
        var start = _position + quotes;
        var end = start;
        var closed = false;
        for (; end < _text.Length; end++)
        {
            var c = _text[end];
            if (escapes && c == '\\')
            {
                end++;
            }
            else if (!multiline && c is (byte)'\r' or (byte)'\n')
            {
                break; // Unterminated single-line string: tolerate it.
            }
            else if (_text[end..].StartsWith(delimiter))
            {
                closed = true;
                break;
            }
        }

        end = Math.Min(end, _text.Length);
        _value = _text[start..end];
        _valueKind = kind;
        _position = closed ? end + quotes : end;
    }

    /// <summary>Skips an array or inline table, which may span lines and contain strings and comments.</summary>
    private void SkipCompound()
    {
        var start = _position;
        var kind = _text[start] == '[' ? ValueKind.Array : ValueKind.Other;
        var depth = 0;
        while (_position < _text.Length)
        {
            switch (_text[_position])
            {
                case (byte)'[' or (byte)'{':
                    depth++;
                    _position++;
                    break;
                case (byte)']' or (byte)'}':
                    _position++;
                    if (--depth == 0)
                    {
                        _value = _text[start.._position];
                        _valueKind = kind;
                        return;
                    }

                    break;
                case (byte)'"' or (byte)'\'':
                    ReadValue();
                    break;
                case (byte)'#':
                    _position = LineEnd();
                    break;
                default:
                    _position++;
                    break;
            }
        }

        _value = _text[start..];
        _valueKind = kind;
    }

    private readonly int LineEnd()
    {
        var end = _text[_position..].IndexOfAny((byte)'\r', (byte)'\n');
        return end < 0 ? _text.Length : _position + end;
    }

    private void SkipLine()
    {
        var newline = _text[_position..].IndexOf((byte)'\n');
        _position = newline < 0 ? _text.Length : _position + newline + 1;
    }

    private static ReadOnlySpan<byte> Unquote(ReadOnlySpan<byte> key) =>
        key.Length >= 2 && key[0] is (byte)'"' or (byte)'\'' && key[^1] == key[0] ? key[1..^1] : key;

    private static ReadOnlySpan<byte> TrimLeadingNewline(ReadOnlySpan<byte> value) =>
        value.StartsWith("\r\n"u8) ? value[2..] : value.StartsWith("\n"u8) ? value[1..] : value;

    private static string Unescape(ReadOnlySpan<byte> raw)
    {
        var backslash = raw.IndexOf((byte)'\\');
        if (backslash < 0)
        {
            return Encoding.UTF8.GetString(raw);
        }

        var builder = new StringBuilder(raw.Length);
        while (backslash >= 0 && backslash + 1 < raw.Length)
        {
            builder.Append(Encoding.UTF8.GetString(raw[..backslash]));
            var escape = raw[backslash + 1];
            raw = raw[(backslash + 2)..];
            switch (escape)
            {
                case (byte)'n': builder.Append('\n'); break;
                case (byte)'t': builder.Append('\t'); break;
                case (byte)'r': builder.Append('\r'); break;
                case (byte)'b': builder.Append('\b'); break;
                case (byte)'f': builder.Append('\f'); break;
                case (byte)'e': builder.Append('\u001b'); break;
                case (byte)'"': builder.Append('"'); break;
                case (byte)'\\': builder.Append('\\'); break;
                case (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n':
                    raw = raw.TrimStart(" \t\r\n"u8); // Line-ending backslash: drop the line break and indentation.
                    break;
                case (byte)'u' or (byte)'U':
                    var digits = escape == 'u' ? 4 : 8;
                    if (raw.Length >= digits && Utf8Parser.TryParse(raw[..digits], out uint codePoint, out var consumed, 'X')
                        && consumed == digits && Rune.IsValid(codePoint))
                    {
                        builder.Append(char.ConvertFromUtf32((int)codePoint));
                        raw = raw[digits..];
                    }
                    else
                    {
                        builder.Append('\\').Append((char)escape);
                    }

                    break;
                default:
                    builder.Append('\\').Append((char)escape);
                    break;
            }

            backslash = raw.IndexOf((byte)'\\');
        }

        return builder.Append(Encoding.UTF8.GetString(raw)).ToString();
    }
}
