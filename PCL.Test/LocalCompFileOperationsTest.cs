using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test;

[TestClass]
public sealed class LocalCompFileOperationsTest
{
    [TestMethod]
    public void CsvEscapeQuotesOnlyWhenNeeded()
    {
        Assert.AreEqual("plain", LocalCompFileOperations.CsvEscape("plain"));
        Assert.AreEqual("\"a,b\"", LocalCompFileOperations.CsvEscape("a,b"));
        Assert.AreEqual("\"a\"\"b\"", LocalCompFileOperations.CsvEscape("a\"b"));
        Assert.AreEqual("\"a\r\nb\"", LocalCompFileOperations.CsvEscape("a\r\nb"));
    }

    [TestMethod]
    public void SelectedEntriesKeepOneExactMatchForEachSelectedPath()
    {
        var first = new LocalComp.LocalCompFile("mods/same.jar");
        var disabled = new LocalComp.LocalCompFile("mods/same.jar.disabled");
        var second = new LocalComp.LocalCompFile("mods/other.jar");
        var differentCase = new LocalComp.LocalCompFile("mods/SAME.jar");
        var state = new LocalCompSelectionState();
        state.Add(second.RawPath);
        state.Add(first.RawPath);
        state.Add("missing.jar");
        var entries = state.GetSelectedEntries(
            [differentCase, first, disabled, second],
            entry => entry.RawPath);
        Assert.AreSequenceEqual([second, first], entries);
    }

    [TestMethod]
    public async Task BatchHoldsFolderUntilAllChangesFinishEvenAfterFailure()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        await Assert.ThrowsExactlyAsync<IOException>(() =>
            CompLocalUpdateRegistry.RunBatchAsync(
                folder,
                () =>
                {
                    CompLocalUpdateRegistry.Begin(folder);
                    CompLocalUpdateRegistry.End(folder + Path.DirectorySeparatorChar);
                    Assert.IsTrue(CompLocalUpdateRegistry.IsUpdating(folder));
                    throw new IOException();
                }));
        Assert.IsFalse(CompLocalUpdateRegistry.IsUpdating(folder));
    }

    [TestMethod]
    public void ReplacementPreservesDisabledFileAndCannotRunTwice()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var name = Path.Combine(folder.FullName, "example.jar.disabled");
            var download = Path.Combine(folder.FullName, "download");
            File.WriteAllText(download, "new");
            var batch = new LocalCompFileOperations.ReplacementBatch(
                [(new LocalComp.LocalCompFile(name), download, name)]);
            Assert.AreEqual(1, batch.Apply(CancellationToken.None));
            Assert.AreEqual("new", File.ReadAllText(name));
            Assert.IsFalse(File.Exists(download));
            Assert.AreEqual(0, batch.Apply(CancellationToken.None));
            Assert.IsFalse(CompLocalUpdateRegistry.IsUpdating(folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod]
    public void CancelledReplacementCleansOnlyItsTemporaryDownload()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var name = Path.Combine(folder.FullName, "example.jar");
            var download = Path.Combine(folder.FullName, "download");
            File.WriteAllText(name, "original");
            File.WriteAllText(download, "new");
            var batch = new LocalCompFileOperations.ReplacementBatch(
                [(new LocalComp.LocalCompFile(name), download, name)]);
            Assert.ThrowsExactly<OperationCanceledException>(() =>
                batch.Apply(new CancellationToken(true)));
            Assert.AreEqual("original", File.ReadAllText(name));
            Assert.IsFalse(File.Exists(download));
            Assert.IsFalse(CompLocalUpdateRegistry.IsUpdating(folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod]
    public void SelectionStateTracksKeys()
    {
        var state = new LocalCompSelectionState();

        state.Add("a");
        state.Add("A");
        state.Add("b");

        Assert.AreEqual(2, state.Count);
        Assert.IsTrue(state.Contains("a"));
        Assert.IsTrue(state.Contains("B"));

        state.RemoveWhere(key => key == "b");
        Assert.IsFalse(state.Contains("b"));

        state.SetSelected(["a", "c"], false);
        Assert.AreEqual(0, state.Count);

        state.SetSelected(["a", "c"], true);
        Assert.AreEqual(2, state.Count);
    }
}