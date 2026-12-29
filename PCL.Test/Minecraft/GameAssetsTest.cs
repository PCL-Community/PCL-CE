using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Test.Minecraft;

[TestClass]
[DoNotParallelize]
public sealed class GameAssetsTest
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void IndexKeepsSourcePathsAndResolvesLegacyAndObjectLayouts(bool isVirtual)
    {
        var root = Directory.CreateTempSubdirectory();
        var previous = GameFolders.mcFolderSelected;
        try
        {
            GameFolders.mcFolderSelected = root.FullName + Path.DirectorySeparatorChar;
            var instance = new McInstance("sample")
            {
                JsonObject = new JsonObject
                {
                    ["assets"] = "sample"
                }
            };
            var index = root.CreateSubdirectory(Path.Combine("assets", "indexes"));
            File.WriteAllText(
                Path.Combine(index.FullName, "sample.json"),
                $$"""
                  {
                    "virtual": "{{isVirtual}}",
                    "objects": {
                      "sounds/test.ogg": { "hash": "abcdef", "size": " 4294967297 " },
                      "music/test.ogg": { "Hash": "abcdef", "Size": 4294967297 },
                    }
                  }
                  """,
                isVirtual ? Encoding.Unicode : Encoding.UTF8);

            var assets = GameAssets.McAssetsListGet(instance);

            Assert.AreEqual(2, assets.Count);
            Assert.AreEqual("sounds/test.ogg", assets[0].sourcePath);
            Assert.AreEqual("music/test.ogg", assets[1].sourcePath);
            foreach (var asset in assets)
            {
                var expected = isVirtual
                    ? Path.Combine(
                        root.FullName,
                        "assets",
                        "virtual",
                        "legacy",
                        asset.sourcePath.Replace('/', Path.DirectorySeparatorChar))
                    : Path.Combine(root.FullName, "assets", "objects", "ab", "abcdef");
                Assert.AreEqual(expected, asset.localPath);
                Assert.AreEqual(4294967297L, asset.size);
            }
        }
        finally
        {
            GameFolders.mcFolderSelected = previous;
            root.Delete(true);
        }
    }
}