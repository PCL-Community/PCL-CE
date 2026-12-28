using System.Collections.Generic;
using System.Linq;

namespace PCL.Core.Platform;

public enum RecycleBinOutcome
{
    Moved,
    Unsupported,
    Failed
}

public interface IRecycleBinService
{
    bool IsSupported(string? path);

    bool AreSupported(IEnumerable<string> paths)
    {
        return paths.All(IsSupported);
    }

    RecycleBinOutcome Move(string? path, out string? error);
}