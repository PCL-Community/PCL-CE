using System;
using System.Net.Http;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading.Tasks;

namespace PCL.Core.Test.Project;

[TestClass]
public class Modrinth
{
    [TestMethod]
    public async Task GetProjectTest()
    {
        IntegrationTestGate.RequireNetwork("需要访问 Modrinth API");

        using var c = new HttpClient();
        using var req = new HttpRequestMessage();
        req.RequestUri = new Uri("https://api.modrinth.com/v2/project/sodium");
        req.Method = HttpMethod.Get;
        var ret = await c.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        Assert.IsNotNull(ret);
        ret.EnsureSuccessStatusCode();
        var s = await ret!.Content.ReadAsStreamAsync();
        Assert.IsNotNull(s);
        // var instance = (ModrinthProject)(await JsonSerializer.DeserializeAsync(
        //     s,
        //     typeof(ModrinthProject),
        //     JsonSerializerOptions.Web) ?? throw new NullReferenceException());
        // Assert.AreEqual("sodium", instance.slug);
    }
}