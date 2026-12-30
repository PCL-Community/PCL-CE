using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using PCL.Core.App.Localization;
using PCL.Core.UI.Hints;
using HintPresets = PCL.Core.UI.Hints.Hints;

namespace PCL.Core.UI.Controls.Markdown;

public sealed record MarkdownCodeAction(
    string Icon,
    string TextKey,
    ICommand Command);

internal sealed partial class MarkdownCodeBlock : Border
{
    public MarkdownCodeBlock(string code, string? language)
    {
        InitializeComponent();
        if (string.IsNullOrWhiteSpace(language))
            MarkdownStyles.BindResource(
                LanguageLabel,
                TextBlock.TextProperty,
                "Markdown.Code.PlainText");
        else
            LanguageLabel.Text = language;
        MarkdownCodeHighlighter.Apply(CodeText, code, language);
        WrapAction.Content = new MarkdownCodeAction(
            "lucide/text-wrap",
            "Markdown.Code.Wrap",
            new RelayCommand(ToggleWrap));
        CopyAction.Content = new MarkdownCodeAction(
            "lucide/copy",
            "Common.Action.Copy",
            new AsyncRelayCommand(() => CopyAsync(code)));
    }

    private void ToggleWrap()
    {
        var enabled = CodeText.TextWrapping == TextWrapping.NoWrap;
        CodeScroll.Offset = default;
        CodeScroll.HorizontalScrollBarVisibility = enabled
            ? ScrollBarVisibility.Disabled
            : ScrollBarVisibility.Auto;
        CodeText.TextWrapping = enabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
        WrapOutline.IsVisible = enabled;
    }

    private async Task CopyAsync(string code)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var copied = false;
        try
        {
            if (clipboard is not null)
            {
                await clipboard.SetTextAsync(code);
                copied = true;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            copied = false;
        }

        if (copied)
        {
            HintService.Show(HintPresets.Success(Lang.Text("Common.Hint.Copied")));
            return;
        }

        if (IsLoaded)
        {
            CodeText.Focus();
            CodeText.SelectAll();
        }

        HintService.Show(HintPresets.Error(Lang.Text("Common.Hint.CopyFailed")));
    }
}