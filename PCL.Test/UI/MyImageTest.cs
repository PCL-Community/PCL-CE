using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.UI.Controls;

namespace PCL.Test.UI;

[TestClass]
public sealed class MyImageTest
{
    [TestMethod]
    public async Task FailedRefreshWaitsForCacheDecodeBeforeDownloadingFallback()
    {
        var cache =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var downloads = 0;
        var fallback = MyImage.ResolveFallbackAsync(
            cache.Task,
            "https://example.invalid/image",
            "loading.png",
            Download);
        Assert.IsFalse(fallback.IsCompleted);
        Assert.AreEqual(0, downloads);
        cache.SetResult(false);
        Assert.AreEqual("backup.png", await fallback);
        Assert.AreEqual(1, downloads);

        var retained = await MyImage.ResolveFallbackAsync(
            Task.FromResult(true),
            "https://example.invalid/image",
            "loading.png",
            Download);
        Assert.AreEqual(string.Empty, retained);
        Assert.AreEqual(1, downloads);
        return;

        Task<string> Download(string _)
        {
            downloads++;
            return Task.FromResult("backup.png");
        }
    }

    [TestMethod]
    public async Task BrokenCacheUsesLocalFallbackOrPlaceholderWhenOffline()
    {
        var failed = Task.FromResult(false);
        var local = await MyImage.ResolveFallbackAsync(
            failed,
            "backup.png",
            "loading.png",
            _ => Task.FromResult("unexpected.png"));
        Assert.AreEqual("backup.png", local);

        var placeholder = await MyImage.ResolveFallbackAsync(
            failed,
            "https://example.invalid/image",
            "loading.png",
            _ => Task.FromResult(string.Empty));
        Assert.AreEqual("loading.png", placeholder);
    }
}