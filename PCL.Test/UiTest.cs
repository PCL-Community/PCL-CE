using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;

namespace PCL.Test;

internal static class UiTest
{
    public static async Task RunAsync(Action test)
    {
        await using var session = HeadlessUnitTestSession.StartNew(typeof(Application));
        await session.Dispatch(test, CancellationToken.None);
    }

    public static async Task RunAsync(Func<Task> test, Type? application = null)
    {
        await using var session =
            HeadlessUnitTestSession.StartNew(application ?? typeof(Application));
        await session.Dispatch(
            async () =>
            {
                await test();
                return true;
            },
            CancellationToken.None);
    }
}