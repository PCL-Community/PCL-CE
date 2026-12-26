using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Link.McPing;

namespace PCL.Test.Minecraft;

[TestClass]
public class McPingTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task PingTest()
    {
        IntegrationTestGate.RequireNetwork("需要连接真实的 Minecraft 服务器");

        foreach (
            var host in new[]
            {
                "mc.hypixel.net",
                "mc233.cn"
            })
        {
            using var service = McPingServiceFactory.CreateService(host);
            var response = await service.PingAsync(TestContext.CancellationToken);
            Assert.IsNotNull(response);
            Assert.IsFalse(string.IsNullOrWhiteSpace(response.Version.Name));
            Assert.IsGreaterThanOrEqualTo(0, response.Players.Online);
            Assert.IsGreaterThanOrEqualTo(0L, response.Latency);
        }
    }
}