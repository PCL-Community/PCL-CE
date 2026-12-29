using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test;

[TestClass]
public class TestAssemblyInit
{
    private static readonly CancellationTokenSource Shutdown = new();

    private static readonly TaskCompletionSource Ready = new(
        TaskCreationOptions.RunContinuationsAsynchronously);

    private static readonly Thread UiThread = new(() =>
    {
        var dispatcher = Dispatcher.UIThread;
        Ready.SetResult();
        dispatcher.MainLoop(Shutdown.Token);
    })
    {
        IsBackground = true
    };

    [AssemblyInitialize]
    public static Task Initialize(TestContext context)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        UiThread.Start();
        return Ready.Task;
    }

    [AssemblyCleanup]
    public static void Cleanup()
    {
        Shutdown.Cancel();
        UiThread.Join();
        Shutdown.Dispose();
    }
}