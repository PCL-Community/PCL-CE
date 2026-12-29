using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.IO;
using PCL.Core.IO.Net.Http;
using PCL.Core.Logging;
using PCL.Core.Utils;

namespace PCL.UI.Controls;

/// <summary>
///     带网络回退与本地缓存的图片控件。
///     <see cref="Source" /> 为字符串：本地路径 / <c>avares://</c> / <c>file://</c> 直接显示；
///     以 <c>http</c> 开头时先查缓存，再下载到 <see cref="Paths.Temp" /> 下的图片缓存目录，
///     下载期间显示 <see cref="LoadingSource" />，失败时尝试 <see cref="FallbackSource" />。
/// </summary>
public class MyImage : Image
{
    /// <summary>
    ///     与 <see cref="Image.Source" /> 类似，但以字符串形式描述图片地址。
    /// </summary>
    public new static readonly StyledProperty<string?> SourceProperty =
        AvaloniaProperty.Register<MyImage, string?>(nameof(Source));

    public static readonly StyledProperty<bool> EnableCacheProperty =
        AvaloniaProperty.Register<MyImage, bool>(nameof(EnableCache), true);

    public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
        AvaloniaProperty.Register<MyImage, CornerRadius>(
            nameof(CornerRadius),
            new CornerRadius(-1d));

    /// <summary>按目标显示宽度解码，避免高清原图长期占用内存。</summary>
    public static readonly StyledProperty<int> DecodeWidthProperty =
        AvaloniaProperty.Register<MyImage, int>(nameof(DecodeWidth));

    /// <summary>按目标显示高度解码；与 <see cref="DecodeWidth" /> 同时设置时优先宽度。</summary>
    public static readonly StyledProperty<int> DecodeHeightProperty =
        AvaloniaProperty.Register<MyImage, int>(nameof(DecodeHeight));

    private readonly record struct IconKey(
        string Source,
        int Width,
        int Height);

    private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> DownloadTasks = new();
    private static readonly Dictionary<IconKey, Task<IImage>> AssetIcons = [];

    private string? _actualSource;
    private bool _isAttached;
    private bool _refreshingCache;
    private Task<bool>? _imageLoaded;
    private int _requestGeneration;
    private int _loadGeneration;

    /// <summary>
    ///     网络图片缓存的有效期。
    /// </summary>
    public TimeSpan fileCacheExpiredTime = TimeSpan.FromDays(14d);

    public MyImage()
    {
        FeedbackTheme.AttachStyles(this);
    }

    /// <summary>
    ///     实际被呈现的图片地址（本地文件、<c>avares://</c> 或下载后的缓存路径）。
    /// </summary>
    public string? ActualSource
    {
        get => _actualSource;
        set
        {
            if (string.IsNullOrEmpty(value))
                value = null;
            if (string.Equals(
                    _actualSource ?? string.Empty,
                    value ?? string.Empty,
                    StringComparison.Ordinal))
                return;

            _actualSource = value;
            _imageLoaded = LoadActualSourceAsync(value);
        }
    }

    public bool EnableCache
    {
        get => GetValue(EnableCacheProperty);
        set => SetValue(EnableCacheProperty, value);
    }

