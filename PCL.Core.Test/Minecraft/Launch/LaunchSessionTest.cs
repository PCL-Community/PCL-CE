using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class LaunchSessionTest
{
    [TestMethod]
    public async Task TracksStageAndCompletion()
    {
        var root = Path.GetTempPath();
        var session = new LaunchSession(new LaunchRequest(root, root, "test"));
        session.Report(LaunchStage.ResolvingJava, 0.4d);
        Assert.AreEqual(LaunchStage.ResolvingJava, session.Stage);
        Assert.AreEqual(0.4d, session.Progress, 0.001d);

        session.Complete(
            new LaunchResult(
                true,
                false,
                0,
                null,
                TimeSpan.FromSeconds(1)));
        var result = await session.Completion;
        Assert.IsTrue(result.Success);
        Assert.AreEqual(LaunchState.Completed, session.State);
        await session.DisposeAsync();
    }

    [TestMethod]
    public async Task EventHandlerFailureDoesNotBreakOtherHandlers()
    {
        var root = Path.GetTempPath();
        var session = new LaunchSession(new LaunchRequest(root, root, "test"));
        var secondCalled = false;
        session.Log += (_, _) => throw new InvalidOperationException("boom");
        session.Log += (_, _) => secondCalled = true;

        session.WriteLog("hello");

        Assert.IsTrue(secondCalled);
        await session.DisposeAsync();
    }

    [TestMethod]
    public async Task CompletionIsIdempotent()
    {
        var root = Path.GetTempPath();
        var session = new LaunchSession(new LaunchRequest(root, root, "test"));
        session.Complete(
            new LaunchResult(
                false,
                false,
                null,
                new Exception("first"),
                TimeSpan.Zero));
        session.Complete(
            new LaunchResult(
                true,
                false,
                0,
                null,
                TimeSpan.Zero));

        var result = await session.Completion;
        Assert.IsFalse(result.Success);
        Assert.AreEqual("first", result.Error?.Message);
        await session.DisposeAsync();
    }
}