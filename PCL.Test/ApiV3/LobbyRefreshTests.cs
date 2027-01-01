using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.ApiV3;
using PCL.Core.App.Localization;
using PCL.Core.UI.Game;

namespace PCL.Test.ApiV3;

[TestClass]
public sealed class LobbyRefreshTests
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public void MaintenanceSurvivesConfigurationFailureAndRecoveryNeedsBothServices()
    {
        var maintenance = new LobbyHealthSnapshot(
            LobbyHealthState.Maintenance,
            null,
            null,
            null,
            []);
        var failure = new LobbyNotice(LobbyConfigurationState.Failed, maintenance);
        Assert.IsFalse(failure.CanJoin);
        Assert.AreEqual(Lang.Text("Tools.GameLink.LobbyStatus.Maintenance"), failure.Message);

        var ready = maintenance with
        {
            State = LobbyHealthState.Operational
        };
        var stillWaiting = failure with
        {
            Health = ready
        };
        Assert.IsFalse(stillWaiting.CanJoin);
        Assert.AreEqual(
            Lang.Text("Tools.GameLink.LobbyStatus.ConnectFailed"),
            stillWaiting.Message);

        var recovered = stillWaiting with
        {
            Configuration = LobbyConfigurationState.Ready
        };
        Assert.IsTrue(recovered.CanJoin);
        Assert.AreEqual(string.Empty, recovered.Message);
        Assert.IsNull(recovered.Details);
    }

    [TestMethod]
    public void RefreshFailurePreservesBlockingStatusAndKeepsDiagnosticsOutOfBanner()
    {
        var health = new LobbyHealthSnapshot(
            LobbyHealthState.Unavailable,
            "heartbeat_timeout",
            null,
            null,
            [])
        {
            RefreshFailed = true
        };
        var notice = new LobbyNotice(LobbyConfigurationState.Ready, health);
        Assert.IsFalse(notice.CanJoin);
        Assert.AreEqual(Lang.Text("Tools.GameLink.LobbyStatus.Unavailable"), notice.Message);
        Assert.Contains(Lang.Text("Tools.GameLink.LobbyStatus.Timeout"), notice.Details!);
        Assert.Contains(Lang.Text("Tools.GameLink.LobbyStatus.RefreshFailed"), notice.Details!);

        var degraded = notice with
        {
            Health = health with
            {
                State = LobbyHealthState.Degraded
            }
        };
        Assert.IsTrue(degraded.CanJoin);
        Assert.AreEqual(Lang.Text("Tools.GameLink.LobbyStatus.Degraded"), degraded.Message);
    }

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