    public int DecodeWidth
    {
        get => GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, Math.Max(0, value));
    }

    public int DecodeHeight
    {
        get => GetValue(DecodeHeightProperty);
        set => SetValue(DecodeHeightProperty, Math.Max(0, value));
    }

    /// <summary>
    ///     与 Image 的 Source 类似。
    ///     若输入以 http 开头的字符串，则会尝试下载图片然后显示，图片会保存为本地缓存。
    /// </summary>
    public new string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>
    ///     当 Source 首次下载失败时，会从该备用地址加载图片。
    /// </summary>
    public string FallbackSource { get; set; } = string.Empty;

    /// <summary>
    ///     正在下载网络图片时显示的本地占位图，默认使用内置的 <c>NoIcon.png</c>。
    /// </summary>
    public string LoadingSource { get; set; } =
        "avares://PCL.Launcher/Assets/Images/Icons/NoIcon.png";

    public CornerRadius CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == SourceProperty)
            Load();
        else if (change.Property == CornerRadiusProperty
                 || (change.Property == BoundsProperty
                     && change.GetOldValue<Rect>().Size != Bounds.Size))
            UpdateClip();
        else if (change.Property == DecodeWidthProperty || change.Property == DecodeHeightProperty)
            if (!string.IsNullOrEmpty(_actualSource))
                _imageLoaded = LoadActualSourceAsync(_actualSource);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Load(); // 属性读取顺序修正：在完成 XAML 属性读取后再触发图片加载
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        if (_refreshingCache)
            Unload();
        else
            Interlocked.Increment(ref _requestGeneration);
        base.OnDetachedFromVisualTree(e);
    }

    private void Load()
    {
        if (!_isAttached)
            return;

        var request = Interlocked.Increment(ref _requestGeneration);
        _refreshingCache = false;
        var source = Source;
        if (string.IsNullOrEmpty(source))
        {
            ActualSource = null;
            return;
        }

        if (!source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            ActualSource = source;
            return;
        }

        var tempPath = GetTempPath(source);
        var tempFile = new FileInfo(tempPath);
        var cached = EnableCache && tempFile.Exists;
        if (cached)
        {
            _refreshingCache = DateTime.UtcNow - tempFile.LastWriteTimeUtc >= fileCacheExpiredTime;
            ActualSource = tempPath;
            if (!_refreshingCache) return;
        }
        else
            ActualSource = LoadingSource;

        _ = LoadFromNetworkAsync(source, request, cached ? _imageLoaded : null);
    }

    private async Task LoadFromNetworkAsync(string url, int request, Task<bool>? cacheLoad)
    {
        var fallback = FallbackSource;
        var placeholder = LoadingSource;
        try
        {
            var result = await DownloadImageAsync(url).ConfigureAwait(false);
            if (request != Volatile.Read(ref _requestGeneration))
                return;
            if (string.IsNullOrEmpty(result))
                result = await ResolveFallbackAsync(
                        cacheLoad,
                        fallback,
                        placeholder,
                        source => request == Volatile.Read(ref _requestGeneration)
                            ? DownloadImageAsync(source)
                            : Task.FromResult(string.Empty))
                    .ConfigureAwait(false);

            if (string.IsNullOrEmpty(result)) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (request != _requestGeneration) return;
                _refreshingCache = false;
                if (ActualSource == result)
                    _imageLoaded = LoadActualSourceAsync(result);
                else
                    ActualSource = result;
            });
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(
                ex,
                "MyImage",
                $"在线图片获取失败（source = {url}, fallback = {fallback}）");
        }
    }

    internal static async Task<string> ResolveFallbackAsync(
        Task<bool>? cacheLoad,
        string fallback,
        string placeholder,
        Func<string, Task<string>> download)
    {
        if (cacheLoad is not null && await cacheLoad.ConfigureAwait(false))
            return string.Empty;

        if (!string.IsNullOrEmpty(fallback))
        {
            if (!fallback.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                return fallback;
            var result = await download(fallback).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(result)) return result;
        }

        return cacheLoad is null ? string.Empty : placeholder;
    }

    private async Task<bool> LoadActualSourceAsync(string? source)
    {
        var generation = Interlocked.Increment(ref _loadGeneration);
        if (source is null)
        {
            SetImageSource(null, generation);
            return false;
        }

        var refreshingCache = _refreshingCache;
        try
        {
            var bitmap = await LoadBitmapAsync(source, DecodeWidth, DecodeHeight)
                .ConfigureAwait(false);
            SetImageSource(bitmap, generation);
            return true;
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _loadGeneration))
                return false;

            LogWrapper.Debug(ex, "MyImage", $"加载图片失败（{source}）");
            try
            {
                if (!refreshingCache
                    && File.Exists(source)
                    && Path.GetDirectoryName(source) is { } directory
                    && Files.ArePathsEqual(directory, Path.Combine(Paths.Temp, "Cache", "Images")))
                    File.Delete(source);
            }
            catch
            {
                // 缓存文件删除失败不影响显示
            }

            SetImageSource(null, generation);
            return false;
        }
    }

    /// <summary>释放当前解码结果；再次显示由新的控件实例重新加载。</summary>
    public void Unload()
    {
        Interlocked.Increment(ref _requestGeneration);
        _refreshingCache = false;
        _actualSource = null;
        _imageLoaded = null;
        SetImageSource(null, Interlocked.Increment(ref _loadGeneration));
    }

    private void SetImageSource(IImage? image, int generation)
    {
        if (Dispatcher.UIThread.CheckAccess())
            Apply();
        else
            Dispatcher.UIThread.Post(Apply);
        return;

        void Apply()
        {
            if (generation != _loadGeneration)
            {
                (image as IDisposable)?.Dispose();
                return;
            }

            var previous = base.Source;
            base.Source = image;
            if (previous is IDisposable disposable && !ReferenceEquals(previous, image))
                disposable.Dispose();
        }
    }

    private sealed class SharedIcon(IImage bitmap) : IImage
    {
        public Size Size => bitmap.Size;

        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
        {
            bitmap.Draw(context, sourceRect, destRect);
        }
    }

    private static Task<IImage> LoadBitmapAsync(string source, int width, int height)
    {
        if (width <= 512
            && height <= 512
            && (source.StartsWith(
                    "avares://PCL.Launcher/Assets/Images/Icons/",
                    StringComparison.Ordinal)
                || source.StartsWith(
                    "avares://PCL.Launcher/Assets/Images/Blocks/",
                    StringComparison.Ordinal)))
        {
            var key = new IconKey(source, width, height);
            if (AssetIcons.TryGetValue(key, out var task))
            {
                if (!task.IsFaulted) return task;
                AssetIcons.Remove(key);
            }

            if (AssetIcons.Count < 64)
                return AssetIcons[key] = Task.Run<IImage>(() =>
                    new SharedIcon(DecodeBitmap(source, width, height)));
        }

        return Task.Run(() => DecodeBitmap(source, width, height));
    }

    private static IImage DecodeBitmap(string source, int decodeWidth, int decodeHeight)
    {
        using var stream = OpenSource(source);
        return decodeWidth > 0 ? Bitmap.DecodeToWidth(stream, decodeWidth)
            : decodeHeight > 0 ? Bitmap.DecodeToHeight(stream, decodeHeight)
            : new Bitmap(stream);
    }

    private static Stream OpenSource(string source)
    {
        if (source.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
            return AssetLoader.Open(new Uri(source, UriKind.Absolute));

        var path = source.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? new Uri(source, UriKind.Absolute).LocalPath
            : source;
        return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
    }

    private protected virtual void UpdateClip()
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        var cornerRadius = CornerRadius;
        if (width > 0d
            && height > 0d
            && cornerRadius is { TopLeft: >= 0d, TopRight: >= 0d })
            Clip = new RectangleGeometry(
                new Rect(0d, 0d, width, height),
                cornerRadius.TopLeft,
                cornerRadius.TopRight);
    }

    // =======================================
    // 下载
    // =======================================

    public static Task<string> DownloadImageAsync(string url)
    {
        return DownloadTasks.GetOrAdd(
            url,
            static key =>
                new Lazy<Task<string>>(() => Task.Run(() => DownloadImageInternalAsync(key))))
            .Value;
    }

    public static string GetTempPath(string url)
    {
        return Path.Combine(Paths.Temp, "Cache", "Images", $"{GetStringMd5(url)}.png");
    }

    private static async Task<string> DownloadImageInternalAsync(string url)
    {
        string? tempDownloadingPath = null;
        try
        {
            var tempPath = GetTempPath(url);
            tempDownloadingPath = tempPath + RandomUtils.NextInt(0, 1000000);
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!); // 重新实现下载，以避免携带 Header
            await using (var fileStream = new FileStream(
                             tempDownloadingPath,
                             FileMode.Create,
                             FileAccess.ReadWrite,
                             FileShare.Read))
            {
                using var response = await HttpRequest
                    .Create(url)
                    .SendAsync(addMetedata: false)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                await using var networkStream =
                    await response.AsStreamAsync().ConfigureAwait(false);
                fileStream.SetLength(0L);
                await networkStream.CopyToAsync(fileStream).ConfigureAwait(false);
            }

            File.Move(tempDownloadingPath, tempPath, true);
            return tempPath;
        }
        catch (Exception ex)
        {
            try
            {
                if (File.Exists(tempDownloadingPath)) File.Delete(tempDownloadingPath);
            }
            catch
            {
                // 清理失败不影响后续流程
            }

            LogWrapper.Debug(ex, "MyImage", $"获取在线图片失败（url = {url}）");
            return string.Empty;
        }
        finally
        {
            DownloadTasks.TryRemove(url, out _);
        }
    }

    private static string GetStringMd5(string text)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(bytes);
    }
}