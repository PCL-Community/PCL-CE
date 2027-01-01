using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Platform;

public sealed record NativeUpdateRequest(
    string Feed,
    string Archive,
    string Build,
    string Signature,
    long Bytes);

public interface INativeUpdateSession
{
    long CurrentBuild { get; }
    Task CancellationCompleted => Task.CompletedTask;

    Task PrepareAsync(
        NativeUpdateRequest request,
        IProgress<double> progress,
        CancellationToken token);

    Task<bool> InstallAsync(bool restart);
    void Cancel();
}