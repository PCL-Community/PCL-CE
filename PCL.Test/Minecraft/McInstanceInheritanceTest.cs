using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test.Minecraft;

[TestClass]
[DoNotParallelize]
public sealed class McInstanceInheritanceTest
{
    private readonly string? _previous = GameFolders.mcFolderSelected;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    [TestInitialize]
    public void Initialize()
    {
        GameFolders.mcFolderSelected = _root.FullName + Path.DirectorySeparatorChar;
    }

    [TestCleanup]
    public void Cleanup()
    {
        GameFolders.mcFolderSelected = _previous;
        _root.Delete(true);
    }

    [TestMethod]
    public void EachLevelIsMergedOnceWithChildOverrides()
    {
        _Write("base", """{"libraries":["base"], "arguments":{"game":["--base"]}, "id":"base"}""");
        _Write("middle", """{"inheritsFrom":"base", "libraries":["middle"], "id":"middle"}""");
        _Write(
            "child",
            """
            {
              "inheritsFrom":"middle", "libraries":["child"],
              "arguments":{"game":["--child"]}, "id":"child"
            }
            """);

        var instance = new McInstance("child");
        var json = instance.JsonObject;

        Assert.AreEqual("middle", instance.InheritInstanceName);
        Assert.AreEqual("child", json["id"]!.ToString());
        CollectionAssert.AreEqual(
            new[]
            {
                "base",
                "middle",
                "child"
            },
            json["libraries"]!.AsArray().Select(item => item!.ToString()).ToArray());
        CollectionAssert.AreEqual(
            new[]
            {
                "--base",
                "--child"
            },
            json["arguments"]!["game"]!.AsArray().Select(item => item!.ToString()).ToArray());
    }

    [TestMethod]
    public void InheritanceCycleIsRejectedWithoutCachingPartialJson()
    {
        _Write("first", """{"inheritsFrom":"second"}""");
        _Write("second", """{"inheritsFrom":"first"}""");
        var instance = new McInstance("first");

        Assert.ThrowsExactly<InvalidOperationException>(() => _ = instance.JsonObject);

        _Write("second", """{"mainClass":"example.Main"}""");
        Assert.AreEqual("example.Main", instance.JsonObject["mainClass"]!.ToString());
    }

    [TestMethod]
    public void SelfReferenceDoesNotPropagateToLaunchOrAssetLookup()
    {
        _Write("self", """{"inheritsFrom":"self", "id":"self"}""");
        var instance = new McInstance("self");
        Assert.AreEqual("", instance.InheritInstanceName);
        Assert.AreEqual("self", instance.JsonObject["id"]!.ToString());
    }

    private void _Write(string name, string json)
    {
        var folder = _root.CreateSubdirectory(Path.Combine("versions", name));
        File.WriteAllText(Path.Combine(folder.FullName, name + ".json"), json);
    }
}