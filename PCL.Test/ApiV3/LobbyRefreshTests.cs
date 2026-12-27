using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class LobbyRefreshTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task ConcurrentJoinsShareObservationAndManualRetrySeesRecovery()
    {
        var calls = 0;
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(
            new StubHttpMessageHandler(async (_, token) =>
            {
                if (++calls == 2)
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                var status = calls == 1 ? "maintenance" : "operational";
                await first.Task.WaitAsync(token);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(
                        new ApiV3LobbyStatusResponse
                        {
                            Status = status,
                            ValidUntil = DateTimeOffset.UtcNow.AddSeconds(15)
                        })
                };
            }));
        var lobby = new LobbyStatusService(
            new ApiV3Client(
                new ApiV3Options("https://api.test.local", "org", "project"),
                stateStore: new ApiV3StateStore(
                    Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())),
                httpClientFactory: () => http));
        var a = lobby.RefreshAsync(cancellationToken: TestContext.CancellationToken);
        var b = lobby.RefreshAsync(cancellationToken: TestContext.CancellationToken);
        first.SetResult();
        Assert.IsTrue((await a)!.BlocksLobbyUsage);
        Assert.IsTrue((await b)!.BlocksLobbyUsage);
        Assert.AreEqual(1, calls);
        var failed = await lobby.RefreshAsync(true, TestContext.CancellationToken);
        Assert.IsTrue(failed!.RefreshFailed);
        Assert.IsTrue(failed.BlocksLobbyUsage);
        Assert.IsTrue(
            (await lobby.RefreshAsync(cancellationToken: TestContext.CancellationToken))!
            .BlocksLobbyUsage);
        var recovered = await lobby.RefreshAsync(true, TestContext.CancellationToken);
        Assert.IsFalse(recovered!.BlocksLobbyUsage);
        Assert.IsFalse(recovered.RefreshFailed);
        Assert.AreEqual(3, calls);
    }
}