using System.Runtime.CompilerServices;
using Avalonia.Media;
using PCL.Core.Logging;

namespace PCL.UI.Controls;

// Adobe 这孩子打小就没有妈妈
internal static class SourceHanMetrics
{
    private static readonly HashSet<string> Prepared = new(StringComparer.OrdinalIgnoreCase);

    private static readonly FontWeight[] Weights =
    [
        FontWeight.Normal,
        FontWeight.Bold,
        FontWeight.SemiBold,
        FontWeight.Thin
    ];

    internal static void Prepare(string family)
    {
        if (!IsSourceHan(family)) return;
        lock (Prepared)
        {
            if (!Prepared.Add(family)) return;
            try
            {
                var fonts = FontManager.Current.SystemFonts;
                foreach (var weight in Weights)
                {
                    if (!fonts.TryGetGlyphTypeface(
                            family,
                            FontStyle.Normal,
                            weight,
                            FontStretch.Normal,
                            out var face)
                        || !IsSourceHan(face.FamilyName))
                        continue;

                    var metrics = face.Metrics;
                    if (metrics is not
                        {
                            DesignEmHeight: 1000,
                            Ascent: -1160,
                            Descent: 288,
                            LineGap: 0
                        })
                        continue;

                    Metrics(face) = metrics with
                    {
                        Ascent = -960,
                        Descent = 200
                    };
                }
            }
            catch (Exception ex)
            {
                LogWrapper.Warn("UI", $"无法调整 {family} 的行高，保留原始字体度量：{ex.Message}");
            }
        }
    }

    private static bool IsSourceHan(string family)
    {
        return family.StartsWith("Source Han Sans", StringComparison.OrdinalIgnoreCase)
            || family.StartsWith("Noto Sans CJK ", StringComparison.OrdinalIgnoreCase)
            || family.StartsWith("思源黑", StringComparison.Ordinal)
            || family.StartsWith("源ノ角ゴシック", StringComparison.Ordinal)
            || family.StartsWith("본고딕", StringComparison.Ordinal)
            || family is "Noto Sans SC"
                or "Noto Sans TC"
                or "Noto Sans HK"
                or "Noto Sans JP"
                or "Noto Sans KR";
    }

    // Avalonia 12.2 的 GlyphTypeface.Metrics 只读。
    // 仅在首次解析字体链时修正进程内缓存的行框，与 PCL English 对齐。
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Metrics>k__BackingField")]
    private static extern ref FontMetrics Metrics(GlyphTypeface face);
}