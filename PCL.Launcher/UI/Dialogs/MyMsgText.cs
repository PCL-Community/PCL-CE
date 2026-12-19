using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PCL.Core.UI.Dialogs;

namespace PCL.UI.Dialogs;

/// <summary>纯文本弹窗：正文可选中复制，超出高度时滚动显示。</summary>
public sealed class MyMsgText : MyMsgDialogBase
{
    public MyMsgText(DialogViewModel dialog) : base(dialog)
    {
        var caption = new SelectableTextBlock
        {
            Text = dialog.TextContent,
            TextWrapping = TextWrapping.Wrap,
            FontSize = DialogTheme.BodyFontSize,
            Padding = new Thickness(1d),
            VerticalAlignment = VerticalAlignment.Top
        };
        DialogTheme.BindBrush(caption, TextBlock.ForegroundProperty, "ColorBrush1");
        SetBody(caption);
        caption.Loaded += (_, _) =>
        {
            if (caption.TextLayout.TextLines.Count > 1)
            {
                caption.LineHeight = DialogTheme.BodyLineHeight;
                return;
            }

            LabTitle.Margin = new Thickness(7d, -5d, 70d, 5d);
            caption.Padding = new Thickness(3d, 0d, 4d, 0d);
            SetBodyPadding(
                new Thickness(7d, 0d, 18d, 0d),
                new Thickness(0d, -2d, 0d, 16d));
            for (var number = 1; number <= DialogButtons.Capacity; number++)
                Button(number).Height = 31d;
        };
    }
}