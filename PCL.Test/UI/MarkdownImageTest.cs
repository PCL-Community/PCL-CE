using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.UI.Controls.Markdown;
using SkiaSharp;

namespace PCL.Test.UI;

[TestClass]
[DoNotParallelize]
public sealed class MarkdownImageTest
{
    private static readonly Uri Source = new("https://example.org/image.png");

    [TestMethod]
    [DataRow(96, 72)]
    [DataRow(1600, 800)]
    public async Task PreviewReopensAtOriginalSizeAndReleasesImagesOnDetach(int width, int height)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(ImageApp));
        await session.Dispatch(
            async () =>
            {
                var bytes = Png(width, height);
                var image = new MarkdownImage(Source, "图片", download: _ => Task.FromResult(bytes));
                var window = CreateWindow(image);
                try
                {
                    window.Show();
                    var thumbnail = image.GetControl<Image>("Thumbnail");
                    await WaitForSource(thumbnail);
                    var bitmap = thumbnail.Source;
                    var flyout = FlyoutBase.GetAttachedFlyout(image)!;
                    var content = image.GetControl<Grid>("PreviewContent");
                    var preview = image.GetControl<Image>("FullImage");
                    var close = image.GetControl<Button>("DismissPreview");
                    for (var attempt = 0; attempt < 2; attempt++)
                    {
                        Click(window, thumbnail);
                        await WaitForSource(preview);
                        Assert.IsTrue(flyout.IsOpen);
                        Assert.IsInstanceOfType<Bitmap>(preview.Source);
                        var expected = new PixelSize(width, height);
                        Assert.AreEqual(expected, ((Bitmap)preview.Source).PixelSize);
                        Assert.IsTrue(content.MaxWidth <= window.ClientSize.Width);
                        Assert.IsTrue(content.MaxHeight <= window.ClientSize.Height);
                        if (attempt == 0)
                        {
                            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                            Assert.IsFalse(flyout.IsOpen);
                            Assert.IsNull(preview.Source);
                            Assert.AreSame(bitmap, thumbnail.Source);
                        }
                    }

                    window.Content = null;
                    window.UpdateLayout();
                    Assert.IsFalse(flyout.IsOpen);
                    Assert.IsNull(preview.Source);
                    Assert.IsNull(thumbnail.Source);
                    return true;
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FailedLinkedImageOffersNavigationAndRetrySeparately(bool inline)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(ImageApp));
        await session.Dispatch(
            async () =>
            {
                var downloads = 0;
                var visits = 0;
                var image = new MarkdownImage(
                    Source,
                    "链接",
                    inline: inline,
                    onClick: () => visits++,
                    download: _ => ++downloads == 1
                        ? Task.FromException<byte[]>(new InvalidOperationException())
                        : Task.FromResult(Png(50, 16)));
                var window = CreateWindow(image);
                try
                {
                    window.Show();
                    var thumbnail = image.GetControl<Image>("Thumbnail");
                    var link = image.GetControl<Button>("OpenLink");
                    Assert.IsTrue(link.IsVisible);
                    Click(window, link);
                    Assert.AreEqual(1, visits);
                    Assert.AreEqual(1, downloads);

                    Click(window, image.GetControl<Button>("ImageAction"));
                    await WaitForSource(thumbnail);
                    Assert.AreEqual(2, downloads);
                    Assert.IsFalse(link.IsVisible);
                    Click(window, thumbnail);
                    Assert.AreEqual(2, visits);
                    return true;
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);
    }

    private static Window CreateWindow(MarkdownImage image)
    {
        Application.Current!.Styles.Add(new FluentTheme());
        return new Window
        {
            Width = 400,
            Height = 260,
            Content = image
        };
    }

    private static async Task WaitForSource(Image image)
    {
        if (image.Source is not null) return;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        void Changed(object? sender, AvaloniaPropertyChangedEventArgs args)
        {
            if (args.Property == Image.SourceProperty && image.Source is not null)
                ready.TrySetResult();
        }

        image.PropertyChanged += Changed;
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            image.PropertyChanged -= Changed;
        }
    }

    private static void Click(Window window, Control control)
    {
        window.UpdateLayout();
        var center = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        var point = control.TranslatePoint(center, window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    private static class ImageApp
    {
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder
                .Configure<Application>()
                .UseSkia()
                .UseHeadless(
                    new AvaloniaHeadlessPlatformOptions
                    {
                        UseHeadlessDrawing = false
                    });
        }
    }
}