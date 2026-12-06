using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Net.Http;

namespace PCL.Core.Test.Network;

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
            // 注册测试路由
            Register(HttpMethod.Get, "/test", async (request) =>
            {
                var path = request.Url?.AbsolutePath ?? string.Empty;
                return HttpRouteResponse.Text(path);
            });

            dynamic obj = new { a = 123, b = new { c = "test", d = "text" } };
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

    /// <summary>
    /// 在随机端口启动本地 HTTP 服务器并验证基础路由。
    /// </summary>
    [TestMethod]
    public async Task Test()
    {
        using var server = new TestHttpServer([IPAddress.Parse("127.0.0.1")]);
        server.Start();
        var baseAddress = $"http://127.0.0.1:{server.Port}";
        Console.WriteLine($"Server started on {string.Join(", ", server.Host)}:{server.Port}");
        Console.WriteLine("Test(/test): 200 OK (path)");
        Console.WriteLine("Test(/json): 200 OK (JSON response)");
        Console.WriteLine("Test(/any/path): 404 Not Found");
        Console.WriteLine("Test(/): 204 No Content");

        using var client = new HttpClient { BaseAddress = new Uri(baseAddress) };
        using var res = await client.GetAsync("/");
        Assert.AreEqual(HttpStatusCode.NoContent, res.StatusCode);
        using var res2 = await client.GetAsync("/test");
        Assert.AreEqual(HttpStatusCode.OK, res2.StatusCode);
        Console.WriteLine($"Request /test: {await res2.Content.ReadAsStringAsync()}");
        using var res3 = await client.GetAsync("/json");
        Assert.AreEqual(HttpStatusCode.OK, res3.StatusCode);
        Console.WriteLine($"Request /json: {await res3.Content.ReadAsStringAsync()}");

        Console.WriteLine("Test complete.");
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

