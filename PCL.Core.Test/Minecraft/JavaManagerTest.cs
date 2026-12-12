using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Java;
using PCL.Core.Minecraft.Java.Parser;
using PCL.Core.Minecraft.Java.Scanner;

namespace PCL.Core.Test.Minecraft;

[TestClass]
public sealed class JavaManagerTest
{
    [TestMethod]
    public async Task ForcedScanStopsWhenInstallerCancels()
    {
        using var source = new CancellationTokenSource();
        var scanner = new CancellingScanner(source);
        var manager = new JavaManager(new PosixJavaParser(), scanner);

        var error =
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                manager.ScanJavaAsync(true, source.Token));

        Assert.AreEqual(source.Token, error.CancellationToken);
        Assert.AreEqual(source.Token, scanner.ReceivedToken);
    }

    private sealed class CancellingScanner(CancellationTokenSource source) : IJavaScanner
    {
        public CancellationToken ReceivedToken { get; private set; }

        public void Scan(ICollection<string> results)
        {
            Assert.Fail();
        }

        public void Scan(ICollection<string> results, CancellationToken cancellationToken)
        {
            ReceivedToken = cancellationToken;
            source.Cancel();
        }
    }
}