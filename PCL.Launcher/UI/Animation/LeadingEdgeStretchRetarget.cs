using Avalonia;
using Avalonia.Controls;

namespace PCL.UI.Animation;

/// <summary>
///     选中指示条在交接瞬间的可见位姿，坐标位于源项与目标项共同所在的容器视觉中。
///     <see cref="Center" /> 为当前可见中心（已包含指示条自身的缩放平移与列表项内部、直至该容器的全部变换），
///     <see cref="VisibleExtent" /> 为当前可见的纵向长度（静止时等于布局高度，被拉伸时大于布局高度）。
/// </summary>
/// <param name="Center">可见中心在运动轴上的坐标（像素）。</param>
/// <param name="VisibleExtent">当前可见的轴向长度（像素），必须为正。</param>
internal readonly record struct LeadingEdgeStretchVisiblePose(double Center, double VisibleExtent);

/// <summary>
///     在旧项被取消选中前记录其指示条的当前可见位姿，并换算成新项动画的起始参数。
///     <para>
///         通过 <see cref="VisualExtensions.TranslatePoint" /> 映射指示条自身的上、下边缘，
///         因此包含指示条上的缩放（以中心为原点，会同时移动上下边缘）、平移以及列表项的内外层变换；
///         不再把经过变换的左上角当作中心，也不会忽略不同项高度造成的布局中心差异。
///     </para>
/// </summary>
internal static class LeadingEdgeStretchRetarget
{
    /// <summary>读取 <paramref name="visual" /> 在 <paramref name="coordinateHost" /> 局部坐标系中的可见上、下边缘。</summary>
    internal static bool TryReadVerticalBounds(Visual visual, Visual coordinateHost, out double top, out double bottom)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(coordinateHost);
        top = 0d;
        bottom = 0d;

        var bounds = visual.Bounds;
        if (bounds.Width <= 0d || bounds.Height <= 0d)
            return false;

        var centerX = bounds.Width * 0.5d;
        if (visual.TranslatePoint(new Point(centerX, 0d), coordinateHost) is not { } topPoint
            || visual.TranslatePoint(new Point(centerX, bounds.Height), coordinateHost) is not { } bottomPoint)
            return false;
        if (!double.IsFinite(topPoint.Y) || !double.IsFinite(bottomPoint.Y) || bottomPoint.Y <= topPoint.Y)
            return false;

        top = topPoint.Y;
        bottom = bottomPoint.Y;
        return true;
    }

    /// <summary>由映射后的上、下边缘构造可见位姿。</summary>
    internal static LeadingEdgeStretchVisiblePose FromVerticalBounds(double top, double bottom)
    {
        return new LeadingEdgeStretchVisiblePose((top + bottom) * 0.5d, bottom - top);
    }

    /// <summary>
    ///     记录 <paramref name="sourceCheck" /> 当前可见的中心与长度，映射到 <paramref name="coordinateHost" />。
    ///     坐标宿主应取两列表项共同所在的父容器（例如承载它们的 Panel），而不是另一个列表项：
    ///     不同的列表项在父面板中各有布局偏移，且目标项的变换也不应参与源可见几何的计算。
    /// </summary>
    internal static LeadingEdgeStretchVisiblePose? TryCapture(Visual sourceCheck, Visual targetCoordinateHost)
    {
        if (!TryReadVerticalBounds(sourceCheck, targetCoordinateHost, out var top, out var bottom))
            return null;

        return FromVerticalBounds(top, bottom);
    }

    /// <summary>
    ///     取换算可见位姿所用的坐标宿主：优先取列表项的直接父容器（承载所有单选项的 Panel），
    ///     它不依赖窗口根是否已创建，且其中的布局偏移在求两个根坐标之差时自然抵消；
    ///     无法取得父容器时退回 <see cref="TopLevel.GetTopLevel(Visual)" />，都不可用则返回 null。
    /// </summary>
    internal static Visual? ResolveCoordinateHost(Visual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);
        return visual.Parent as Visual ?? TopLevel.GetTopLevel(visual) as Visual;
    }

    /// <summary>
    ///     读取 <paramref name="visual" /> 上 RenderTransform 对纵向尺寸的缩放系数（没有变换或不缩放纵向时为 1）。
    ///     例如列表项内层容器在悬停/按下时的缩放会同时放大指示条的可见尺寸与平移量。
    /// </summary>
    internal static double ReadVerticalScale(Visual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);
        var scale = visual.RenderTransform?.Value.M22 ?? 1d;
        return double.IsFinite(scale) && scale > 0d ? scale : 1d;
    }

    /// <summary>
    ///     把捕获到的可见位姿换算为目标指示条的初始平移（局部像素）与相对伸长量。
    ///     <para>
    ///         目标指示条静止时的可见中心（已映射到与源位姿相同的坐标宿主，并包含目标项内层容器当前的布局与缩放）
    ///         为 <paramref name="targetRestCenter" />，布局高度为 <paramref name="targetLayoutExtent" />，
    ///         目标项内层容器当前的纵向缩放为 <paramref name="targetAncestorScale" />。
    ///         指示条平移量以该内层容器的局部像素计，经祖先缩放后才成为可见位移，因此中心差除以该缩放；
    ///         初始缩放取“源可见长度 ÷ 目标静止可见长度”，使交接前后可见长度一致。
    ///         以上数值都只由源、目标的当帧几何决定，与两者高度是否相同无关，高度差不会被重复叠加。
    ///     </para>
    /// </summary>
    internal static bool TryResolveInitialPose(
        LeadingEdgeStretchVisiblePose sourcePose,
        double targetRestCenter,
        double targetLayoutExtent,
        double targetAncestorScale,
        out double initialCenter,
        out double initialStretch)
    {
        initialCenter = 0d;
        initialStretch = 0d;
        if (!double.IsFinite(sourcePose.Center)
            || !double.IsFinite(sourcePose.VisibleExtent) || sourcePose.VisibleExtent <= 0d
            || !double.IsFinite(targetRestCenter)
            || !double.IsFinite(targetLayoutExtent) || targetLayoutExtent <= 0d
            || !double.IsFinite(targetAncestorScale) || targetAncestorScale <= 0d)
            return false;

        var targetRestVisibleExtent = targetLayoutExtent * targetAncestorScale;
        var stretch = sourcePose.VisibleExtent / targetRestVisibleExtent - 1d;
        var center = (sourcePose.Center - targetRestCenter) / targetAncestorScale;
        if (!double.IsFinite(stretch) || !double.IsFinite(center))
            return false;

        initialCenter = center;
        // 浮点误差或源项被外层缩小到略低于静止长度时，不允许负伸长（只拉伸不收缩）。
        initialStretch = Math.Max(0d, stretch);
        return double.IsFinite(initialCenter) && double.IsFinite(initialStretch);
    }
}
