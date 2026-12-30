using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Animatable;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Easings;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed partial class MarkdownDisclosure : StackPanel
{
    private readonly Control _body;
    private readonly RotateTransform _rotation = new();
    private bool _expanded;
    private double _progress;
    private IAnimation? _transition;

    public MarkdownDisclosure(string summary, Control body, bool open)
    {
        InitializeComponent();
        _body = body;
        Arrow.RenderTransform = _rotation;
        Arrow.Content = new MarkdownIcon("lucide/chevron-right", "ColorBrush2");
        if (string.IsNullOrWhiteSpace(summary))
            MarkdownStyles.BindResource(Summary, TextBlock.TextProperty, "Markdown.Details");
        else
            Summary.Text = summary;
        Children.Add(body);
        Expanded = open;
        Unloaded += (_, _) => SetExpanded(_expanded, false);
    }

    public bool Expanded
    {
        get => _expanded;
        set => SetExpanded(value, false);
    }

    private void ToggleExpanded(object? sender, RoutedEventArgs e)
    {
        SetExpanded(!_expanded, true);
    }

    private void SetExpanded(bool expanded, bool animate)
    {
        _transition?.Cancel();
        _transition = null;
        _expanded = expanded;
        var target = expanded ? 1d : 0d;
        if (!animate
            || !IsLoaded
            || !AnimationService.IsEnabled
            || AnimationService.IsSuspended
            || TopLevel.GetTopLevel(this) is null
            || _progress == target)
        {
            SetProgress(target);
            return;
        }

        var animation = new DoubleFromToAnimation
        {
            To = target,
            Duration = TimeSpan.FromMilliseconds(160 * Math.Abs(target - _progress)),
            Easing = new FluentEaseOut(EasePower.Weak)
        };
        _transition = animation.RunFireAndForget(
            new ClrAnimatable<MarkdownDisclosure, double>(
                this,
                static control => control._progress,
                static (control, value) => control.SetProgress(value)));
    }

    private void SetProgress(double progress)
    {
        _progress = progress;
        _body.IsVisible = progress > 0;
        _rotation.Angle = 90 * progress;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var full = base.MeasureOverride(availableSize);
        var header = Toggle.DesiredSize.Height;
        return full.WithHeight(header + (full.Height - header) * _progress);
    }
}