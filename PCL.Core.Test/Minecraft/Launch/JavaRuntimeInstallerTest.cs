using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class JavaRuntimeInstallerTest
{
    [TestMethod]
    public async Task CancellationStopsMetadataFallback()
    {
        using var source = new CancellationTokenSource();
        var attempts = 0;
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            JavaRuntimeInstaller.FetchMetadataAsync(
                "https://piston-meta.mojang.com/index.json",
                "索引",
                (_, token) =>
                {
                    attempts++;
                    source.Cancel();
                    return Task.FromCanceled<JsonObject>(token);
                },
                source.Token));
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task RequestTimeoutStillTriesMirror()
    {
        var result = await JavaRuntimeInstaller.FetchMetadataAsync(
            "https://piston-meta.mojang.com/manifest.json",
            "清单",
            (url, _) => url.StartsWith("https://piston-meta.", StringComparison.Ordinal)
                ? throw new TaskCanceledException()
                : Task.FromResult(
                    new JsonObject
                    {
                        ["url"] = url
                    }),
            CancellationToken.None);
        Assert.AreEqual("https://bmclapi2.bangbang93.com/manifest.json", result["url"]?.ToString());
    }
}