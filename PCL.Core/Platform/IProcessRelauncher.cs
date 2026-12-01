using System.Diagnostics;

namespace PCL.Core.Platform;

public interface IProcessRelauncher
{
    Process? Relaunch(string? arguments = null);
}