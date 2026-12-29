using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using PCL.Core.IO.Net;
using PCL.Core.Logging;
using SkiaSharp;

namespace PCL.Core.UI.Controls.Markdown;

internal sealed partial class MarkdownImage : Button
{
    private static readonly SemaphoreSlim Downloads = new(3);
    private readonly Size _hint;
    private readonly bool _inline;
    private readonly Action? _onClick;
    private readonly Uri _source;
    private CancellationTokenSource? _loading;
    private byte[]? _original;
    private Flyout? _preview;

    public MarkdownImage(
        Uri source,
        string alt,
        int? width = null,
        int? height = null,
        bool inline = false,
        Action? onClick = null)
    {
        InitializeComponent();
        _source = source;
        _onClick = onClick;
        _inline = inline;
        _hint = new Size(
            width is > 0 ? width.Value : double.PositiveInfinity,
            height is > 0 ? height.Value : double.PositiveInfinity);

        Thumbnail.MaxWidth = _hint.Width;
        Thumbnail.MaxHeight = _hint.Height;
        if (inline)
        {
            MaxWidth = 160;
            MaxHeight = 20;
            Placeholder.Padding = new Thickness(3, 0);
        }

        if (!string.IsNullOrWhiteSpace(alt))
        {
            AutomationProperties.SetName(this, alt);
            Caption.Text = alt;
            Caption.IsVisible = !inline;
        }
    }

    protected override Type StyleKeyOverride => typeof(Button);

    protected override Size MeasureOverride(Size availableSize)
    {
        var measured = base.MeasureOverride(availableSize);
        if (_loading is null || Thumbnail.Source is not null || _inline) return measured;
        if (!double.IsFinite(_hint.Width) || !double.IsFinite(_hint.Height))
            return new Size(
                Math.Min(_hint.Width, Math.Max(measured.Width, 240)),
                Math.Min(_hint.Height, Math.Max(measured.Height, 88))).Constrain(availableSize);

        var scale = Math.Min(
            availableSize.Width / _hint.Width,
            availableSize.Height / _hint.Height);
        return _hint * Math.Min(1, scale);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Cursor ??= new Cursor(StandardCursorType.Hand);
        if (IsEffectivelyVisible)
            _ = LoadAsync();
        else
            LayoutUpdated += LoadWhenVisible;
    }

    private void LoadWhenVisible(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible) return;
        LayoutUpdated -= LoadWhenVisible;
        _ = LoadAsync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LayoutUpdated -= LoadWhenVisible;
        _loading?.Cancel();
        _loading = null;
        _preview?.Hide();
        _preview = null;
        _original = null;
        if (_onClick is null) ClearValue(ToolTip.TipProperty);
        var bitmap = Thumbnail.Source as Bitmap;
        Thumbnail.Source = null;
        Placeholder.IsVisible = true;
        bitmap?.Dispose();
        base.OnDetachedFromVisualTree(e);
    }

    private async Task LoadAsync()
    {
        using var cancellation = new CancellationTokenSource();
        _loading = cancellation;
        MarkdownStyles.BindResource(Status, TextBlock.TextProperty, "Markdown.Image.Loading");
        Focusable = false;
        try
        {
            var (bitmap, original) = await DownloadAsync(_source, _inline, cancellation.Token);
            if (cancellation.IsCancellationRequested)
            {
                bitmap.Dispose();
                return;
            }

            if (_onClick is null) _original = original;
            Thumbnail.Source = bitmap;
            Placeholder.IsVisible = false;
            if (_onClick is null)
                MarkdownStyles.BindResource(this, ToolTip.TipProperty, "Markdown.Image.Expand");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (cancellation.IsCancellationRequested) return;
            LogWrapper.Debug("UI.Markdown", $"图片加载失败 ({ex.GetType().Name})");
            MarkdownStyles.BindResource(Status, TextBlock.TextProperty, "Markdown.Image.Retry");
        }
        finally
        {
            if (_loading == cancellation)
            {
                _loading = null;
                Focusable = true;
                InvalidateMeasure();
            }
        }
    }

    private static async Task<(Bitmap, byte[]?)> DownloadAsync(
        Uri source,
        bool inline,
        CancellationToken cancellationToken)
    {
        if (!source.IsAbsoluteUri || source.Scheme is not ("http" or "https"))
            throw new InvalidDataException();

        await Downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var client = NetworkService.GetClient();
            client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
            client.Timeout = TimeSpan.FromSeconds(20);
            var bytes =
                await client.GetByteArrayAsync(source, cancellationToken).ConfigureAwait(false);
            return await Task
                .Run(() => Decode(bytes, inline), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Downloads.Release();
        }
    }

    private static (Bitmap, byte[]?) Decode(byte[] bytes, bool inline)
    {
        var info = SKBitmap.DecodeBounds(bytes);
        if (info.Width is <= 0 or > 8192
            || info.Height is <= 0 or > 8192
            || (long)info.Width * info.Height > 16_000_000)
            throw new InvalidDataException();

        using var stream = new MemoryStream(bytes, false);
        var maxWidth = inline ? 320 : 1440;
        var maxHeight = inline ? 40 : 640;
        if (info.Width * info.Height <= maxWidth * maxHeight)
            return (new Bitmap(stream), null);

        var thumbnail = info.Width * maxHeight > info.Height * maxWidth
            ? Bitmap.DecodeToWidth(stream, maxWidth)
            : Bitmap.DecodeToHeight(stream, maxHeight);
        return (thumbnail, bytes);
    }

    protected override void OnClick()
    {
        if (_loading is not null || _preview is not null)
            return;
        if (Thumbnail.Source is not Bitmap thumbnail)
            _ = LoadAsync();
        else if (_onClick is not null)
            _onClick();
        else if (TopLevel.GetTopLevel(this) is { } owner)
            _ = ShowPreviewAsync(owner, thumbnail);
    }

    private async Task ShowPreviewAsync(TopLevel owner, Bitmap thumbnail)
    {
        using var cancellation = new CancellationTokenSource();
        _loading = cancellation;
        Bitmap? original = null;
        try
        {
            if (_original is { } bytes)
            {
                using var stream = new MemoryStream(bytes, false);
                original = await Task.Run(() => new Bitmap(stream), cancellation.Token);
            }

            if (cancellation.IsCancellationRequested || !IsEffectivelyVisible) return;
            _preview = (Flyout)Resources["Preview"]!;
            var scroll = (ScrollViewer)_preview.Content!;
            scroll.MaxWidth = owner.ClientSize.Width * 0.9;
            scroll.MaxHeight = owner.ClientSize.Height * 0.9;
            scroll.Offset = default;
            scroll.DataContext = original ?? thumbnail;
            _preview.ShowAt(owner);
            original = null;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogWrapper.Debug("UI.Markdown", $"图片预览失败 ({ex.GetType().Name})");
            if (_loading == cancellation)
            {
                if (_preview?.Content is ScrollViewer scroll) scroll.DataContext = null;
                _preview = null;
            }
        }
        finally
        {
            original?.Dispose();
            if (_loading == cancellation) _loading = null;
        }
    }

    private void ClosePreview(object? sender, RoutedEventArgs e)
    {
        _preview?.Hide();
    }

    private void PreviewClosed(object? sender, EventArgs e)
    {
        if (sender is not Flyout { Content: ScrollViewer scroll }) return;
        var bitmap = scroll.DataContext as Bitmap;
        scroll.DataContext = null;
        if (bitmap != Thumbnail.Source) bitmap?.Dispose();
        _preview = null;
    }
}