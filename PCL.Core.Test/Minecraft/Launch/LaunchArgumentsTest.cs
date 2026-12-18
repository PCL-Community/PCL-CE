using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Minecraft.Instance;
using PCL.Core.Minecraft.Launch;

namespace PCL.Core.Test.Minecraft.Launch;

[TestClass]
public sealed class LaunchArgumentsTest
{
    private MinecraftInstance _instance = null!;
    private string _root = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(Path.GetTempPath(), $"pcl-args-{Guid.NewGuid():N}");
        var dir = Path.Combine(_root, "versions", "1.20.1");
        Directory.CreateDirectory(dir);
        File.WriteAllText(
            Path.Combine(dir, "1.20.1.json"),
            // language=JSON
            """
            {
              "id": "1.20.1",
              "type": "release",
              "releaseTime": "2023-06-12T13:25:51+00:00",
              "mainClass": "net.minecraft.client.main.Main",
              "assets": "5",
              "assetIndex": {
                "id": "5"
              },
              "arguments": {
                "game": [
                  "--username",
                  "${auth_player_name}",
                  "--version",
                  "${version_name}"
                ],
                "jvm": [
                  "-Djava.library.path=${natives_directory}",
                  "-cp",
                  "${classpath}"
                ]
              },
              "libraries": []
            }
            """);
        _instance = new MinecraftInstance(dir, _root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [TestMethod]
    public void TokenizerHandlesQuotes()
    {
        var tokens = ArgumentTokenizer.Split("--name \"hello world\" --value 'a b'");
        Assert.AreSequenceEqual(
            [
                "--name", "hello world",
                "--value", "a b"
            ],
            [.. tokens]);
    }

    [TestMethod]
    public void TokenizerPreservesWindowsPathsAndEmptyArguments()
    {
        var tokens = ArgumentTokenizer.Split(
            "--path C:\\Users\\test --quoted \"C:\\Program Files\\Java\\bin\\java.exe\" --empty \"\"");
        Assert.AreSequenceEqual(
            [
                "--path",
                @"C:\Users\test",
                "--quoted",
                @"C:\Program Files\Java\bin\java.exe",
                "--empty",
                ""
            ],
            [.. tokens]);
    }

    [TestMethod]
    public void PreservesRepeatedValuesAndStandaloneOptiFine()
    {
        var request = new LaunchRequest(_root, _instance.Directory, _instance.Name);
        var credential = new LaunchCredential("Steve", "same", "same", "same", "Legacy");
        _instance.Json["arguments"]!["game"] = new JsonArray(
            "--uuid",
            "${auth_uuid}",
            "--accessToken",
            "${auth_access_token}",
            "--width",
            "900",
            "--height",
            "900",
            "--tweakClass",
            "optifine.OptiFineTweaker");
        var builder = new GameArgumentBuilder(
            _instance,
            credential,
            request,
            [],
            null,
            null!,
            request.Settings);
        Assert.AreSequenceEqual(
            [
                "--uuid",
                "same",
                "--accessToken",
                "same",
                "--width",
                "900",
                "--height",
                "900",
                "--tweakClass",
                "optifine.OptiFineTweaker"
            ],
            [.. builder.Build()]);
    }
}