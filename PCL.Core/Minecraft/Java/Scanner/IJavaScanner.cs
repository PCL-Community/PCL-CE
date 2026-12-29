using System.Collections.Generic;
using System.Threading;

namespace PCL.Core.Minecraft.Java.Scanner;

public interface IJavaScanner
{
    void Scan(ICollection<string> results);

    void Scan(ICollection<string> results, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Scan(results);
    }
}