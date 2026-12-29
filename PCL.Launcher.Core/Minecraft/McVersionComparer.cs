namespace PCL;

public static class McVersionComparer
{
    public const string UNKNOWN_VERSION_KEY = "UnknownVersion";

    /// <summary>
    /// 比较两个版本名；等同 Left >= Right。 无法比较两个预发布版的大小。 支持的格式：未知版本, 1.13.2, 1.7.10-pre4, 1.8_pre,
    /// 1.14 Pre-Release 2, 1.14.4 C6
    /// </summary>
    public static bool CompareVersionGe(string left, string right)
    {
        return CompareVersion(left, right) >= 0;
    }

    /// <summary>
    /// 比较两个版本名，若 Left 较新则返回 1，相同则返回 0，Right 较新则返回 -1；等同 Left - Right。 无法比较两个预发布版的大小。
    /// 支持的格式：未知版本, 26.1-snapshot-1，1.13.2, 1.7.10-pre4, 1.8_pre, 1.14 Pre-Release 2, 1.14.4 C6
    /// </summary>
    public static int CompareVersion(string? left, string? right)
    {
        var leftUnknown = string.IsNullOrEmpty(left)
            || string.Equals(
                left,
                McInstanceInfo.UnknownVanillaName,
                StringComparison.OrdinalIgnoreCase);
        var rightUnknown = string.IsNullOrEmpty(right)
            || string.Equals(
                right,
                McInstanceInfo.UnknownVanillaName,
                StringComparison.OrdinalIgnoreCase);
        if (leftUnknown || rightUnknown)
        {
            if (leftUnknown && rightUnknown) return 0;
            return leftUnknown ? 1 : -1;
        }

        return TryCompareRelease(left!, right!, out var result)
            ? result
            : CompareWithLabels(left!, right!);
    }

    private static int CompareWithLabels(string left, string right)
    {
        left = left.ToLowerInvariant();
        right = right.ToLowerInvariant();
        var lefts =
            left.Replace("快照", "snapshot").Replace("预览版", "pre").RegexSearch("[a-z]+|[0-9]+");
        var rights = right
            .Replace("快照", "snapshot")
            .Replace("预览版", "pre")
            .RegexSearch("[a-z]+|[0-9]+");
        var i = 0;
        while (true)
        {
            if (lefts.Count - 1 < i && rights.Count - 1 < i)
                return string.CompareOrdinal(left, right) switch
                {
                    > 0 => 1,
                    < 0 => -1,
                    _ => 0
                };

            // 确定两边的数值
            var leftValue = lefts.Count - 1 < i ? "0" : lefts[i] ?? "0";
            var rightValue = rights.Count - 1 < i ? "0" : rights[i] ?? "0";
            if ((leftValue ?? "") == (rightValue ?? ""))
            {
                i += 1;
                continue;
            }

            if (leftValue == "rc")
                leftValue = (-1).ToString();
            if (leftValue == "pre")
                leftValue = (-2).ToString();
            if (leftValue == "snapshot")
                leftValue = (-3).ToString();
            if (leftValue == "experimental")
                leftValue = (-4).ToString();
            var leftValValue = LauncherText.Val(leftValue!);
            if (rightValue == "rc")
                rightValue = (-1).ToString();
            if (rightValue == "pre")
                rightValue = (-2).ToString();
            if (rightValue == "snapshot")
                rightValue = (-3).ToString();
            if (rightValue == "experimental")
                rightValue = (-4).ToString();
            var rightValValue = LauncherText.Val(rightValue!);
            if (leftValValue == 0d && rightValValue == 0d)
            {
                // 如果没有数值则直接比较字符串
                if (string.CompareOrdinal(leftValue, rightValue) > 0) return 1;

                if (string.CompareOrdinal(leftValue, rightValue) < 0) return -1;
            }
            // 如果有数值则比较数值
            // 这会使得一边是数字一边是字母时数字方更大
            else if (leftValValue > rightValValue)
            {
                return 1;
            }
            else if (leftValValue < rightValValue)
            {
                return -1;
            }

            i += 1;
        }
    }

    private static bool TryCompareRelease(string left, string right, out int result)
    {
        result = 0;
        ReadOnlySpan<char> a = left;
        ReadOnlySpan<char> b = right;
        while (!a.IsEmpty || !b.IsEmpty)
        {
            if (!ReadNumber(ref a, out var x) || !ReadNumber(ref b, out var y)) return false;
            if (x == y) continue;
            result = x.CompareTo(y);
            return true;
        }

        result = Math.Sign(string.CompareOrdinal(left, right));
        return true;

        static bool ReadNumber(ref ReadOnlySpan<char> value, out int number)
        {
            number = 0;
            if (value.IsEmpty) return true;
            var dot = value.IndexOf('.');
            var part = dot < 0 ? value : value[..dot];
            if (part.Length is 0 or > 9 || (part.Length > 1 && part[0] == '0')) return false;
            foreach (var c in part)
            {
                if (!char.IsAsciiDigit(c)) return false;
                number = number * 10 + (c - '0');
            }

            value = dot < 0 ? default : value[(dot + 1)..];
            return true;
        }
    }

    /// <summary>比较两个版本名的排序器。</summary>
    public class VersionComparer : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            return CompareVersion(x ?? "", y ?? "");
        }
    }
}