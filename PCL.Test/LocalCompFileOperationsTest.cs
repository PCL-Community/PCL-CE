using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
    public async Task LeavingDuringNestedBatchRequiresReloadOnReturn()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var nested = folder.CreateSubdirectory("nested");
            var path = Path.Combine(nested.FullName, "sample.jar");
            ZipFile.Open(path, ZipArchiveMode.Create).Dispose();
            var entry = new LocalComp.LocalCompFile(path);
            var vm = new PageInstanceCompResourceViewModel
            {
                RootFolderPath = folder.FullName
            };
            vm.Entries.Add(entry);
            vm.SetSelected(entry, true);
            var reloaded = false;
            vm.ReloadRequested += () => reloaded = true;
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(vm.IsChangingFiles) && vm.IsChangingFiles)
                    vm.InvalidateList();
            };

            await vm.SetSelectedEnabledAsync(false);
            Assert.IsTrue(File.Exists(path + ".disabled"));
            Assert.IsFalse(reloaded);
            Assert.IsFalse(CompLocalUpdateRegistry.IsUpdating(folder.FullName));
            vm.ResetListViewState();
            Assert.IsTrue(vm.RequiresReload);
            vm.BeginLoading();
            Assert.IsFalse(vm.RequiresReload);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void MultipleVersionsCanShareOnlyAnIdenticalUpdate(bool identical)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var first = Path.Combine(folder.FullName, "first.jar");
            var second = Path.Combine(folder.FullName, "second.jar");
            var target = Path.Combine(folder.FullName, "latest.jar");
            var download = Path.Combine(folder.FullName, "download");
            var next = Path.Combine(folder.FullName, "next");
            File.WriteAllText(download, "new");
            File.WriteAllText(next, identical ? "new" : "alt");
            var batch = new LocalCompFileOperations.ReplacementBatch(
            [
                (new LocalComp.LocalCompFile(first), download, target),
                (new LocalComp.LocalCompFile(second), next, target)
            ]);

            if (identical)
            {
                Assert.AreEqual(2, batch.Apply(CancellationToken.None));
                Assert.AreEqual("new", File.ReadAllText(target));
            }
            else
            {
                File.WriteAllText(first, "first");
                File.WriteAllText(second, "second");
                Assert.ThrowsExactly<IOException>(() => batch.Apply(CancellationToken.None));
                Assert.IsFalse(File.Exists(target));
                Assert.AreEqual("first", File.ReadAllText(first));
                Assert.AreEqual("second", File.ReadAllText(second));
            }

            Assert.IsFalse(File.Exists(download));
            Assert.IsFalse(File.Exists(next));
        }
        finally
        {
            folder.Delete(true);
        }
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
            Assert.AreEqual(1, batch.ReplacedCount);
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
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task InterruptedReplacementRestoresOriginalsOrKeepsBlockedBackups(
        bool cancel,
        bool blockRestore)
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var cancellation = new CancellationTokenSource();
            var first = Path.Combine(folder.FullName, "first.jar.disabled");
            var second = Path.Combine(folder.FullName, "second.jar");
            var target = Path.Combine(folder.FullName, "updated.jar.disabled");
            var other = Path.Combine(folder.FullName, "other.jar");
            var download = Path.Combine(folder.FullName, "download");
            var next = Path.Combine(folder.FullName, "next");
            await File.WriteAllTextAsync(first, "first", cancellation.Token);
            await File.WriteAllTextAsync(second, "second", cancellation.Token);
            await File.WriteAllTextAsync(target, "existing", cancellation.Token);
            await File.WriteAllTextAsync(download, "new", cancellation.Token);
            await File.WriteAllTextAsync(next, "other", cancellation.Token);

            LocalCompFileOperations.ReplacementBatch? batch = null;
            var discardPending = false;
            batch = new LocalCompFileOperations.ReplacementBatch(
                new ObservedList<(LocalComp.LocalCompFile, string, string)>(
                    [
                        (new LocalComp.LocalCompFile(first), download, target),
                        (new LocalComp.LocalCompFile(second), next, other)
                    ],
                    () =>
                    {
                        if (!File.Exists(target) || File.ReadAllText(target) != "new") return;
                        if (blockRestore)
                            Directory.CreateDirectory(first);
                        if (cancel)
                            cancellation.Cancel();
                        else
                            File.Delete(next);
                        discardPending = !batch!.DiscardAsync().IsCompleted;
                    }));
            if (cancel)
                Assert.ThrowsExactly<OperationCanceledException>(() =>
                    batch.Apply(cancellation.Token));
            else
                Assert.ThrowsExactly<FileNotFoundException>(() => batch.Apply(cancellation.Token));
            Assert.IsTrue(discardPending);
            await batch.DiscardAsync();
            Assert.AreEqual(0, batch.ReplacedCount);

            Assert.AreEqual("second", await File.ReadAllTextAsync(second, CancellationToken.None));
            Assert.AreEqual(
                "existing",
                await File.ReadAllTextAsync(target, CancellationToken.None));
            if (blockRestore)
            {
                var backups = Directory.GetFiles(
                    folder.FullName,
                    Path.GetFileName(first),
                    SearchOption.AllDirectories);
                Assert.HasCount(1, backups);
                Assert.AreEqual(
                    "first",
                    await File.ReadAllTextAsync(backups[0], CancellationToken.None));
                Assert.IsNotNull(batch.RollbackError);
                Assert.Contains(backups[0], batch.RollbackError);

                var custom = Directory.CreateDirectory(Path.Combine(folder.FullName, ".pcl-mods"));
                var nested = Path.Combine(custom.FullName, "nested.jar");
                await File.WriteAllTextAsync(nested, "nested", CancellationToken.None);
                var entries = LocalComp.LoadResourceListFiles(
                    new LocalComp.CompLocalLoaderData
                    {
                        compPath = folder.FullName,
                        compType = Comp.CompType.Mod
                    });
                Assert.IsTrue(entries.Exists(entry => entry.path == nested));
                var backupFolder = Path.GetDirectoryName(backups[0]);
                Assert.IsFalse(entries.Exists(entry => entry.ActualPath == backupFolder));
                Assert.IsFalse(entries.Exists(entry => entry.path == backups[0]));
            }
            else
            {
                Assert.IsNull(batch.RollbackError);
                Assert.AreEqual(
                    "first",
                    await File.ReadAllTextAsync(first, CancellationToken.None));
                Assert.HasCount(3, Directory.GetFileSystemEntries(folder.FullName));
            }
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private sealed class ObservedList<T>(T[] items, Action beforeSecond) : IReadOnlyList<T>
    {
        public int Count => items.Length;
        public T this[int index] => items[index];

        public IEnumerator<T> GetEnumerator()
        {
            yield return items[0];
            beforeSecond();
            yield return items[1];
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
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