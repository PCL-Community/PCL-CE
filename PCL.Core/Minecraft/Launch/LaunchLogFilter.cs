using System;
using System.IO;

namespace PCL.Core.Minecraft.Launch;

/// <summary>日志与崩溃报告中的用户名、访问令牌脱敏。</summary>
public static class LaunchLogFilter
{
    public static string FilterUserName(string raw, char filterChar)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(profile) || !raw.Contains(profile, StringComparison.Ordinal))
            return raw;

        var userName = Path.GetFileName(profile);
        return string.IsNullOrEmpty(userName)
            ? raw
            : raw.Replace(
                profile,
                profile.Replace(userName, new string(filterChar, userName.Length)),
                StringComparison.Ordinal);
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