using Avalonia;
using Avalonia.Controls;

namespace PCL.UI.Controls;

/// <summary>
///     下拉列表的展开根面板（模板 <c>PanPopup</c>）。
///     与直接裁剪绘制不同，这里的 <see cref="RevealFactor" /> 会改变面板量测后交给 Popup 宿主的布局高度，
///     使弹出窗口的真实下边缘逐帧跟着内容生长、越过自然高度回弹再收回；子元素始终按自然尺寸布局，
///     不会被压缩重排，只由面板自身的边界裁剪尚未露出的部分。
/// </summary>
/// <remarks>
///     露出过程中子元素始终按自然高度排列，只有面板自身的边界在变化；
///     回弹越过自然高度时，背景与外框随窗口一起略向下延伸，多出的下缘仍是完整的圆角卡片。
/// </remarks>
public class DropDownRevealPanel : Panel
{
    public static readonly StyledProperty<double> RevealFactorProperty =
        AvaloniaProperty.Register<DropDownRevealPanel, double>(nameof(RevealFactor), 1d);

    /// <summary>内容自然高度的上限（对应 <c>ComboBox.MaxDropDownHeight</c>），超出时由内部滚动容器滚动；回弹不受此上限约束。</summary>
    public static readonly StyledProperty<double> MaxContentHeightProperty =
        AvaloniaProperty.Register<DropDownRevealPanel, double>(nameof(MaxContentHeight), double.PositiveInfinity);

    private Size _naturalSize;

    static DropDownRevealPanel()
    {
        AffectsMeasure<DropDownRevealPanel>(RevealFactorProperty);
        AffectsMeasure<DropDownRevealPanel>(MaxContentHeightProperty);
        ClipToBoundsProperty.OverrideDefaultValue<DropDownRevealPanel>(true);
    }

    /// <summary>
    ///     对外报告的高度相对自然高度的系数：0 为完全收起，1 为自然高度，大于 1 时窗口下缘越过自然高度回弹。
    /// </summary>
    public double RevealFactor
    {
        get => GetValue(RevealFactorProperty);
        set => SetValue(RevealFactorProperty, value);
    }

    /// <summary>内容自然高度的上限；非正数或非有限值表示不限制。</summary>
    public double MaxContentHeight
    {
        get => GetValue(MaxContentHeightProperty);
        set => SetValue(MaxContentHeightProperty, value);
    }

    /// <summary>最近一次量测得到的子元素自然高度（未乘 <see cref="RevealFactor" />），即列表完整展开时的高度。</summary>
    public double NaturalHeight => _naturalSize.Height;

    protected override Size MeasureOverride(Size availableSize)
    {
        var maxContentHeight = MaxContentHeight;
        if (!double.IsFinite(maxContentHeight) || maxContentHeight <= 0d)
            maxContentHeight = double.PositiveInfinity;
        var contentConstraint = new Size(availableSize.Width, Math.Min(availableSize.Height, maxContentHeight));

        var naturalWidth = 0d;
        var naturalHeight = 0d;
        foreach (var child in Children)
        {
            child.Measure(contentConstraint);
            naturalWidth = Math.Max(naturalWidth, child.DesiredSize.Width);
            naturalHeight = Math.Max(naturalHeight, child.DesiredSize.Height);
        }

        if (double.IsFinite(maxContentHeight))
            naturalHeight = Math.Min(naturalHeight, maxContentHeight);

        _naturalSize = new Size(naturalWidth, naturalHeight);

        var factor = RevealFactor;
        if (!double.IsFinite(factor) || factor < 0d)
            factor = 1d;

        // 只改变交给父级的布局高度；内部子元素量测约束与自然尺寸不受影响。
        return new Size(naturalWidth, naturalHeight * factor);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = Math.Max(_naturalSize.Width, finalSize.Width);
        // 始终把卡片外框、背景与滚动容器排到当前窗口高度：展开时下边框与圆角就画在不断下移的露出边缘上，
        // 回弹时外框随窗口一起越过自然高度再收回，而不是把一张固定高度的卡片裁掉下半截。
        // 列表项在滚动容器内仍按自然高度从顶部排列，不会因外框变矮而挤压或改变位置。
        foreach (var child in Children)
        {
            child.Arrange(new Rect(0d, 0d, width, finalSize.Height));
        }

        // 返回实际分配到的尺寸，面板自身的 Bounds 与裁剪区域才与弹出窗口的真实高度一致。
        return finalSize;
    }
}
