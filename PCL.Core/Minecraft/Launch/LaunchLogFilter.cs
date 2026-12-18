using System;
using System.IO;

namespace PCL.Core.Minecraft.Launch;

/// <summary>日志与崩溃报告中的用户名、访问令牌脱敏。</summary>
public static class LaunchLogFilter
{
    public static string FilterUserName(string raw, char filterChar)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            var name = Path.GetFileName(profile);
            if (name.Length > 0)
                raw = raw.Replace(
                    profile,
                    profile[..^name.Length] + new string(filterChar, name.Length),
                    StringComparison.OrdinalIgnoreCase);
        }

        var user = Environment.UserName;
        if (string.IsNullOrEmpty(user)) return raw;
        var mask = new string(filterChar, user.Length);
        foreach (
            var prefix in new[]
            {
                "/home/",
                "/Users/",
                @"\Users\"
            })
        {
            var suffix = prefix[^1];
            raw = raw.Replace(
                prefix + user + suffix,
                prefix + mask + suffix,
                StringComparison.OrdinalIgnoreCase);
        }

        return raw;
    }

    public static string FilterAccessToken(
        string raw,
        char filterChar,
        string? knownToken = null,
        string? knownUuid = null)
    {
        const string marker = "accessToken ";
        var index = raw.IndexOf(marker, StringComparison.Ordinal);
        while (index >= 0)
        {
            var start = index + marker.Length;
            var end = raw.IndexOf(' ', start);
            if (end < 0) end = raw.Length;
            var length = end - start;
            if (length > 10)
            {
                var token = raw[start..end];
                raw = raw[..start]
                    + token[..5]
                    + new string(filterChar, length - 10)
                    + token[^5..]
                    + raw[end..];
                end = start + length;
            }

            index = raw.IndexOf(marker, end, StringComparison.Ordinal);
        }

        return knownToken is not { Length: >= 10 }
            || !raw.Contains(knownToken, StringComparison.OrdinalIgnoreCase)
            || string.Equals(knownUuid, knownToken, StringComparison.OrdinalIgnoreCase)
                ? raw
                : raw.Replace(
                    knownToken,
                    knownToken[..5]
                    + new string(filterChar, knownToken.Length - 10)
                    + knownToken[^5..],
                    StringComparison.OrdinalIgnoreCase);
    }
}