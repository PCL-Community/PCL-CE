using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test;

[TestClass]
[DoNotParallelize]
public sealed class LoaderTaskTest
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task RestartCancelsThePreviousVersionRequestOnly()
    {
        var started = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release =
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = Loading.LoaderTask<int, int>.CreateAsync(
            "source",
            (input, token) =>
            {
                if (input == 1) started.TrySetResult(token);
                return release.Task.WaitAsync(token);
            });
        var loader = new Loading.LoaderTask<int, int>(
            "versions",
            task => GameDownload.DlSourceLoader(
                task,
                [new KeyValuePair<Loading.LoaderTask<int, int>, int>(source, 5)],
                task.isForceRestarting));

        loader.Start(1);
        var first = loader.lastRunningTask!;
        var token = await started.Task.WaitAsync(Timeout, TestContext.CancellationToken);
        loader.Start(2, true);
        await first.WaitAsync(Timeout, TestContext.CancellationToken);
        release.SetResult(42);
        await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);

        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(LoadState.Finished, loader.State);
        Assert.AreEqual(2, source.input);
        Assert.AreEqual(42, loader.output);
    }

    [TestMethod]
    public async Task PrimaryCanStillWinAfterFallbackStarts()
    {
        var started = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release =
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var primary = Loading.LoaderTask<int, int>.CreateAsync(
            "primary",
            (_, token) => release.Task.WaitAsync(token));
        var backup = Loading.LoaderTask<int, int>.CreateAsync(
            "backup",
            async (_, token) =>
            {
                started.SetResult(token);
                await Task.Delay(Timeout, token);
                return -1;
            });
        var loader = new Loading.LoaderTask<int, int>(
            "versions",
            task => GameDownload.DlSourceLoader(
                task,
                [
                    new KeyValuePair<Loading.LoaderTask<int, int>, int>(primary, 0),
                    new KeyValuePair<Loading.LoaderTask<int, int>, int>(backup, 5)
                ]));

        loader.Start(1);
        var token = await started.Task.WaitAsync(Timeout, TestContext.CancellationToken);
        release.SetResult(42);
        await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);

        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(LoadState.Finished, loader.State);
        Assert.AreEqual(42, loader.output);
    }

    [TestMethod]
    public async Task FailedSourcesCanRecoverWhenTheInputIsZero()
    {
        var attempts = 0;
        var primary = Loading.LoaderTask<int, int>.CreateAsync(
            "primary",
            (_, _) => ++attempts == 1
                ? Task.FromException<int>(new InvalidOperationException())
                : Task.FromResult(42));
        var backup = Loading.LoaderTask<int, int>.CreateAsync(
            "backup",
            (_, _) => Task.FromException<int>(new InvalidOperationException()));
        var loader = new Loading.LoaderTask<int, int>(
            "versions",
            task => GameDownload.DlSourceLoader(
                task,
                [
                    new KeyValuePair<Loading.LoaderTask<int, int>, int>(primary, 1),
                    new KeyValuePair<Loading.LoaderTask<int, int>, int>(backup, 2)
                ]));

        loader.Start(0);
        await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);
        Assert.AreEqual(LoadState.Failed, loader.State);
        await loader
            .WaitForExitAsync(0, cancellationToken: TestContext.CancellationToken)
            .WaitAsync(Timeout, TestContext.CancellationToken);
        Assert.AreEqual(42, loader.output);
        Assert.AreEqual(2, attempts);
    }

    [TestMethod]
    public async Task MirrorSuccessLeavesAnIndependentVersionCheckRunning()
    {
        var release =
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var official = Loading.LoaderTask<string, int>.CreateAsync(
            "official",
            (_, token) => release.Task.WaitAsync(token));
        var mirror = Loading.LoaderTask<string, int>.CreateAsync(
            "mirror",
            (_, _) => Task.FromResult(1));
        var loader = new Loading.LoaderTask<string, int>(
            "versions",
            task => GameDownload.DlSourceLoader(
                task,
                [
                    new KeyValuePair<Loading.LoaderTask<string, int>, int>(mirror, 2),
                    new KeyValuePair<Loading.LoaderTask<string, int>, int>(official, 4)
                ]));

        official.Start("notification");
        var check = official.lastRunningTask!;
        try
        {
            await loader
                .WaitForExitAsync(cancellationToken: TestContext.CancellationToken)
                .WaitAsync(Timeout, TestContext.CancellationToken);
            Assert.AreEqual(1, loader.output);
        }
        finally
        {
            release.TrySetResult(2);
            await check.WaitAsync(Timeout, TestContext.CancellationToken);
        }

        Assert.AreEqual(LoadState.Finished, official.State);
        Assert.AreEqual(2, official.output);
    }

    [TestMethod]
    public async Task PreviewReceivesStructOutputBeforeCancellation()
    {
        var loader = new Loading.LoaderTask<int, (int, string)>(
            "preview",
            task => task.output = (task.input, "result"));
        (int, string) preview = default;
        loader.PreviewFinish += _ =>
        {
            preview = loader.output;
            throw new CancelledException();
        };

        loader.Start(7);
        await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);

        Assert.AreEqual((7, "result"), preview);
        Assert.AreEqual(LoadState.Aborted, loader.State);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AsyncRestartIgnoresLateCompletion(bool fail)
    {
        var started =
            new TaskCompletionSource<CancellationToken>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var release =
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loader = Loading.LoaderTask<int, int>.CreateAsync(
            "restart",
            (input, token) =>
            {
                if (input == 2) return Task.FromResult(20);
                started.SetResult(token);
                return release.Task;
            });
        var previews = 0;
        loader.PreviewFinish += _ => Interlocked.Increment(ref previews);
        loader.Start(1);
        var first = loader.lastRunningTask!;
        var token = await started.Task.WaitAsync(Timeout, TestContext.CancellationToken);
        try
        {
            loader.Start(2);
            await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);
            Assert.IsTrue(token.IsCancellationRequested);
        }
        finally
        {
            if (fail)
                release.SetException(new InvalidOperationException());
            else
                release.SetResult(10);
            await first.WaitAsync(Timeout, TestContext.CancellationToken);
        }

        Assert.AreEqual(20, loader.output);
        Assert.AreEqual(1, previews);
        Assert.AreEqual(LoadState.Finished, loader.State);
        Assert.IsNull(loader.Error);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CancellationCallbackCanReplaceOrAbortAPendingRestart(bool abort)
    {
        var started = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release =
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loader = Loading.LoaderTask<int, int>.CreateAsync(
            "restart",
            (input, token) =>
            {
                if (input != 1) return Task.FromResult(input);
                started.SetResult(token);
                return release.Task;
            });

        loader.Start(1);
        var first = loader.lastRunningTask!;
        try
        {
            var token = await started.Task.WaitAsync(Timeout, TestContext.CancellationToken);
            var pending = CancellationToken.None;
            using var registration = token.Register(() =>
            {
                pending = loader.AbortedToken;
                if (abort)
                    loader.Abort();
                else
                    loader.Start(3);
            });
            loader.Start(2);
            Assert.IsTrue(pending.IsCancellationRequested);
            if (abort)
            {
                Assert.IsNull(loader.lastRunningTask);
                Assert.AreEqual(LoadState.Aborted, loader.State);
                return;
            }

            await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);
        }
        finally
        {
            release.SetResult(1);
            await first.WaitAsync(Timeout, TestContext.CancellationToken);
        }

        Assert.AreEqual(3, loader.input);
        Assert.AreEqual(3, loader.output);
        Assert.AreEqual(LoadState.Finished, loader.State);
    }

    [TestMethod]
    public async Task AsyncAbortCancelsRequestAndDiscardsResult()
    {
        var started =
            new TaskCompletionSource<CancellationToken>(
                TaskCreationOptions.RunContinuationsAsynchronously);
        var release =
            new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loader = Loading.LoaderTask<int, int>.CreateAsync(
            "abort",
            (_, token) =>
            {
                started.SetResult(token);
                return release.Task;
            });

        loader.Start(1);
        var run = loader.lastRunningTask!;
        var token = await started.Task.WaitAsync(Timeout, TestContext.CancellationToken);
        loader.Abort();
        release.SetResult(20);
        await run.WaitAsync(Timeout, TestContext.CancellationToken);

        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(LoadState.Aborted, loader.State);
        Assert.AreEqual(0, loader.output);
    }

    [TestMethod]
    public async Task SameInputReusesActiveRunAndRestartKeepsItsOwnFailure()
    {
        var started = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var failure = new InvalidOperationException();
        var calls = 0;
        var loader = new Loading.LoaderTask<int, string>(
            "restart",
            task =>
            {
                if (Interlocked.Increment(ref calls) > 1) throw failure;
                started.SetResult(task.AbortedToken);
                if (!release.Wait(Timeout, TestContext.CancellationToken))
                    throw new TimeoutException();
                throw new CancelledException();
            });

        loader.Start(7);
        var first = loader.lastRunningTask!;
        try
        {
            var token = await started.Task.WaitAsync(Timeout, TestContext.CancellationToken);
            loader.reloadTimeout = 0;
            loader.lastFinishedTime = 1;
            loader.Start(7);
            Assert.AreSame(first, loader.lastRunningTask);

            loader.Start(7, true);
            await loader.lastRunningTask!.WaitAsync(Timeout, TestContext.CancellationToken);
            Assert.IsTrue(token.IsCancellationRequested);
            Assert.IsFalse(loader.AbortedToken.IsCancellationRequested);
        }
        finally
        {
            release.Set();
            await first.WaitAsync(Timeout, TestContext.CancellationToken);
        }

        Assert.AreEqual(LoadState.Failed, loader.State);
        Assert.AreSame(failure, loader.Error);
    }
}