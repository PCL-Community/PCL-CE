using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Humanizer;
using PCL.Core.IO;

namespace PCL.Core.App.Localization;

internal sealed partial class LiteraryChineseFormatter(CultureInfo culture)
    : DisplayFormatter(culture), IFormatProvider, ICustomFormatter
{
    private const long TicksPerShichen = TimeSpan.TicksPerDay / 12;
    private const long TicksPerKe = TimeSpan.TicksPerDay / 100;
    private const long TicksPerFen = TicksPerKe / 60;

    private const string HeavenlyStems = "甲乙丙丁戊己庚辛壬癸";
    private const string EarthlyBranches = "子丑寅卯辰巳午未申酉戌亥";
    private const string Months = "正二三四五六七八九十冬臘";

    private static readonly ChineseLunisolarCalendar _Calendar = new();

    private static readonly string[] _Days =
    [
        "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
        "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
        "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
    ];

    internal override IFormatProvider Provider => this;
    internal override bool UsesMyriadGrouping => true;

    public object? GetFormat(Type? formatType)
    {
        return formatType == typeof(ICustomFormatter)
            ? this
            : Culture.GetFormat(formatType);
    }

    public string Format(string? format, object? arg, IFormatProvider? formatProvider)
    {
        return arg switch
        {
            DateTime
                or DateTimeOffset
                or byte
                or sbyte
                or short
                or ushort
                or int
                or uint
                or long
                or ulong
                or decimal
                or float
                or double
                => Format((IFormattable)arg, format),
            IFormattable value
                => value.ToString(format, this),
            _
                => arg?.ToString() ?? string.Empty
        };
    }

    internal override string Format<T>(T value, string? format)
    {
        return value is DateTime or DateTimeOffset
            ? _Date(value, format ?? "G")
            : _Number(value, format);
    }

    private string _Date(IFormattable value, string format)
    {
        var date = value is DateTimeOffset offset
            ? offset.DateTime
            : (DateTime)value;

        return format switch
        {
            "d" or "D"
                => _LunarDate(date),
            "t" or "T"
                => _Time(date),
            "g" or "G" or "f" or "F"
                => $"{_LunarDate(date)} {_Time(date)}",
            _
                => value.ToString(format, Culture)
        };
    }

    private static string _Time(DateTime date)
    {
        var branch = EarthlyBranches[(date.Hour + 1) / 2 % EarthlyBranches.Length];
        var half = date.Hour % 2 == 0 ? '正' : '初';
        var ticks = date.TimeOfDay.Ticks % TimeSpan.TicksPerHour;
        var ke = "初一二三四"[(int)(ticks / TicksPerKe)];

        return $"{branch}{half}{ke}刻";
    }

    private static string _LunarDate(DateTime date)
    {
        if (date < _Calendar.MinSupportedDateTime || date > _Calendar.MaxSupportedDateTime)
        {
            var text = date.ToString("yyyy年M月d日", CultureInfo.InvariantCulture);
            return _Digits()
                .Replace(text, m => m.Length == 4 ? _Serial(m.Value) : _Cardinal(m.Value));
        }

        var year = _Calendar.GetSexagenaryYear(date);
        var stem = HeavenlyStems[_Calendar.GetCelestialStem(year) - 1];
        var branch = EarthlyBranches[_Calendar.GetTerrestrialBranch(year) - 1];

        var month = _Calendar.GetMonth(date);
        var leapMonth = _Calendar.GetLeapMonth(_Calendar.GetYear(date));
        var prefix = month == leapMonth ? "閏" : "";
        if (leapMonth > 0 && month >= leapMonth)
            month--;

        var day = _Calendar.GetDayOfMonth(date);
        return $"{stem}{branch}年{prefix}{Months[month - 1]}月{_Days[day - 1]}日";
    }

    private string _Number(IFormattable value, string? format)
    {
        if (!_IsQuantityFormat(format))
            return value.ToString(format, Culture);

        var text = value.ToString(format, CultureInfo.InvariantCulture).Replace(",", "");
        if (text.EndsWith(" %", StringComparison.Ordinal))
            text = text[0] == '-' ? $"負百分之{text[1..^2]}" : $"百分之{text[..^2]}";

        return _Quantities(text);
    }

    private static bool _IsQuantityFormat(string? format)
    {
        return string.IsNullOrEmpty(format)
            || (format[0] is 'N' or 'n' or 'P' or 'p' or 'F' or 'f'
                && !format.AsSpan(1).ContainsAnyExceptInRange('0', '9'));
    }

    internal override string Duration(
        TimeSpan span,
        int precision,
        TimeUnit maxUnit,
        TimeUnit minUnit)
    {
        var result = new StringBuilder();
        var ticks = span.Ticks;

        if (maxUnit >= TimeUnit.Month)
        {
            const decimal daysPerMonth = 365.2425m / 12;
            var months = (long)((span.Days + 1) / daysPerMonth);

            if (maxUnit >= TimeUnit.Year)
                Append(months / 12, "年");
            if (minUnit <= TimeUnit.Month)
                Append(maxUnit == TimeUnit.Month ? months : months % 12, "月");

            ticks -= (long)(months * daysPerMonth) * TimeSpan.TicksPerDay;
        }

        if (maxUnit == TimeUnit.Week || minUnit == TimeUnit.Week)
            Take(TimeUnit.Week, 7 * TimeSpan.TicksPerDay, "週");

        Take(TimeUnit.Day, TimeSpan.TicksPerDay, "日");

        if (minUnit <= TimeUnit.Hour)
        {
            if (maxUnit >= TimeUnit.Hour)
                TakeWithHalf(TicksPerShichen, "時辰");
            if (maxUnit >= TimeUnit.Minute)
                TakeWithHalf(TicksPerKe, "刻");
        }

        if (minUnit == TimeUnit.Minute || ticks >= TimeSpan.TicksPerMinute)
            Take(TimeUnit.Minute, TicksPerFen, "分");

        Take(TimeUnit.Second, TimeSpan.TicksPerSecond, "秒");
        Take(TimeUnit.Millisecond, TimeSpan.TicksPerMillisecond, "毫秒");

        if (result.Length > 0)
            return result.ToString();

        return span == TimeSpan.Zero ? "零秒" : "頃刻";

        void Take(TimeUnit unit, long size, string name)
        {
            if (unit < minUnit || unit > maxUnit || precision <= 0)
                return;

            Append(ticks / size, name);
            ticks %= size;
        }

        void TakeWithHalf(long size, string name)
        {
            var remainder = ticks % size;
            var half = remainder == size / 2;

            Append(ticks / size, name, half);
            ticks = half ? 0 : remainder;
        }

        void Append(long count, string unit, bool half = false)
        {
            if (precision <= 0 || (count == 0 && !half))
                return;

            if (count == 0)
            {
                result.Append('半').Append(unit);
            }
            else
            {
                result.Append(_Cardinal(count.ToString(CultureInfo.InvariantCulture))).Append(unit);
                if (half)
                    result.Append('半');
            }

            precision--;
        }
    }

    internal override string FileSize(long length, int startUnit)
    {
        return _Quantities(
            ByteStream.GetReadableLength(length, startUnit, CultureInfo.InvariantCulture));
    }

    private static string _Quantities(string text)
    {
        return _Digits()
            .Replace(
                text,
                m => m.Index > 0 && text[m.Index - 1] == '.'
                    ? _Serial(m.Value)
                    : _Cardinal(m.Value))
            .Replace('.', '點')
            .Replace('-', '負');
    }

    private static string _Serial(string digits)
    {
        return string.Create(
            digits.Length,
            digits,
            static (output, input) =>
            {
                for (var i = 0; i < input.Length; i++)
                    output[i] = "〇一二三四五六七八九"[input[i] - '0'];
            });
    }

    private static string _Cardinal(string digits)
    {
        const string units = " 十百千";
        const string groups = " 萬億兆京垓秭穰";

        if (digits.Length > groups.Length * 4)
            return _Serial(digits);

        var result = new StringBuilder();
        var pendingZero = false;
        var hasGroup = false;

        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[i];
            var position = digits.Length - i - 1;
            var unit = position % 4;

            if (digit == '0')
            {
                pendingZero = result.Length > 0;
            }
            else
            {
                if (pendingZero)
                    result.Append('零');
                if (digit != '1' || unit != 1 || result.Length != 0)
                    result.Append("零一二三四五六七八九"[digit - '0']);
                if (unit != 0)
                    result.Append(units[unit]);

                hasGroup = true;
                pendingZero = false;
            }

            if (unit == 0 && position > 0 && hasGroup)
            {
                result.Append(groups[position / 4]);
                hasGroup = false;
            }
        }

        return result.Length == 0 ? "零" : result.ToString();
    }

    [GeneratedRegex("[0-9]+")]
    private static partial Regex _Digits();
}