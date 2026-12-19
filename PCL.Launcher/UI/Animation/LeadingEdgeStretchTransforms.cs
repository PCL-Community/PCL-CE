using Avalonia;
using Avalonia.Media;

namespace PCL.UI.Animation;

/// <summary>
///     为“前缘滑动 + 轴向拉伸回收”准备与复原控件上的变换组，竖向指示条与横向滑块等可共用。
///     <para>
///         变换组固定为：先以控件中心为原点缩放（<see cref="ScaleTransform" />），再平移（<see cref="TranslateTransform" />），
///         这样位移量始终是原始像素，不会被缩放放大；已有的同结构变换组会直接复用，不会打断进行中的动画。
///     </para>
/// </summary>
internal static class LeadingEdgeStretchTransforms
{
    /// <summary>在 <paramref name="target" /> 上准备（或复用）平移与缩放变换，并返回两者以驱动动画。</summary>
    internal static (TranslateTransform Translate, ScaleTransform Scale) Prepare(Visual target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (target.RenderTransform is TransformGroup { Children: var children })
        {
            TranslateTransform? existingTranslate = null;
            ScaleTransform? existingScale = null;
            foreach (var transform in children)
            {
                switch (transform)
                {
                    case TranslateTransform translate:
                        existingTranslate ??= translate;
                        break;
                    case ScaleTransform scale:
                        existingScale ??= scale;
                        break;
                }
            }

            if (existingTranslate is not null && existingScale is not null)
                return (existingTranslate, existingScale);
        }

        var scaleTransform = new ScaleTransform(1d, 1d);
        var translateTransform = new TranslateTransform();
        var group = new TransformGroup();
        // 变换按行向量依次右乘：先缩放（以中心为原点）再平移，位移量才不会被缩放放大。
        group.Children.Add(scaleTransform);
        group.Children.Add(translateTransform);
        // 必须以真正的中心 (0.5, 0.5) 为缩放原点：轴向拉伸时运动前缘的位置才等于
        // “中心位置 + 半尺寸 ×（缩放比例 − 1）”，动画据此把中心向运动反方向回移半个伸长量。
        target.RenderTransformOrigin = RelativePoint.Center;
        target.RenderTransform = group;
        return (translateTransform, scaleTransform);
    }

    /// <summary>把位移与缩放恢复到静止状态，动画被取消或控件卸载时调用。</summary>
    internal static void Reset(Visual target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.RenderTransform is not TransformGroup group)
            return;

        foreach (var transform in group.Children)
        {
            switch (transform)
            {
                case TranslateTransform translate:
                    translate.X = 0d;
                    translate.Y = 0d;
                    break;
                case ScaleTransform scale:
                    scale.ScaleX = 1d;
                    scale.ScaleY = 1d;
                    break;
            }
        }
    }
}