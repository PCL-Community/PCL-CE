using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Link.Natayark;

namespace PCL.Test;

[TestClass]
public sealed class NatayarkProfileRequestTest
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task ConcurrentCallersShareRetryUntilItCompletes()
    {
        var request = new NatayarkProfileManager.ProfileRequest();
        var retrying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(5);
        var first = request.RunAsync(
            () => Task.FromException(new InvalidOperationException("invalid access token")),
            () =>
            {
                retrying.SetResult();
                return release.Task;
            });
        try
        {
            await retrying.Task.WaitAsync(timeout, TestContext.CancellationToken);
            var second = request.RunAsync(
                () => Task.FromException(new InvalidOperationException()),
                null);
            Assert.AreSame(first, second);
            Assert.IsFalse(second.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
        }

        await first.WaitAsync(timeout, TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task FailedRetryPropagatesAndAllowsANewRequest()
    {
        var request = new NatayarkProfileManager.ProfileRequest();
        var failure = new InvalidOperationException("invalid access token");
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request
            .RunAsync(
                () => Task.FromException(new InvalidOperationException("invalid access token")),
                () => Task.FromException(failure))
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken));
        Assert.AreSame(failure, error);
        await request
            .RunAsync(() => Task.CompletedTask, null)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task NonTokenFailuresSkipRetry()
    {
        var request = new NatayarkProfileManager.ProfileRequest();
        var failure = new InvalidOperationException("network error");
        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => request
            .RunAsync(
                () => Task.FromException(failure),
                () => Task.CompletedTask)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.CancellationToken));
        Assert.AreSame(failure, error);
    }
}