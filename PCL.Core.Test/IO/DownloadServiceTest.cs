using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Download;

namespace PCL.Core.Test.IO;

[TestClass]
public sealed class DownloadServiceTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task DownloadsAndVerifiesFile()
    {
        var content = "hello minecraft"u8.ToArray();
        var hash = Convert.ToHexString(SHA1.HashData(content)).ToLowerInvariant();
        var path = Path.Combine(Path.GetTempPath(), $"pcl-dl-{Guid.NewGuid():N}.bin");
        try
        {
            using var client = new HttpClient(new Handler(content));
            var service = new DownloadService(client);
            var result = await service.DownloadAsync(
                new DownloadRequest(
                    path,
                    ["https://example.invalid/file"],
                    new FileExpectation(content.Length, hash)),
                cancellationToken: CancellationToken.None);
            Assert.IsTrue(result.Success, result.Error?.ToString());
            Assert.AreSequenceEqual(
                content,
                await File.ReadAllBytesAsync(path, TestContext.CancellationToken));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [TestMethod]
    public async Task ResumesFromPartialFile()
    {
        var content = "hello minecraft"u8.ToArray();
        var path = Path.Combine(Path.GetTempPath(), $"pcl-dl-{Guid.NewGuid():N}.bin");
        var part = $"{path}.part";
        var handler = new RangeHandler(content);
        try
        {
            await File.WriteAllBytesAsync(part, content[..6], TestContext.CancellationToken);
            using var client = new HttpClient(handler);
            var service = new DownloadService(client);
            var result = await service.DownloadAsync(
                new DownloadRequest(path, ["https://example.invalid/file"]),
                cancellationToken: CancellationToken.None);

            Assert.IsTrue(result.Success, result.Error?.ToString());
            Assert.IsTrue(handler.RangeSeen);
            Assert.AreSequenceEqual(
                content,
                await File.ReadAllBytesAsync(path, TestContext.CancellationToken));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
            if (File.Exists(part))
                File.Delete(part);
        }
    }

    [TestMethod]
    public async Task FallsBackToMirrorAfterTimeout()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pcl-timeout-{Guid.NewGuid():N}");
        try
        {
            using var client = new HttpClient(new TimeoutHandler());
            var result = await new DownloadService(client).DownloadAsync(
                new DownloadRequest(
                    path,
                    ["https://example.invalid/primary", "https://example.invalid/mirror"]),
                cancellationToken: TestContext.CancellationToken);
            Assert.IsTrue(result.Success);
            Assert.AreEqual(
                "mirror",
                await File.ReadAllTextAsync(path, TestContext.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/primary")
                throw new TaskCanceledException("Timeout", new TimeoutException());
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("mirror")
                });
        }
    }

    private sealed class RangeHandler(byte[] content) : HttpMessageHandler
    {
        public bool RangeSeen { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var offset = request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0;
            RangeSeen = offset > 0;
            if (offset > 0)
            {
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
                {
                    Content = new ByteArrayContent(content[(int)offset..])
                };
                response.Content.Headers.ContentRange =
                    new ContentRangeHeaderValue(offset, content.Length - 1, content.Length);
                return Task.FromResult(response);
            }

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(content)
                });
        }
    }

    private sealed class Handler(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(content)
            };
            return Task.FromResult(response);
        }
    }
}