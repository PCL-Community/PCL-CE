using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Network;

namespace PCL.Test.Network;

[TestClass]
public sealed class ModRequestTest
{
    [TestMethod]
    public async Task BufferedJsonKeepsBomAndRelaxedParsingSemantics()
    {
        var bytes = "\uFEFF{ /* test */ \"Name\": \"测试\", }"u8.ToArray();
        using var content = new StreamContent(new MemoryStream(bytes));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "\"UTF-8\""
        };
        await content.LoadIntoBufferAsync();

        Assert.IsTrue(Requester.TryReadBufferedJson(content, CancellationToken.None, out var json));
        Assert.AreEqual("测试", json!["name"]!.GetValue<string>());
        Assert.AreEqual(0L, (await content.ReadAsStreamAsync()).Position);
    }

    [TestMethod]
    public async Task BufferedJsonPreservesTextFallbackForNonUtf8AndInvalidInput()
    {
        using var unicode = new StringContent(
            "{\"text\":\"测试\"}",
            Encoding.Unicode,
            "application/json");
        using var malformed = new ByteArrayContent([0x22, 0xff, 0x22]);
        using var truncated = new StringContent("{\"a\":");
        foreach (var content in new HttpContent[]
                 {
                     unicode,
                     malformed,
                     truncated
                 })
        {
            await content.LoadIntoBufferAsync();
            var original = await content.ReadAsStringAsync();
            Assert.IsFalse(Requester.TryReadBufferedJson(content, CancellationToken.None, out _));
            Assert.AreEqual(original, await content.ReadAsStringAsync());
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CancelingSearchStopsMirrorRetries(bool networkError)
    {
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;
        var request = GameDownload.RequestModAsync<string>(
            [("first", 5), ("next", 10)],
            (_, _) =>
            {
                attempts++;
                cancellation.Cancel();
                return networkError
                    ? Task.FromException<string>(new HttpRequestException())
                    : Task.FromCanceled<string>(cancellation.Token);
            },
            cancellation.Token);

        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => request);
        Assert.AreEqual(cancellation.Token, error.CancellationToken);
        Assert.AreEqual(1, attempts);
    }

    [TestMethod]
    public async Task ASourceTimeoutStillUsesTheNextMirror()
    {
        var result = await GameDownload.RequestModAsync<string>(
            [("first", 5), ("next", 10)],
            (source, _) => source == "first"
                ? Task.FromCanceled<string>(new CancellationToken(true))
                : Task.FromResult(source));

        Assert.AreEqual("next", result);
    }
}