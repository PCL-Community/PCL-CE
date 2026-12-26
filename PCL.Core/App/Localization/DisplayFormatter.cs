using System;
using System.Globalization;
using Humanizer;
using PCL.Core.IO;

namespace PCL.Core.App.Localization;

internal class DisplayFormatter(CultureInfo culture)
{
    internal CultureInfo Culture { get; } = culture;
    internal virtual IFormatProvider Provider => Culture;

    internal virtual bool UsesMyriadGrouping =>
        Culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
        || Culture.Name is "ja-JP" or "ko-KR";

    internal static DisplayFormatter ForCulture(CultureInfo culture)
    {
        return culture.Name == "lzh"
            ? new LiteraryChineseFormatter(culture)
            : new DisplayFormatter(culture);
    }

    internal virtual string Format<T>(T value, string? format) where T : IFormattable
    {
        return value.ToString(format, Culture);
    }

    internal virtual string Duration(
        TimeSpan span,
        int precision,
        TimeUnit maxUnit,
        TimeUnit minUnit)
    {
        return span.Humanize(precision, maxUnit: maxUnit, minUnit: minUnit, culture: Culture);
    }

    internal virtual string FileSize(long length, int startUnit)
    {
        return ByteStream.GetReadableLength(length, startUnit, Culture);
    }
}