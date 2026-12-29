using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed class MarkdownText(MarkdownView view) : SelectableTextBlock
{
    private static Cursor? _hand;

    private readonly List<Link> _links = [];
    private List<(int Start, int Length)>? _codeRanges;
    private int _focused = -1;
    private Link? _hovered;
    private Point _origin;
    private int _position;
    private Link? _pressed;

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    public MarkdownView.Anchor CurrentAnchor => new(this, _position);
    public string? ListMarker { get; set; }
    public bool ContinuesTableRow { get; set; }

    public void AddRun(Run run, string? url, bool code)
    {
        var end = _position + run.Text!.Length;
        if (code)
            (_codeRanges ??= []).Add((_position, run.Text.Length));
        if (url != null)
        {
            IsTabStop = true;
            if (_links.Count > 0 && _links[^1].End == _position && _links[^1].Url == url)
                _links[^1] = _links[^1] with
                {
                    End = end
                };
            else
                _links.Add(new Link(_position, end, url));
        }

        _position = end;
        Inlines!.Add(run);
    }

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (_codeRanges is not null && Foreground is { } brush)
        {
            using var transform = context.PushTransform(Matrix.CreateTranslation(origin));
            using var opacity = context.PushOpacity(0.08);
            foreach (var (start, length) in _codeRanges)
            foreach (var rect in TextLayout.HitTestTextRange(start, length))
                context.DrawRectangle(brush, null, rect.Inflate(new Thickness(1, -1.5)), 2, 2);
        }

        base.RenderTextLayout(context, origin);
        if (_links.Count > 0)
            DrawLinkUnderlines(context, origin);
    }

    internal IEnumerable<(int Start, int Length)> LinkRanges(int lineStart, int lineEnd)
    {
        return
            from link in _links.TakeWhile(link => link.Start < lineEnd)
            let start = Math.Max(lineStart, link.Start)
            let end = Math.Min(lineEnd, link.End)
            where start < end
            select (start, end - start);
    }

    private void DrawLinkUnderlines(DrawingContext context, Point origin)
    {
        var top = origin.Y;
        Pen? pen = null;
        foreach (var line in TextLayout.TextLines)
        {
            if (line.FirstTextSourceIndex >= _links[^1].End) break;
            var end = line.FirstTextSourceIndex + line.Length - line.TrailingWhitespaceLength;
            foreach (var (start, length) in LinkRanges(line.FirstTextSourceIndex, end))
            foreach (var bounds in line.GetTextBounds(start, length))
                DrawUnderline(line, bounds);
            top += line.Height;
        }

        return;

        void DrawUnderline(TextLine line, TextBounds bounds)
        {
            var offset = 0d;
            foreach (var span in bounds.TextRunBounds)
            {
                if (span.TextRun is not ShapedTextRun run) continue;
                pen ??= new Pen(run.Properties.ForegroundBrush);
                var baseline = run.Properties.BaselineAlignment switch
                {
                    BaselineAlignment.Superscript => run.Baseline,
                    BaselineAlignment.Subscript => line.Height - run.Size.Height + run.Baseline,
                    _ => line.Baseline
                };
                offset = Math.Max(offset, baseline + run.Properties.FontRenderingEmSize * 0.2);
            }

            if (offset == 0 || pen is null) return;
            var y = top + offset;
            context.DrawLine(
                pen,
                new Point(origin.X + bounds.Rectangle.Left, y),
                new Point(origin.X + bounds.Rectangle.Right, y));
        }
    }

    public void AddControl(Control child)
    {
        Inlines!.Add(
            new InlineUIContainer
            {
                Child = child,
                BaselineAlignment = BaselineAlignment.Center
            });
        _position++;
    }

    private Link? Hit(Point point)
    {
        if (_links.Count == 0) return null;
        var hit = TextLayout.HitTestPoint(point);
        if (!hit.IsInside) return null;
        var offset = hit.CharacterHit.FirstCharacterIndex;
        return _links.FirstOrDefault(link => link.Start <= offset && offset < link.End);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        if (_pressed != null
            && (Math.Abs(point.X - _origin.X) > 4 || Math.Abs(point.Y - _origin.Y) > 4))
            _pressed = null;
        var link = Hit(point);
        if (_hovered == link) return;
        _hovered = link;
        Cursor = link == null ? null : _hand ??= new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, link?.Url);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _focused = -1;
        _origin = e.GetPosition(this);
        _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.ClickCount == 1
            ? Hit(_origin)
            : null;
        base.OnPointerPressed(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pressed = _pressed;
        _pressed = null;
        if (pressed is null
            || e.InitialPressMouseButton != MouseButton.Left
            || SelectionStart != SelectionEnd
            || Hit(e.GetPosition(this)) != pressed) return;
        e.Handled = true;
        view.Navigate(pressed.Url);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod == NavigationMethod.Tab && _links.Count > 0)
            SelectLink(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? _links.Count - 1 : 0);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        if (_focused >= 0) SelectionEnd = SelectionStart;
        _focused = -1;
        base.OnLostFocus(e);
    }

    private void SelectLink(int index)
    {
        _focused = index;
        SelectionStart = _links[index].Start;
        SelectionEnd = _links[index].End;
        this.BringIntoView(TextLayout.HitTestTextPosition(SelectionStart));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e is { Key: Key.Tab, KeyModifiers: KeyModifiers.None or KeyModifiers.Shift })
        {
            var next = _focused + (e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
            if (next >= 0 && next < _links.Count)
            {
                SelectLink(next);
                e.Handled = true;
                return;
            }
        }

        if (_focused >= 0
            && e.Key is Key.Enter or Key.Space
            && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            view.Navigate(_links[_focused].Url);
            return;
        }

        base.OnKeyDown(e);
    }

    private sealed record Link(
        int Start,
        int End,
        string Url);
}