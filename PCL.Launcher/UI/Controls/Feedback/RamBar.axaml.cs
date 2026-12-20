using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PCL.UI.Controls;

public partial class RamBar : Grid
{
    public static readonly StyledProperty<string?> UsedTitleProperty =
        AvaloniaProperty.Register<RamBar, string?>(nameof(UsedTitle));

    private static int _nextId;
    private readonly string _columnsKey;
    private readonly string _labelsKey;
    private readonly string _positionKey;
    private readonly TranslateTransform _game = new();
    private readonly TranslateTransform _title = new();
    private RamVisualState? _target;
    private (bool Used, bool Total)? _visible;
    private bool? _alignRight;

    public RamBar()
    {
        var id = Interlocked.Increment(ref _nextId);
        _columnsKey = FeedbackAnimation.Name("RamBar Columns", id);
        _labelsKey = FeedbackAnimation.Name("RamBar Labels", id);
        _positionKey = FeedbackAnimation.Name("RamBar Position", id);
        InitializeComponent();
        LabRamGame.RenderTransform = _game;
        LabRamGameTitle.RenderTransform = _title;
        Control[] parts =
        [
            this,
            RectRamUsed,
            LabRamGame,
            LabRamGameTitle,
            LabRamUsed,
            LabRamTotal,
            LabRamUsedTitle
        ];
        foreach (var part in parts)
            part.SizeChanged += (_, _) => ArrangeLabels();
        Loaded += (_, _) => ArrangeLabels();
        Unloaded += (_, _) =>
        {
            AnimationService.CancelAnimationByName(_columnsKey);
            AnimationService.CancelAnimationByName(_labelsKey);
            AnimationService.CancelAnimationByName(_positionKey);
            _visible = null;
            _alignRight = null;
            _target = null;
        };
    }

    public string? UsedTitle
    {
        get => GetValue(UsedTitleProperty);
        set => SetValue(UsedTitleProperty, value);
    }

    internal void Update(RamVisualState state, bool animate)
    {
        if (!animate || !FeedbackAnimation.CanAnimate(this))
        {
            AnimationService.CancelAnimationByName(_columnsKey);
            _target = state;
            ColumnDefinitions[0].Width = new GridLength(
                state.Used,
                GridUnitType.Star);
            ColumnDefinitions[1].Width = new GridLength(
                state.GameActual,
                GridUnitType.Star);
            ColumnDefinitions[2].Width = new GridLength(
                Math.Max(state.Empty, 0.001d),
                GridUnitType.Star);
            return;
        }

        if (_target is { } previous)
        {
            var total = state.Used + state.GameActual + state.Empty;
            var largestDelta = Math.Max(
                Math.Abs(state.Used - previous.Used),
                Math.Max(
                    Math.Abs(state.GameActual - previous.GameActual),
                    Math.Abs(state.Empty - previous.Empty)));
            if (total > 0d && largestDelta * Bounds.Width / total < 1d) return;
        }

        _target = state;
        AnimationService.Run(
            new List<IAnimation>
            {
                Resize(ColumnDefinitions[0], state.Used),
                Resize(ColumnDefinitions[1], state.GameActual),
                Resize(ColumnDefinitions[2], Math.Max(state.Empty, 0.001d))
            },
            _columnsKey);
        return;

        static GridLengthWidthAnimation Resize(ColumnDefinition column, double weight)
        {
            return new GridLengthWidthAnimation(
                column,
                weight - column.Width.Value,
                800,
                ease: new FluentEaseOut(EasePower.Strong));
        }
    }

    private void ArrangeLabels()
    {
        if (Bounds.Width <= 0d) return;
        var used = RectRamUsed.Bounds.Width;
        var game = LabRamGame.Bounds.Width;
        var title = LabRamGameTitle.Bounds.Width;
        var alignRight = used + 2d + Math.Max(game, title) > Bounds.Width;
        var gameLeft = alignRight ? Bounds.Width - game : used + 2d;
        var titleLeft = alignRight ? Bounds.Width - title : used + 2d;
        var space = Math.Min(gameLeft, titleLeft) - 2d;
        var showUsed =
            space >= 30d + Math.Max(LabRamUsed.Bounds.Width, LabRamUsedTitle.Bounds.Width);
        var showTotal =
            showUsed && space >= 25d + LabRamUsed.Bounds.Width + LabRamTotal.Bounds.Width;
        var animate = FeedbackAnimation.CanAnimate(this);

        if (_visible != (showUsed, showTotal))
        {
            var opacity = showUsed ? 1d : 0d;
            var totalOpacity = showTotal ? 1d : 0d;
            if (animate && _visible.HasValue)
            {
                AnimationService.Run(
                    new List<IAnimation>
                    {
                        new OpacityAnimation(
                            LabRamUsed,
                            opacity - LabRamUsed.Opacity,
                            100),
                        new OpacityAnimation(
                            LabRamTotal,
                            totalOpacity - LabRamTotal.Opacity,
                            100),
                        new OpacityAnimation(
                            LabRamUsedTitle,
                            opacity * 0.7d - LabRamUsedTitle.Opacity,
                            100)
                    },
                    _labelsKey);
            }
            else
            {
                AnimationService.CancelAnimationByName(_labelsKey);
                LabRamUsed.Opacity = opacity;
                LabRamTotal.Opacity = totalOpacity;
                LabRamUsedTitle.Opacity = opacity * 0.7d;
            }

            _visible = (showUsed, showTotal);
        }

        if (animate
            && _alignRight.HasValue
            && (alignRight != _alignRight || AnimationService.IsAnimationRunning(_positionKey)))
        {
            AnimationService.Run(
                new List<IAnimation>
                {
                    new TranslateXAnimation(
                        LabRamGame,
                        gameLeft - _game.X,
                        100,
                        ease: new FluentEaseOut(EasePower.Weak)),
                    new TranslateXAnimation(
                        LabRamGameTitle,
                        titleLeft - _title.X,
                        100,
                        ease: new FluentEaseOut(EasePower.Weak))
                },
                _positionKey);
        }
        else
        {
            AnimationService.CancelAnimationByName(_positionKey);
            _game.X = gameLeft;
            _title.X = titleLeft;
        }

        _alignRight = alignRight;
    }
}