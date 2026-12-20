// SPDX-License-Identifier: Apache-2.0
// Adapted from Apache Maven ComparableVersion (The Apache Software Foundation):
// https://github.com/apache/maven/blob/maven-3.9.9/maven-artifact/src/main/java/org/apache/maven/artifact/versioning/ComparableVersion.java

using System.Globalization;
using System.Numerics;

namespace PCL;

internal sealed class MavenComparableVersion : IComparable<MavenComparableVersion>
{
    private readonly ListItem _items = [];

    public MavenComparableVersion(string version)
    {
        version = version.ToLowerInvariant();
        var list = _items;
        var stack = new Stack<ListItem>();
        stack.Push(list);
        var isDigit = false;
        var start = 0;

        for (var index = 0; index < version.Length; index++)
        {
            var character = version[index];
            if (character is '.' or '-')
            {
                list.Add(index == start ? NumericItem.Zero : ParseItem(isDigit, version[start..index]));
                start = index + 1;
                if (character == '-')
                {
                    var child = new ListItem();
                    list.Add(child);
                    list = child;
                    stack.Push(list);
                }
            }
            else if (character is >= '0' and <= '9')
            {
                if (!isDigit && index > start)
                {
                    if (list.Count > 0)
                    {
                        var child = new ListItem();
                        list.Add(child);
                        list = child;
                        stack.Push(list);
                    }
                    list.Add(new StringItem(version[start..index], true));
                    start = index;
                    var digits = new ListItem();
                    list.Add(digits);
                    list = digits;
                    stack.Push(list);
                }
                isDigit = true;
            }
            else
            {
                if (isDigit && index > start)
                {
                    list.Add(ParseItem(true, version[start..index]));
                    start = index;
                    var child = new ListItem();
                    list.Add(child);
                    list = child;
                    stack.Push(list);
                }
                isDigit = false;
            }
        }

        if (version.Length > start)
        {
            if (!isDigit && list.Count > 0)
            {
                var child = new ListItem();
                list.Add(child);
                list = child;
                stack.Push(list);
            }
            list.Add(ParseItem(isDigit, version[start..]));
        }
        while (stack.Count > 0)
            stack.Pop().Normalize();
    }

    public int CompareTo(MavenComparableVersion? other) => other is null ? 1 : _items.CompareTo(other._items);

    private static IItem ParseItem(bool digit, string value)
        => digit ? new NumericItem(value) : new StringItem(value, false);

    private interface IItem
    {
        bool IsNull { get; }
        int CompareTo(IItem? other);
    }

    private sealed class NumericItem(string value) : IItem
    {
        public static readonly NumericItem Zero = new("0");
        private readonly BigInteger _value = BigInteger.Parse(value, CultureInfo.InvariantCulture);
        public bool IsNull => _value.IsZero;

        public int CompareTo(IItem? other) => other switch
        {
            null => _value.IsZero ? 0 : 1,
            NumericItem number => _value.CompareTo(number._value),
            _ => 1
        };
    }

    private sealed class StringItem : IItem
    {
        private static readonly string[] Qualifiers = ["alpha", "beta", "milestone", "rc", "snapshot", "", "sp"];
        private readonly string _value;

        public StringItem(string value, bool followedByDigit)
        {
            if (followedByDigit && value.Length == 1)
                value = value switch { "a" => "alpha", "b" => "beta", "m" => "milestone", _ => value };
            _value = value switch { "ga" or "final" or "release" => "", "cr" => "rc", _ => value };
        }

        public bool IsNull => _value.Length == 0;

        public int CompareTo(IItem? other) => other switch
        {
            null => string.CompareOrdinal(ComparableQualifier(_value), "5"),
            NumericItem => -1,
            StringItem text => string.CompareOrdinal(ComparableQualifier(_value), ComparableQualifier(text._value)),
            ListItem => -1,
            _ => throw new InvalidOperationException("Invalid Maven version item")
        };

        private static string ComparableQualifier(string value)
        {
            var index = Array.IndexOf(Qualifiers, value);
            return index < 0 ? $"{Qualifiers.Length}-{value}" : index.ToString(CultureInfo.InvariantCulture);
        }
    }

    private sealed class ListItem : List<IItem>, IItem
    {
        public bool IsNull => Count == 0;

        public int CompareTo(IItem? other)
        {
            if (other is null)
            {
                foreach (var item in this)
                {
                    var comparison = item.CompareTo(null);
                    if (comparison != 0)
                        return comparison;
                }
                return 0;
            }
            if (other is NumericItem)
                return -1;
            if (other is StringItem)
                return 1;
            if (other is not ListItem list)
                throw new InvalidOperationException("Invalid Maven version item");
            for (var index = 0; index < Math.Max(Count, list.Count); index++)
            {
                var left = index < Count ? this[index] : null;
                var right = index < list.Count ? list[index] : null;
                var comparison = left?.CompareTo(right) ?? -(right?.CompareTo(null) ?? 0);
                if (comparison != 0)
                    return comparison;
            }
            return 0;
        }

        public void Normalize()
        {
            for (var index = Count - 1; index >= 0; index--)
            {
                if (this[index].IsNull)
                    RemoveAt(index);
                else if (this[index] is not ListItem)
                    break;
            }
        }
    }
}
