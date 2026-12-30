using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input.GestureRecognizers;

namespace PCL.Core.UI.Controls;

public sealed class TouchScrollContentPresenter : ScrollContentPresenter
{
    private readonly ScrollGestureRecognizer _gesture;

    public TouchScrollContentPresenter()
    {
        _gesture = new ScrollGestureRecognizer
        {
            CanHorizontallyScroll = CanHorizontallyScroll,
            CanVerticallyScroll = CanVerticallyScroll,
            IsScrollInertiaEnabled = ScrollViewer.GetIsScrollInertiaEnabled(this)
        };
        _gesture.SetValue(ScrollGestureRecognizer.OffsetProperty, Offset);
        _gesture.SetValue(ScrollGestureRecognizer.ViewportProperty, Viewport);
        _gesture.SetValue(ScrollGestureRecognizer.ExtentProperty, Extent);
        GestureRecognizers.Add(_gesture);
    }

    protected override Type StyleKeyOverride => typeof(ScrollContentPresenter);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_gesture is null) return;

        if (change.Property == OffsetProperty)
            _gesture.SetValue(ScrollGestureRecognizer.OffsetProperty, Offset);
        else if (change.Property == ViewportProperty)
            _gesture.SetValue(ScrollGestureRecognizer.ViewportProperty, Viewport);
        else if (change.Property == ExtentProperty)
            _gesture.SetValue(ScrollGestureRecognizer.ExtentProperty, Extent);
        else if (change.Property == CanVerticallyScrollProperty)
            _gesture.CanVerticallyScroll = CanVerticallyScroll;
        else if (change.Property == CanHorizontallyScrollProperty)
            _gesture.CanHorizontallyScroll = CanHorizontallyScroll;
        else if (change.Property == ScrollViewer.IsScrollInertiaEnabledProperty)
            _gesture.IsScrollInertiaEnabled = ScrollViewer.GetIsScrollInertiaEnabled(this);
    }
}