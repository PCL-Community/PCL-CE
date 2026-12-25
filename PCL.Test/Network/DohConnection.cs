using System;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO.Net.Http;

namespace PCL.Test.Network;

[TestClass]
public class DohConnection
{
    [TestMethod]
    public async Task TestDohConnection()
    {
        IntegrationTestGate.RequireNetwork("需要访问 Cloudflare 验证 DoH 连接");

        using var client = new HttpClient(new SocketsHttpHandler()
            {
                ConnectCallback = HostConnectionHandler.Instance.GetConnectionAsync
            }
        );
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "https://www.cloudflare.com/cdn-cgi/trace")
        {
            Version = HttpVersion.Version30
        };
        using var response = await client.SendAsync(request, TestContext.CancellationTokenSource.Token);
        Assert.IsTrue(response.IsSuccessStatusCode);
        var trace = await response.Content.ReadAsStringAsync(TestContext.CancellationToken);
        Assert.IsTrue(trace.Contains("h=www.cloudflare.com", StringComparison.Ordinal));
    }

    public TestContext TestContext { get; set; }
}