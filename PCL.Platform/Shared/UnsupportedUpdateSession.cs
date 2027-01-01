using PCL.Core.Platform;

namespace PCL.Platform;

internal sealed class UnsupportedUpdateSession : INativeUpdateSession
{
    public long CurrentBuild => 0;

    public Task PrepareAsync(
        NativeUpdateRequest request,
        IProgress<double> progress,
        CancellationToken token)
    {
        throw new PlatformNotSupportedException();
    }

    public Task<bool> InstallAsync(bool restart)
    {
        throw new PlatformNotSupportedException();
    }

    public void Cancel()
    {
    }
}