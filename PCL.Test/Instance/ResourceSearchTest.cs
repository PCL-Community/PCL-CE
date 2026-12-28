using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.App;

namespace PCL.Test.Instance;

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
    [DoNotParallelize]
    public void ArchiveIconCacheReusesUnchangedIconsAndRecoversFromReplacements()
    {
        var previousTemp = Paths.Temp;
        var path = Path.Combine(_root, "Sodium.jar");
        try
        {
            Paths.Temp = _root;
            WriteArchive(1);
            var icon = LoadIcon();
            File.SetLastWriteTimeUtc(icon, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var timestamp = File.GetLastWriteTimeUtc(icon);
            Assert.AreEqual(icon, LoadIcon());
            Assert.AreEqual(timestamp, File.GetLastWriteTimeUtc(icon));

            WriteArchive(2);
            var updated = LoadIcon();
            Assert.AreSequenceEqual(
                new byte[]
                {
                    2
                },
                File.ReadAllBytes(updated));
            File.WriteAllBytes(updated, []);
            Assert.AreSequenceEqual(
                new byte[]
                {
                    2
                },
                File.ReadAllBytes(LoadIcon()));
        }
        finally
        {
            Paths.Temp = previousTemp;
        }

        return;

        void WriteArchive(byte value)
        {
            using var stream = File.Create(path);
            using var jar = new ZipArchive(stream, ZipArchiveMode.Create);
            using (var metadata = jar.CreateEntry("fabric.mod.json").Open())
            {
                metadata.Write("""{"schemaVersion":1,"id":"sample","icon":"logo.png"}"""u8);
            }

            using var logo = jar.CreateEntry("logo.png", CompressionLevel.NoCompression).Open();
            logo.WriteByte(value);
        }

        string LoadIcon()
        {
            var entry = new LocalComp.LocalCompFile(path);
            entry.Load();
            entry.EnsureLocalLogoExtracted();
            Assert.IsNotNull(entry.Logo);
            return entry.Logo;
        }
    }

    [TestMethod]
    public void SearchMatchesAcrossAliasesAndKeepsTheBestWeightedScore()
    {
        var aliases = new SearchService.SearchEntry<int>
        {
            searchSource =
            [
                new SearchService.SearchSource(["Unrelated", "Fab ric"]),
                new SearchService.SearchSource("API", 0.25)
            ]
        };
        var single = new SearchService.SearchEntry<int>
        {
            searchSource =
            [
                new SearchService.SearchSource("Fabric"),
                new SearchService.SearchSource("Api", 0.25)
            ]
        };
        var partial = new SearchService.SearchEntry<int>
        {
            searchSource = [new SearchService.SearchSource("Fabric")]
        };

        var results = SearchService.Search([partial, aliases, single], "FAB ric API", 0);
        Assert.AreSequenceEqual([aliases, single], results);
        Assert.AreEqual(single.similarity, aliases.similarity);
        Assert.IsGreaterThan(0d, aliases.similarity);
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
    public void DuplicateFilterTracksCurrentFolderAndKeepsOnlyVisibleSelection()
    {
        var first = new LocalComp.LocalCompFile(Path.Combine(_root, "Sodium.jar"));
        var other = new LocalComp.LocalCompFile(Path.Combine(_root, "JEI.jar"));
        var copy = new LocalComp.LocalCompFile(Path.Combine(_root, "copy.jar"));
        var nested = new LocalComp.LocalCompFile(Path.Combine(_root, "sub", "nested.jar"));
        var vm = new PageInstanceCompResourceViewModel
        {
            RootFolderPath = _root
        };
        first.Comp = new Comp.CompProject(
            new JsonObject
            {
                ["Id"] = "AbC",
                ["Tags"] = new JsonArray()
            });
        nested.Comp = first.Comp;
        vm.SetEntries([first, other, copy, nested]);
        Assert.IsFalse(vm.ShowFilterDuplicate);

        copy.Comp = new Comp.CompProject(
            new JsonObject
            {
                ["Id"] = "abc",
                ["Tags"] = new JsonArray()
            });
        vm.RebuildVisibleEntries();
        Assert.IsTrue(vm.ShowFilterDuplicate);
        vm.SetAllSelected(true);
        vm.ApplyFilter(5);

        Assert.AreSequenceEqual([copy, first], vm.VisibleEntries);
        Assert.HasCount(2, vm.SelectedPaths);
        Assert.IsTrue(vm.IsSelected(first));
        Assert.IsTrue(vm.IsSelected(copy));
        Assert.IsFalse(vm.IsSelected(other));

        copy.Comp = null;
        vm.RebuildVisibleEntries();
        Assert.IsEmpty(vm.VisibleEntries);
        Assert.IsEmpty(vm.SelectedPaths);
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