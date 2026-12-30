// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.VisualTree;
using PCL.Core.UI.Controls.Markdown;
using Icon = PCL.UI.Controls.SvgIcon.SvgIcon;

namespace PCL.UI.Controls;

internal static class MarkdownContent
{
    public static MarkdownView Create(string source, string? repository, bool issue = false)
    {
        var view = new MarkdownView(source, issue, repository);
        view.DataTemplates.Add(
            new FuncDataTemplate<MarkdownIcon>((icon, _) =>
            {
                if (icon is null) return null;
                var control = new Icon
                {
                    Icon = icon.Name
                };
                control.Bind(Icon.IconBrushProperty, new DynamicResourceExtension(icon.BrushKey));
                return control;
            }));
        view.DataTemplates.Add(
            new FuncDataTemplate<MarkdownCodeAction>((action, _) =>
            {
                if (action is null) return null;
                var control = new MyIconButton
                {
                    SvgIcon = action.Icon,
                    Width = 27,
                    Height = 27,
                    Command = action.Command
                };
                control.SetLocalizedValue(ToolTip.TipProperty, action.TextKey);
                control.SetLocalizedValue(AutomationProperties.NameProperty, action.TextKey);
                return control;
            }));
        return view;
    }

    public static void ConfigureHost(Control host)
    {
        host.AddHandler(
            InputElement.PointerWheelChangedEvent,
            ScrollHorizontally,
            RoutingStrategies.Tunnel);
        host.AddHandler(
            InputElement.KeyDownEvent,
            (_, e) =>
            {
                if (Application.Current?.PlatformSettings?.HotkeyConfiguration.SelectAll
                        .Any(gesture => gesture.Matches(e))
                    != true) return;
                if (host.GetVisualDescendants().OfType<MarkdownView>().FirstOrDefault() is not
                    { } view) return;
                view.SelectAll();
                e.Handled = true;
            },
            RoutingStrategies.Tunnel);
    }

    private static void ScrollHorizontally(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Shift || e.Delta.Y == 0 || e.Source is not Visual source)
            return;
        var scroll = source.FindAncestorOfType<ScrollViewer>(true);
        if (scroll is null
            || scroll.Extent.Width <= scroll.Viewport.Width
            || scroll.FindAncestorOfType<MarkdownView>() is null)
            return;
        scroll.Offset = new Vector(scroll.Offset.X - 60 * e.Delta.Y, scroll.Offset.Y);
        e.Handled = true;
    }
}