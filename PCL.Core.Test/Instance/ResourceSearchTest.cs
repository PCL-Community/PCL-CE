using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public class ResourceSearchTest
{
    private string _root = null!;

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            "PCLTest",
            "ResourceSearch",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "Sodium.jar"), "");
        File.WriteAllText(Path.Combine(_root, "JEI.jar"), "");
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [TestMethod]
    public void DatapackListOnlyIncludesTopLevelArchives()
    {
        var nested = Directory.CreateDirectory(Path.Combine(_root, "random"));
        Directory.CreateDirectory(Path.Combine(_root, "main.disabled.disabled"));
        Directory.CreateDirectory(Path.Combine(_root, "folder.zip"));
        File.WriteAllText(Path.Combine(nested.FullName, "Nested.zip"), "");
        foreach (
            var file in new[]
            {
                "Alpha.zip",
                "Beta.ZIP.DISABLED",
                "Gamma.zip.old",
                "Delta.zip.disabled.disabled"
            })
            File.WriteAllText(Path.Combine(_root, file), "");

        var files = LocalComp
            .EnumerateDatapacks(_root)
            .Select(entry => entry.FileName)
            .Order()
            .ToArray();
        Assert.AreSequenceEqual(
            [
                "Alpha.zip",
                "Beta.ZIP.DISABLED"
            ],
            files);
    }

    [TestMethod]
    public void FolderSelectionDoesNotOfferEnableOrDisable()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "sub"));
        var entry = new LocalComp.LocalCompFile(Path.Combine(folder.FullName, "__FOLDER__"));
        var vm = new PageInstanceCompResourceViewModel();
        vm.Entries.Add(entry);
        vm.SetSelected(entry, true);

        Assert.IsTrue(vm.IsSelected(entry));
        Assert.IsFalse(vm.CanUpdateSelected);
        Assert.IsFalse(vm.CanEnableSelected);
        Assert.IsFalse(vm.CanDisableSelected);
    }

    [TestMethod]
    public void BackNavigationStopsAtResourceRoot()
    {
        var vm = new PageInstanceCompResourceViewModel
        {
            RootFolderPath = _root + Path.DirectorySeparatorChar
        };
        var sub = Path.Combine(_root, "sub");
        vm.SetCurrentFolder(Path.Combine(sub, "nested"));
        vm.GoBackToParentFolder();
        Assert.AreEqual(sub, vm.CurrentFolderPath);
        Assert.IsTrue(vm.ShowManageBack);

        vm.GoBackToParentFolder();
        vm.GoBackToParentFolder();
        Assert.IsFalse(vm.IsFolderView);
        Assert.IsFalse(vm.ShowManageBack);

        vm.SetCurrentFolder(_root + "-other");
        Assert.IsFalse(vm.IsFolderView);
    }

    [TestMethod]
    public void SearchIsCaseInsensitive()
    {
        var vm = new PageInstanceCompResourceViewModel
        {
            SearchText = "sodium"
        };
        var results = vm.FilterBySearch(
        [
            new LocalComp.LocalCompFile(Path.Combine(_root, "Sodium.jar")),
            new LocalComp.LocalCompFile(Path.Combine(_root, "JEI.jar"))
        ]);

        Assert.HasCount(1, results);
        Assert.AreEqual("Sodium.jar", results[0].FileName);
    }

    [TestMethod]
    public void SearchFindsNestedFolderItems()
    {
        var subFolder = Path.Combine(_root, "sub");
        Directory.CreateDirectory(subFolder);
        File.WriteAllText(Path.Combine(subFolder, "NestedMod.jar"), "");

        var vm = new PageInstanceCompResourceViewModel
        {
            RootFolderPath = _root
        };
        vm.Entries.AddRange(
        [
            new LocalComp.LocalCompFile(Path.Combine(_root, "Sodium.jar")),
            new LocalComp.LocalCompFile(Path.Combine(subFolder, "__FOLDER__")),
            new LocalComp.LocalCompFile(Path.Combine(subFolder, "NestedMod.jar"))
        ]);

        var rootEntries = vm.GetListSource();
        Assert.HasCount(2, rootEntries);
        Assert.Contains(entry => entry.IsFolder, rootEntries);

        vm.SearchText = "NestedMod";
        var searchEntries = vm.FilterBySearch(vm.GetListSource());

        Assert.HasCount(1, searchEntries);
        Assert.AreEqual("NestedMod.jar", searchEntries[0].FileName);
    }

    [TestMethod]
    public void SearchMatchesUppercaseQuery()
    {
        var vm = new PageInstanceCompResourceViewModel
        {
            SearchText = "JEI"
        };
        var results = vm.FilterBySearch(
        [
            new LocalComp.LocalCompFile(Path.Combine(_root, "Sodium.jar")),
            new LocalComp.LocalCompFile(Path.Combine(_root, "JEI.jar"))
        ]);

        Assert.HasCount(1, results);
        Assert.AreEqual("JEI.jar", results[0].FileName);
    }
}