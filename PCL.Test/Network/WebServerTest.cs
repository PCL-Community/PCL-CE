using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Net.Http;

namespace PCL.Test.Network;

[TestClass]
public class WebServerTest
{
    private class TestHttpServer : HttpServer
    {
        public TestHttpServer(IPAddress[] listenAddr, ushort port = 0) : base(listenAddr, port)
        {
        }

        public TestHttpServer(IPAddress[] listenAddr, string hostName) : base(listenAddr, 0, hostName)
        {
        }

        protected override void Init()
        {
            Register(HttpMethod.Get, "/test", async (request) =>
            {
                var path = request.Url?.AbsolutePath ?? string.Empty;
                return HttpRouteResponse.Text(path);
            });

            var obj = new
            {
                a = 123,
                b = new
                {
                    c = "test",
                    d = "text"
                }
            };
            Register(HttpMethod.Get, "/json", async (request) =>
            {
                return HttpRouteResponse.Json(obj);
            });

            Register(HttpMethod.Get, "/", async (request) =>
            {
                return HttpRouteResponse.NoContent;
            });
        }
    }

    [TestMethod]
    public async Task RegisteredRoutesReturnExpectedBodiesAndUnknownRoutesReturnNotFound()
    {
        using var server = new TestHttpServer([IPAddress.Loopback]);
        server.Start();
        using var client = new HttpClient
        {
            BaseAddress = new Uri($"http://127.0.0.1:{server.Port}")
        };

        using var empty = await client.GetAsync("/", TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NoContent, empty.StatusCode);
        Assert.IsEmpty(await empty.Content.ReadAsByteArrayAsync(TestContext.CancellationToken));

        using var text = await client.GetAsync("/test", TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, text.StatusCode);
        Assert.AreEqual(
            "/test",
            await text.Content.ReadAsStringAsync(TestContext.CancellationToken));

        using var json = await client.GetAsync("/json", TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.OK, json.StatusCode);
        using var body = JsonDocument.Parse(
            await json.Content.ReadAsStringAsync(TestContext.CancellationToken));
        Assert.AreEqual(123, body.RootElement.GetProperty("a").GetInt32());
        Assert.AreEqual("test", body.RootElement.GetProperty("b").GetProperty("c").GetString());

        using var missing = await client.GetAsync("/any/path", TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [TestMethod]
    public async Task TestLocalhostPrefix()
    {
        using var server = new TestHttpServer([IPAddress.Loopback], "localhost");
        server.Start();

        using var client = new HttpClient();
        using var response = await client.GetAsync($"http://localhost:{server.Port}/test");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.AreEqual("/test", await response.Content.ReadAsStringAsync());
    }

    public TestContext TestContext { get; set; }
}

