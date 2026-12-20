using System;
using System.IO;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class LocalCompMetadataCoordinatorTest
{
    [TestMethod]
    public void NewGenerationCancelsAndRejectsOldResults()
    {
        var coordinator = new LocalCompMetadataCoordinator();
        var page = new object();
        using var first = coordinator.Begin(page, Path.GetTempPath());
        using var second = coordinator.Begin(page, Path.GetTempPath());
        Assert.IsTrue(first.Token.IsCancellationRequested);
        Assert.IsTrue(second.Generation > first.Generation);
        Assert.IsFalse(first.TryApply(page, Path.GetTempPath(), () => Assert.Fail()));
        Assert.IsTrue(second.TryApply(page, Path.GetTempPath(), () => { }));
    }

    [TestMethod]
    public void CancellationRejectsQueuedApplication()
    {
        var coordinator = new LocalCompMetadataCoordinator();
        var page = new object();
        using var cancellation = new CancellationTokenSource();
        using var session = coordinator.Begin(page, Path.GetTempPath(), cancellation.Token);
        cancellation.Cancel();
        Assert.IsFalse(session.TryApply(page, Path.GetTempPath(), () => Assert.Fail()));
    }

    [TestMethod]
    public void NavigationAndInstanceSwitchRejectResults()
    {
        var coordinator = new LocalCompMetadataCoordinator();
        var page = new object();
        using var session = coordinator.Begin(page, Path.GetTempPath());
        Assert.IsFalse(session.TryApply(new object(), Path.GetTempPath(), () => Assert.Fail()));
        Assert.IsFalse(session.TryApply(page, Path.Combine(Path.GetTempPath(), "other"), () => Assert.Fail()));
        coordinator.Cancel(new object());
        Assert.IsFalse(session.Token.IsCancellationRequested);
        coordinator.Cancel(page);
        Assert.IsTrue(session.Token.IsCancellationRequested);
        Assert.IsFalse(session.TryApply(page, Path.GetTempPath(), () => Assert.Fail()));
    }

    [TestMethod]
    public void OldSessionDisposalCannotClearNewInstance()
    {
        var coordinator = new LocalCompMetadataCoordinator();
        var oldPage = new object();
        var newPage = new object();
        var first = coordinator.Begin(oldPage, Path.GetTempPath());
        using var second = coordinator.Begin(newPage, Path.Combine(Path.GetTempPath(), "new-instance"));
        coordinator.Cancel(oldPage);
        first.Dispose();
        Assert.IsFalse(second.Token.IsCancellationRequested);
        Assert.IsTrue(second.TryApply(newPage, Path.Combine(Path.GetTempPath(), "new-instance"), () => { }));
    }

    [TestMethod]
    public void RenamedAndModifiedFilesRejectSnapshot()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "mod.jar");
            File.WriteAllText(path, "original");
            var stamp = LocalCompFileStamp.Capture(path)!.Value;
            Assert.IsTrue(stamp.Matches(path));
            var renamed = path + ".disabled";
            File.Move(path, renamed);
            Assert.IsFalse(stamp.Matches(path));
            Assert.IsFalse(stamp.Matches(renamed));
            File.Move(renamed, path);
            File.AppendAllText(path, "modified");
            Assert.IsFalse(stamp.Matches(path));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
