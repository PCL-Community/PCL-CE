using System;
using System.Globalization;
using Humanizer;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App.Localization;

namespace PCL.Test.App.Localization;

[TestClass]
[DoNotParallelize]
public sealed class LiteraryChineseFormatTest
{
    private readonly CultureInfo _original = Lang.Culture;

    [TestInitialize]
    public void Initialize()
    {
        Lang.SyncCulture(CultureInfo.GetCultureInfo("lzh"));
    }

    [TestCleanup]
    public void Cleanup()
    {
        Lang.SyncCulture(_original);
    }

    [TestMethod]
    [DataRow(0L, "零")]
    [DataRow(12L, "十二")]
    [DataRow(110L, "一百一十")]
    [DataRow(-1010L, "負一千零一十")]
    [DataRow(100010001L, "一億零一萬零一")]
    [DataRow(1000000000123L, "一兆零一百二十三")]
    public void CountsUseChinesePlaceValues(long count, string expected)
    {
        Assert.AreEqual(expected, Lang.Number(count, "N0"));
    }

    [TestMethod]
    public void FormattingKeepsIdentifiersAndExplicitNumericCodesIntact()
    {
        var text = string.Format(Lang.Formatter.Provider, "{0} 共{1}案 {2:X4}", "1.20.3", 32, 255);
        Assert.AreEqual("1.20.3 共三十二案 00FF", text);
    }

    [TestMethod]
    public void QuantitiesRespectPrecisionAndUnits()
    {
        Assert.AreEqual("百分之十點〇五", Lang.Number(0.1005m, "P2"));
        Assert.AreEqual("零點〇", Lang.Number(0m, "N1"));
        Assert.AreEqual("一點五 KiB", Lang.FileSize(1536));
        Assert.AreEqual(
            "一日一時辰二十分",
            Lang.TimeSpan(
                new TimeSpan(1, 2, 5, 0),
                3,
                false,
                TimeUnit.Day,
                TimeUnit.Minute));
    }

    [TestMethod]
    [DataRow(0, "零秒")]
    [DataRow(2, "二秒")]
    [DataRow(30, "三十秒")]
    [DataRow(432, "半刻")]
    [DataRow(864, "一刻")]
    [DataRow(1296, "一刻半")]
    [DataRow(3600, "半時辰")]
    [DataRow(4320, "五刻")]
    [DataRow(7200, "一時辰")]
    [DataRow(10800, "一時辰半")]
    [DataRow(96192, "一日一時辰三刻")]
    public void PlayTimeUsesShichenAndKe(int seconds, string expected)
    {
        var span = TimeSpan.FromSeconds(seconds);
        Assert.AreEqual(expected, Lang.TimeSpan(span, 3, false, TimeUnit.Day, TimeUnit.Second));
    }

    [TestMethod]
    public void DurationRespectsPrecisionAndUnitBounds()
    {
        var span = TimeSpan.FromDays(1) + TimeSpan.FromHours(2) + TimeSpan.FromSeconds(864);
        Assert.AreEqual("一日", Lang.TimeSpan(span, 1, false));
        Assert.AreEqual("一日一時辰", Lang.TimeSpan(-span, 2, false));
        Assert.AreEqual("十三時辰一刻", Lang.TimeSpan(span, 2, false, TimeUnit.Hour));
        Assert.AreEqual(
            "一百刻",
            Lang.TimeSpan(TimeSpan.FromDays(1), 1, false, TimeUnit.Minute, TimeUnit.Minute));
        Assert.AreEqual("頃刻", Lang.TimeSpan(TimeSpan.FromSeconds(45), addAffixes: false));
    }

    [TestMethod]
    [DataRow(2026, 9, 15, "丙午年八月初五日")]
    [DataRow(2012, 3, 1, "壬辰年二月初九日")]
    [DataRow(2014, 1, 10, "癸巳年臘月初十日")]
    [DataRow(2026, 1, 18, "乙巳年冬月三十日")]
    [DataRow(2026, 1, 19, "乙巳年臘月初一日")]
    [DataRow(2026, 2, 16, "乙巳年臘月廿九日")]
    [DataRow(2026, 2, 17, "丙午年正月初一日")]
    [DataRow(2025, 7, 24, "乙巳年六月三十日")]
    [DataRow(2025, 7, 25, "乙巳年閏六月初一日")]
    [DataRow(2025, 8, 23, "乙巳年七月初一日")]
    public void DateUsesLunarMonthsAndYears(
        int year,
        int month,
        int day,
        string expected)
    {
        Assert.AreEqual(expected, Lang.Date(new DateTime(year, month, day), "d"));
    }

    [TestMethod]
    [DataRow(23, 0, 0, "子初初刻")]
    [DataRow(23, 59, 59, "子初四刻")]
    [DataRow(0, 0, 0, "子正初刻")]
    [DataRow(1, 0, 0, "丑初初刻")]
    [DataRow(6, 14, 23, "卯正初刻")]
    [DataRow(6, 14, 24, "卯正一刻")]
    [DataRow(11, 28, 48, "午初二刻")]
    [DataRow(12, 43, 12, "午正三刻")]
    [DataRow(12, 57, 35, "午正三刻")]
    [DataRow(12, 57, 36, "午正四刻")]
    [DataRow(13, 0, 0, "未初初刻")]
    public void TimeUsesHundredKeDays(
        int hour,
        int minute,
        int second,
        string expected)
    {
        var date = new DateTime(2026, 2, 17, hour, minute, second);
        Assert.AreEqual(expected, Lang.Date(date, "T"));
        Assert.AreEqual(expected, string.Format(Lang.Formatter.Provider, "{0:t}", date));
    }

    [TestMethod]
    public void DateKeepsTheLocalDayAcrossTimeZoneOffsets()
    {
        var date = new DateTimeOffset(2026, 2, 17, 0, 5, 0, TimeSpan.FromHours(8));
        Assert.AreEqual("丙午年正月初一日 子正初刻", Lang.Date(date, "g"));
        Assert.AreEqual("子正初刻", Lang.Date(date, "T"));
        Assert.AreEqual("丙午年正月初一日", string.Format(Lang.Formatter.Provider, "{0:d}", date));
    }

    [TestMethod]
    public void DatesOutsideTheLunarCalendarRangeKeepGregorianDates()
    {
        Assert.AreEqual("〇〇〇一年一月一日", Lang.Date(DateTime.MinValue, "d"));
        Assert.AreEqual("九九九九年十二月三十一日", Lang.Date(DateTime.MaxValue, "d"));
    }

    [TestMethod]
    public void DatePreservesLocalClockAndOtherCultures()
    {
        var date = new DateTimeOffset(2026, 1, 23, 16, 10, 0, TimeSpan.FromHours(8));
        Assert.AreEqual("乙巳年臘月初五日 申正初刻", Lang.Date(date));
        Assert.AreEqual("2026-01-23", Lang.Date(date, "yyyy-MM-dd"));

        Assert.AreEqual("16:10:00 +08:00", Lang.Date(date, "HH:mm:ss zzz"));

        Lang.SyncCulture(CultureInfo.GetCultureInfo("en-US"));
        Assert.AreEqual("1.5 KiB", Lang.FileSize(1536));
        Assert.AreEqual("2 hours", Lang.TimeSpan(TimeSpan.FromHours(2), addAffixes: false));
        Assert.AreEqual("1,000", Lang.Number(1000, "N0"));
        Assert.AreEqual("1/23/2026", Lang.Date(date, "d"));
    }
}