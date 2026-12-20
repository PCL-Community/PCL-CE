using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class BudgetedJarParserTest
{
    [TestMethod]
    public void DefaultParserDoesNotWriteDiskCacheAndInstanceFactoryUsesInstancePath()
    {
        using var files = new Files();
        var jar = files.Add(Zip());
        var defaultParser = new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full);
        var parsed = defaultParser.Parse(jar);
        Assert.AreSame(parsed, defaultParser.Parse(jar));
        CollectionAssert.AreEquivalent(new[] { jar }, Directory.GetFiles(files.DirectoryPath, "*", SearchOption.AllDirectories));

        var instancePath = Path.Combine(files.DirectoryPath, "instance");
        BudgetedJarParser.ForInstance(instancePath).Parse(jar);
        Assert.IsTrue(File.Exists(Path.Combine(instancePath, "PCL", "JarInJar-v2.bin")));
        Assert.IsFalse(Directory.Exists(Path.Combine(instancePath, "PCL", "JarInJar-v2")));
        Assert.IsFalse(Directory.Exists(Path.Combine(files.DirectoryPath, "PCL")));
    }

    [TestMethod]
    public async Task BatchParserOnlyPersistsWithExplicitInstanceContext()
    {
        using var files = new Files();
        var jar = files.Add(Zip());
        Assert.IsTrue((await LocalModParser.ParseManyAsync([jar])).Single().Succeeded);
        CollectionAssert.AreEquivalent(new[] { jar }, Directory.GetFiles(files.DirectoryPath, "*", SearchOption.AllDirectories));

        var instancePath = Path.Combine(files.DirectoryPath, "instance");
        Assert.IsTrue((await LocalModParser.ParseManyAsync([jar], instancePath: instancePath)).Single().Succeeded);
        Assert.IsTrue(File.Exists(Path.Combine(instancePath, "PCL", "JarInJar-v2.bin")));
        Assert.IsFalse(Directory.Exists(Path.Combine(files.DirectoryPath, "PCL")));
    }

    [TestMethod]
    public void InstanceCachesAreIsolatedForTheSameExternalJar()
    {
        using var files = new Files();
        var jar = files.Add(Zip());
        var first = Path.Combine(files.DirectoryPath, "first");
        var second = Path.Combine(files.DirectoryPath, "second");
        BudgetedJarParser.ForInstance(first).Parse(jar);
        var firstCache = Path.Combine(first, "PCL", "JarInJar-v2.bin");
        Assert.IsTrue(File.Exists(firstCache));
        Assert.IsFalse(Directory.Exists(second));
        BudgetedJarParser.ForInstance(second).Parse(jar);
        var secondCache = Path.Combine(second, "PCL", "JarInJar-v2.bin");
        Assert.IsTrue(File.Exists(secondCache));
        Assert.AreNotEqual(firstCache, secondCache);
        File.Delete(firstCache);
        BudgetedJarParser.ForInstance(second).Parse(jar);
        Assert.IsFalse(File.Exists(firstCache));
        Assert.IsTrue(File.Exists(secondCache));
    }

    [TestMethod]
    public void DiskRestoresRawTreeAcrossParserInstances()
    {
        using var files = new Files();
        var path = files.Add(DeclaredZip(("child.jar", Zip(("fabric.mod.json", DeclarationMetadata())))));
        var directory = Path.Combine(files.DirectoryPath, "cache");
        var original = new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        var inner = new TrackingParser { Fail = true };
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory);
        var restored = parser.Parse(path);
        Assert.AreEqual(0, inner.Calls);
        Assert.AreEqual(original.Size, restored.Size);
        Assert.AreEqual(original.Mods.Single(), restored.Mods.Single());
        var child = restored.NestedJars.Single();
        Assert.AreSame(restored, child.Parent);
        Assert.AreEqual(1, child.Depth);
        Assert.AreEqual(original.NestedJars.Single().FullPath, child.FullPath);
        Assert.AreEqual(original.NestedJars.Single().Source, child.Source);
        Assert.AreSame(restored, parser.Parse(path));
        Assert.AreEqual(0, Directory.GetFiles(directory, "*.tmp").Length);
    }

    [TestMethod]
    [DataRow("ContainerVersion")]
    [DataRow("Entries")]
    [DataRow("Version")]
    [DataRow("RootLimit")]
    [DataRow("EntryLimit")]
    [DataRow("BatchLimit")]
    [DataRow("NodeLimit")]
    [DataRow("DepthLimit")]
    [DataRow("ExpandedBytes")]
    [DataRow("Complete")]
    [DataRow("ParserVersion")]
    [DataRow("Key")]
    [DataRow("Tree")]
    [DataRow("corrupt")]
    public void DiskRejectsInvalidEnvelopesAndRepairsCache(string field)
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var json = ReadCacheJson(cache);
        var entry = json["Entries"]![0]!;
        if (field == "ContainerVersion") json["Version"] = -1;
        else if (field == "Entries") json["Entries"] = null;
        else if (field == "Complete") entry[field] = false;
        else if (field == "ParserVersion") entry[field] = "obsolete";
        else if (field == "Key") entry[field]!["Mtime"] = 0;
        else if (field == "Tree") entry[field] = null;
        else if (field != "corrupt") entry[field] = -1;
        WriteCacheJson(cache, field == "corrupt" ? "{" : json.ToJsonString());
        var inner = new TrackingParser();
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(1, inner.Calls);
        inner.Fail = true;
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(1, inner.Calls);
    }

    [TestMethod]
    public void DiskWritesGZipJsonContainer()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var bytes = File.ReadAllBytes(cache);
        CollectionAssert.AreEqual(new byte[] { 0x1f, 0x8b }, bytes.Take(2).ToArray());
        var json = ReadCacheJson(cache);
        Assert.AreEqual(2, json["Version"]!.GetValue<int>());
        Assert.AreEqual(1, json["Entries"]!.AsArray().Count);
        Assert.AreEqual(path, json["Entries"]![0]!["Key"]!["Path"]!.GetValue<string>());
        Assert.IsFalse(File.Exists(Path.Combine(directory, "JarInJar-v2.json")));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void DiskRejectsDamagedGZipAndRepairsCache(int damage)
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var bytes = File.ReadAllBytes(cache);
        if (damage == 1)
            Array.Resize(ref bytes, bytes.Length / 2);
        else if (damage == 2)
            Array.Resize(ref bytes, bytes.Length - 8);
        else
            bytes[^8] ^= 0xff;
        File.WriteAllBytes(cache, bytes);
        var inner = new TrackingParser();
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(1, inner.Calls);
        inner.Fail = true;
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(1, inner.Calls);
        Assert.AreEqual(1, ReadCacheJson(cache)["Entries"]!.AsArray().Count);
    }

    [TestMethod]
    public void DiskRejectsGZipExpandedBeyondCacheBudget()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var json = ReadCacheJson(cache).ToJsonString();
        using (var output = File.Create(cache))
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        {
            var buffer = new byte[81920];
            Array.Fill(buffer, (byte)' ');
            for (var remaining = BudgetedJarParser.MaxCacheBytes + 1; remaining > 0;)
            {
                var count = (int)Math.Min(remaining, buffer.Length);
                gzip.Write(buffer, 0, count);
                remaining -= count;
            }
            gzip.Write(System.Text.Encoding.UTF8.GetBytes(json));
        }
        Assert.IsTrue(new FileInfo(cache).Length < BudgetedJarParser.MaxCacheBytes);
        var inner = new TrackingParser();
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(1, inner.Calls);
        inner.Fail = true;
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(1, inner.Calls);
    }

    [TestMethod]
    public async Task DiskHitsConsumeSharedBatchBudgetAndPropagateCancellation()
    {
        using var files = new Files();
        var path = files.Add(Zip(("fabric.mod.json", PaddedMetadata(1 << 20))));
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        var inner = new TrackingParser { Fail = true };
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory);
        var results = await parser.ParseManyAsync(Enumerable.Repeat(path, 2049), 4);
        Assert.AreEqual(2049, results.Count(result => result.Succeeded));
        Assert.AreEqual(1, results.Count(result => result.Jar!.Problems.Any(problem => problem.Message.Contains("BatchBytes"))));
        Assert.AreEqual(0, inner.Calls);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var error = Assert.ThrowsExactly<OperationCanceledException>(() =>
            new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path, cancellation.Token));
        Assert.AreEqual(cancellation.Token, error.CancellationToken);
    }

    [TestMethod]
    public void DiskSkipsProblemsCanceledResultsAndUnavailableDirectory()
    {
        using var files = new Files();
        var path = files.Add(DeclaredZip(("bad.jar", new byte[] { 1 })));
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.IsFalse(Directory.Exists(directory));
        var clean = files.Add(Zip());
        using var cancellation = new CancellationTokenSource();
        var inner = new TrackingParser { OnParse = _ => cancellation.Cancel() };
        Assert.ThrowsExactly<OperationCanceledException>(() =>
            new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(clean, cancellation.Token));
        Assert.IsFalse(Directory.Exists(directory));
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: clean).Parse(clean);
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, 0, directory).Parse(clean);
        Assert.IsFalse(Directory.Exists(directory));
    }

    [TestMethod]
    public void DiskSeparatesModesFingerprintsAndBoundsCleanup()
    {
        using var files = new Files();
        var paths = Enumerable.Range(0, 129).Select(_ => files.Add(Zip())).ToArray();
        var directory = Path.Combine(files.DirectoryPath, "instance", "PCL");
        Directory.CreateDirectory(directory);
        var legacy = Path.Combine(directory, "JarInJar.bin");
        var oldJson = Path.Combine(directory, "JarInJar-v2.json");
        var unrelated = Path.Combine(directory, "settings.json");
        File.WriteAllText(legacy, "legacy");
        File.WriteAllText(oldJson, "old json");
        File.WriteAllText(unrelated, "settings");
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory);
        foreach (var path in paths.Take(128)) parser.Parse(path);
        new BudgetedJarParser(new TrackingParser { Fail = true }, JarParsingMode.Full, cacheDirectory: directory).Parse(paths[0]);
        parser.Parse(paths[128]);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var json = ReadCacheJson(cache);
        Assert.AreEqual(128, json["Entries"]!.AsArray().Count);
        Assert.IsTrue(new FileInfo(cache).Length <= BudgetedJarParser.MaxCacheBytes);
        var restored = new TrackingParser { Fail = true };
        var reader = new BudgetedJarParser(restored, JarParsingMode.Full, cacheDirectory: directory);
        reader.Parse(paths[128]);
        restored.Fail = false;
        reader.Parse(paths[0]);
        Assert.AreEqual(1, restored.Calls);
        new BudgetedJarParser(inner, JarParsingMode.Shallow, cacheDirectory: directory).Parse(paths[0]);
        File.SetLastWriteTimeUtc(paths[0], File.GetLastWriteTimeUtc(paths[0]).AddSeconds(2));
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(paths[0]);
        Assert.AreEqual(131, inner.Calls);
        Assert.AreEqual("legacy", File.ReadAllText(legacy));
        Assert.AreEqual("old json", File.ReadAllText(oldJson));
        Assert.AreEqual("settings", File.ReadAllText(unrelated));
        CollectionAssert.AreEquivalent(new[] { oldJson, unrelated }, Directory.GetFiles(directory, "*.json"));
        CollectionAssert.AreEquivalent(new[] { cache, legacy }, Directory.GetFiles(directory, "*.bin"));
        Assert.AreEqual(0, Directory.GetFiles(directory, "*.tmp").Length);
    }

    [TestMethod]
    public void DiskEvictsWhenAggregateWeightLimitIsReached()
    {
        using var files = new Files();
        var payload = new byte[17 << 20];
        Random.Shared.NextBytes(payload);
        var bytes = Zip(("payload.dat", payload));
        var first = files.Add(bytes);
        var second = files.Add(bytes);
        var directory = Path.Combine(files.DirectoryPath, "cache");
        var inner = new TrackingParser();
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(first);
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(second);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var json = ReadCacheJson(cache);
        Assert.AreEqual(1, json["Entries"]!.AsArray().Count);
        inner.Fail = true;
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(second);
        inner.Fail = false;
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(first);
        Assert.AreEqual(3, inner.Calls);
    }

    [TestMethod]
    public async Task ConcurrentParsersKeepMultipleJarsInOneContainer()
    {
        using var files = new Files();
        var paths = Enumerable.Range(0, 32).Select(_ => files.Add(Zip())).ToArray();
        var directory = Path.Combine(files.DirectoryPath, "cache");
        await Task.WhenAll(paths.Select(path => Task.Run(() =>
            new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(path))));
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        CollectionAssert.AreEqual(new[] { cache }, Directory.GetFiles(directory, "*.bin"));
        var json = ReadCacheJson(cache);
        Assert.AreEqual(paths.Length, json["Entries"]!.AsArray().Count);
        var inner = new TrackingParser { Fail = true };
        foreach (var path in paths)
            new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(path);
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void BusyDiskLockDegradesWithoutChangingContainer()
    {
        using var files = new Files();
        var first = files.Add(Zip());
        var second = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full, cacheDirectory: directory).Parse(first);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var before = File.ReadAllBytes(cache);
        using (var lease = new FileStream(cache + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var inner = new TrackingParser();
            new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(second);
            Assert.AreEqual(1, inner.Calls);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(cache));
        }
        new BudgetedJarParser(new TrackingParser { Fail = true }, JarParsingMode.Full, cacheDirectory: directory).Parse(first);
    }

    [TestMethod]
    public void WrapsFullAndShallowAndLeavesStreamsOpen()
    {
        var bytes = Zip(("fabric.mod.json", Metadata), ("lib.jar", Zip(("fabric.mod.json", Metadata))));
        using var fullStream = new MemoryStream(bytes);
        using var shallowStream = new MemoryStream(bytes);
        var full = BudgetedJarParser.Full.Parse(fullStream, "full.jar");
        var shallow = BudgetedJarParser.Shallow.Parse(shallowStream, "shallow.jar");
        Assert.AreEqual(1, full.NestedJars.Count);
        Assert.AreEqual(0, shallow.NestedJars.Count);
        Assert.AreEqual("full.jar", full.Path);
        Assert.IsTrue(fullStream.CanRead);
        Assert.IsTrue(shallowStream.CanRead);
    }

    [TestMethod]
    public void EnforcesNodeBoundaryIncludingRootAndDeclaredArchives()
    {
        var child = Zip();
        var parser = new BudgetedJarParser(new TrackingParser(), JarParsingMode.Full);
        using var allowed = new MemoryStream(DeclaredZip(Enumerable.Range(0, 511)
            .Select(index => ($"{index}.jar", child)).ToArray()));
        parser.Parse(allowed, "allowed.jar");
        using var rejected = new MemoryStream(DeclaredZip(Enumerable.Range(0, 512)
            .Select(index => ($"{index}.jar", child)).ToArray()));
        var partial = parser.Parse(rejected, "rejected.jar");
        Assert.AreEqual(511, partial.NestedJars.Count);
        Assert.IsTrue(partial.Problems.Any(problem => problem.Kind == JarProblemKind.LimitExceeded));
        Assert.AreEqual("root", partial.Mods.Single().Id);
    }

    [TestMethod]
    public void EnforcesDepthBoundaryForDeclaredRenamedArchivesOnlyInFullMode()
    {
        var bytes = Zip();
        for (var index = 0; index < 8; index++)
            bytes = DeclaredZip(("nested.bin", bytes));
        using var allowed = new MemoryStream(bytes);
        BudgetedJarParser.Full.Parse(allowed, "depth8.jar");
        var deeper = DeclaredZip(("nested.bin", bytes));
        using var shallow = new MemoryStream(deeper);
        Assert.AreEqual(0, BudgetedJarParser.Shallow.Parse(shallow, "depth9.jar").NestedJars.Count);
        using var rejected = new MemoryStream(deeper);
        var partial = BudgetedJarParser.Full.Parse(rejected, "depth9.jar");
        Assert.AreEqual(9, partial.DescendantsAndSelf().Count());
        Assert.IsTrue(partial.DescendantsAndSelf().Any(node =>
            node.Problems.Any(problem => problem.Kind == JarProblemKind.LimitExceeded)));
    }

    [TestMethod]
    public void IgnoresUndeclaredArchivesAndNonMetadataPayloads()
    {
        var entries = Enumerable.Range(0, 513).Select(index => ($"{index}.jar", new byte[] { 1, 2, 3 }));
        var bytes = Zip(entries.Concat(new[]
        {
            ("renamed.bin", Zip(("broken.jar", new byte[] { 1 }))),
            ("data.zip", new byte[] { 1 }),
            ("data.litemod", new byte[] { 1 })
        }).ToArray());
        using var full = new MemoryStream(bytes);
        using var shallow = new MemoryStream(bytes);
        Assert.AreEqual(0, BudgetedJarParser.Full.Parse(full, "full.jar").NestedJars.Count);
        Assert.AreEqual(0, BudgetedJarParser.Shallow.Parse(shallow, "shallow.jar").NestedJars.Count);
        using var oversized = new MemoryStream(WithDeclaredSizes(false,
            BudgetedJarParser.MaxEntryBytes + 1, BudgetedJarParser.MaxEntryBytes + 1));
        BudgetedJarParser.Full.Parse(oversized, "payload.jar");
    }

    [TestMethod]
    public void ShallowDoesNotOpenDeclaredArchives()
    {
        using var stream = new MemoryStream(WithDeclaredSizes(true, BudgetedJarParser.MaxEntryBytes + 1));
        var jar = BudgetedJarParser.Shallow.Parse(stream, "shallow.jar");
        Assert.AreEqual(0, jar.NestedJars.Count);
        Assert.AreEqual(1, jar.Mods.Count);
    }

    [TestMethod]
    public void CollectsManifestDeclarationsAndMergesDuplicatePaths()
    {
        using var stream = new MemoryStream(Zip(
            ("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\r\nContainedDeps: lib.jar\r\n"u8.ToArray()),
            ("fabric.mod.json", DeclarationMetadata(" /lib.jar ", "lib.jar", "missing.jar")),
            ("lib.jar", Zip())));
        var jar = BudgetedJarParser.Full.Parse(stream, "root.jar");
        Assert.AreEqual(2, jar.NestedJars.Count);
        var child = jar.NestedJars.Single(node => node.Path == "lib.jar");
        Assert.IsTrue(child.Source.HasFlag(JarInJarSource.Manifest));
        Assert.IsTrue(child.Source.HasFlag(JarInJarSource.Fabric));
        Assert.IsTrue(jar.NestedJars.Single(node => node.Path == "missing.jar").Problems.Count > 0);
    }

    [TestMethod]
    public void RejectsOversizedEntryBeforeCallingInnerParser()
    {
        var inner = new TrackingParser();
        var bytes = WithDeclaredSizes(true, BudgetedJarParser.MaxEntryBytes + 1);
        using var stream = new MemoryStream(bytes);
        var partial = new BudgetedJarParser(inner, JarParsingMode.Full).Parse(stream, "large.jar");
        Assert.AreEqual(1, partial.Mods.Count);
        Assert.IsTrue(partial.Problems.Any(problem => problem.Kind == JarProblemKind.LimitExceeded));
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void RejectsAggregateRootBeforeInflation()
    {
        var bytes = WithDeclaredSizes(true,
            BudgetedJarParser.MaxEntryBytes, BudgetedJarParser.MaxEntryBytes, 1);
        using var stream = new MemoryStream(bytes);
        var partial = BudgetedJarParser.Full.Parse(stream, "root.jar");
        Assert.AreEqual(1, partial.Mods.Count);
        Assert.IsTrue(partial.Problems.Any(problem => problem.Message.Contains("RootBytes")));
    }

    [TestMethod]
    public void CountsExpandedBytesAcrossNestedArchives()
    {
        var child = WithDeclaredSizes(true, BudgetedJarParser.MaxEntryBytes, BudgetedJarParser.MaxEntryBytes);
        using var stream = new MemoryStream(DeclaredZip(("child.jar", child)));
        var partial = BudgetedJarParser.Full.Parse(stream, "root.jar");
        Assert.AreEqual(1, partial.Mods.Count);
        Assert.IsTrue(partial.NestedJars.Single().Problems.Any(problem => problem.Message.Contains("RootBytes")));
    }

    [TestMethod]
    public void RejectsOversizedRootFileBeforeCopying()
    {
        using var files = new Files();
        var path = files.Add([]);
        using (var stream = File.OpenWrite(path))
            stream.SetLength(BudgetedJarParser.MaxRootBytes + 1);
        var error = Assert.ThrowsExactly<JarBudgetExceededException>(() => BudgetedJarParser.Full.Parse(path));
        Assert.AreEqual(JarBudgetKind.RootBytes, error.Kind);
    }

    [TestMethod]
    public async Task SharesBatchBudgetAcrossConcurrentRoots()
    {
        using var files = new Files();
        var path = files.Add(WithDeclaredSizes(true, BudgetedJarParser.MaxEntryBytes, BudgetedJarParser.MaxEntryBytes));
        var results = await BudgetedJarParser.Full.ParseManyAsync(Enumerable.Repeat(path, 8), 4);
        Assert.IsTrue(results.All(result => result.Succeeded));
        Assert.IsTrue(results.Any(result => result.Jar!.DescendantsAndSelf()
            .Any(node => node.Problems.Any(problem => problem.Message.Contains("BatchBytes")))));
    }

    [TestMethod]
    public void CachesOnlySuccessfulCleanResultsAndEvictsLeastRecentlyUsed()
    {
        using var files = new Files();
        var first = files.Add(Zip());
        var second = files.Add(Zip());
        var third = files.Add(Zip());
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, 2);
        var initial = parser.Parse(first);
        parser.Parse(second);
        Assert.AreSame(initial, parser.Parse(first));
        parser.Parse(third);
        parser.Parse(second);
        Assert.AreEqual(4, inner.Calls);
    }

    [TestMethod]
    public void FingerprintUsesModificationTimeAndLength()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full);
        parser.Parse(path);
        parser.Parse(path);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));
        parser.Parse(path);
        var time = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, Zip(("data", new byte[12])));
        File.SetLastWriteTimeUtc(path, time);
        parser.Parse(path);
        Assert.AreEqual(3, inner.Calls);
    }

    [TestMethod]
    public void DoesNotCacheFailuresOrProblemsOnDescendants()
    {
        using var files = new Files();
        var path = files.Add(Zip(("fabric.mod.json", Metadata),
            ("lib.jar", Zip(("fabric.mod.json", "{"u8.ToArray())))));
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full);
        Assert.IsTrue(parser.Parse(path).DescendantsAndSelf().Any(node => node.Problems.Count > 0));
        parser.Parse(path);
        Assert.AreEqual(0, inner.Calls);
        inner.Fail = true;
        Assert.IsTrue(parser.Parse(path).DescendantsAndSelf().Any(node => node.Problems.Count > 0));
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void CanDisableCache()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, 0);
        parser.Parse(path);
        parser.Parse(path);
        Assert.AreEqual(2, inner.Calls);
    }

    [TestMethod]
    public void EvictsWhenCacheWeightLimitIsReached()
    {
        using var files = new Files();
        var payload = new byte[17 << 20];
        Random.Shared.NextBytes(payload);
        var bytes = Zip(("payload.dat", payload));
        var first = files.Add(bytes);
        var second = files.Add(bytes);
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full);
        parser.Parse(first);
        parser.Parse(second);
        parser.Parse(first);
        Assert.AreEqual(3, inner.Calls);
    }

    [TestMethod]
    public async Task CacheHitsStillConsumeBatchBudgetAndAcceptExactLimit()
    {
        using var files = new Files();
        var path = files.Add(Zip(("fabric.mod.json", PaddedMetadata(1 << 20))));
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full);
        parser.Parse(path);
        var results = await parser.ParseManyAsync(Enumerable.Repeat(path, 2049), 1);
        Assert.IsTrue(results.Take(2048).All(result => result.Succeeded && result.Jar!.Problems.Count == 0));
        Assert.IsTrue(results[^1].Jar!.Problems.Single().Message.Contains("BatchBytes"));
        Assert.AreEqual(1, inner.Calls);
    }

    [TestMethod]
    public async Task KeepsInputOrderIsolatesFailuresAndCapsParallelism()
    {
        using var files = new Files();
        var paths = Enumerable.Range(0, 12).Select(_ => files.Add(Zip())).ToArray();
        var inner = new TrackingParser { Delay = 30 };
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, 0);
        var input = paths.Concat([Path.Combine(files.DirectoryPath, "missing.jar")]).ToArray();
        var results = await parser.ParseManyAsync(input, 100);
        CollectionAssert.AreEqual(input, results.Select(result => result.Path).ToArray());
        Assert.IsTrue(results.Take(12).All(result => result.Succeeded));
        Assert.IsInstanceOfType<FileNotFoundException>(results[^1].Error);
        Assert.IsTrue(inner.Peak <= 4);
        Assert.AreEqual(12, inner.Calls);
    }

    [TestMethod]
    public async Task PropagatesCancellationAndNeverCachesCanceledResults()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        using var cancellation = new CancellationTokenSource();
        var inner = new TrackingParser { OnParse = _ => cancellation.Cancel() };
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full);
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await parser.ParseManyAsync([path], cancellationToken: cancellation.Token));
        Assert.AreEqual(cancellation.Token, inner.LastToken);
        inner.OnParse = null;
        parser.Parse(path);
        Assert.AreEqual(2, inner.Calls);
        Assert.ThrowsExactly<OperationCanceledException>(() => parser.Parse(path, cancellation.Token));
    }

    [TestMethod]
    public void CancelsDuringNonSeekableCopyAndDeletesTemporarySnapshot()
    {
        var before = Directory.GetFiles(Path.GetTempPath(), "pcl-jar-*.tmp");
        using var cancellation = new CancellationTokenSource();
        using var stream = new CancelingStream(Zip(), cancellation);
        Assert.ThrowsExactly<OperationCanceledException>(() => BudgetedJarParser.Full.Parse(stream, "cancel.jar", cancellation.Token));
        CollectionAssert.AreEquivalent(before, Directory.GetFiles(Path.GetTempPath(), "pcl-jar-*.tmp"));
        Assert.IsTrue(stream.CanRead);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReportsInvalidDeclaredArchivesWithoutFailingRootOrCachingProblems(bool nested)
    {
        using var files = new Files();
        var bytes = DeclaredZip(("bad.jar", new byte[] { 1, 2, 3 }),
            ("good.jar", Zip(("fabric.mod.json", DeclarationMetadata()))));
        var path = files.Add(nested ? DeclaredZip(("parent.jar", bytes)) : bytes);
        var inner = new TrackingParser();
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full);
        for (var index = 0; index < 2; index++)
        {
            var root = parser.Parse(path);
            Assert.AreEqual(1, root.Mods.Count);
            Assert.AreEqual(0, root.Problems.Count);
            var parent = nested ? root.NestedJars.Single() : root;
            Assert.AreEqual(2, parent.NestedJars.Count);
            Assert.IsTrue(parent.NestedJars.Single(node => node.Path == "bad.jar").Problems.Count > 0);
            var good = parent.NestedJars.Single(node => node.Path == "good.jar");
            Assert.AreEqual(1, good.Mods.Count);
            Assert.AreEqual(0, good.Problems.Count);
        }
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void RejectsInvalidRootBeforeCallingInnerParser()
    {
        var inner = new TrackingParser();
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
        Assert.ThrowsExactly<InvalidDataException>(() =>
            new BudgetedJarParser(inner, JarParsingMode.Full).Parse(stream, "bad.jar"));
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void PropagatesNestedBudgetFailureAfterInvalidDeclaredArchive()
    {
        var inner = new TrackingParser();
        using var stream = new MemoryStream(DeclaredZip(("bad.jar", new byte[] { 1, 2, 3 }),
            ("large.jar", WithDeclaredSizes(true, BudgetedJarParser.MaxEntryBytes + 1))));
        var partial = new BudgetedJarParser(inner, JarParsingMode.Full).Parse(stream, "root.jar");
        Assert.IsTrue(partial.NestedJars.Single(node => node.Path == "bad.jar").Problems.Count > 0);
        Assert.IsTrue(partial.NestedJars.Single(node => node.Path == "large.jar").Problems
            .Any(problem => problem.Kind == JarProblemKind.LimitExceeded));
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void PropagatesCancellationAfterInvalidDeclaredArchive()
    {
        using var cancellation = new CancellationTokenSource();
        var inner = new TrackingParser { OnParse = _ => cancellation.Cancel() };
        using var stream = new MemoryStream(DeclaredZip(("bad.jar", new byte[] { 1, 2, 3 })));
        cancellation.Cancel();
        var error = Assert.ThrowsExactly<OperationCanceledException>(() =>
            new BudgetedJarParser(inner, JarParsingMode.Full).Parse(stream, "root.jar", cancellation.Token));
        Assert.AreEqual(cancellation.Token, error.CancellationToken);
        Assert.AreEqual(0, inner.Calls);
    }

    [TestMethod]
    public void DeletesTemporaryFilesOnNestedValidationFailureAndParserFailure()
    {
        var before = Directory.GetFiles(Path.GetTempPath(), "pcl-jar-*.tmp");
        using (var stream = new MemoryStream(DeclaredZip(("bad.jar", new byte[] { 1, 2, 3 }))))
            Assert.IsTrue(BudgetedJarParser.Full.Parse(stream, "root.jar").NestedJars.Single().Problems.Count > 0);
        using (var stream = new MemoryStream(Zip()))
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                new BudgetedJarParser(new TrackingParser { Fail = true }, JarParsingMode.Full).Parse(stream, "fail.jar"));
        CollectionAssert.AreEquivalent(before, Directory.GetFiles(Path.GetTempPath(), "pcl-jar-*.tmp"));
    }

    [TestMethod]
    public async Task ValidatesArgumentsAndPreCanceledEnumeration()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new BudgetedJarParser((JarParsingMode)99));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new BudgetedJarParser(cacheCapacity: -1));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(async () => await BudgetedJarParser.Full.ParseManyAsync([], 0));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () =>
            await BudgetedJarParser.Full.ParseManyAsync(ThrowingPaths(), cancellationToken: cancellation.Token));
    }

    [TestMethod]
    public async Task ExplicitEmptyScopePrunesOnlySameDirectoryAndMode()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var childDirectory = Path.Combine(files.DirectoryPath, "children");
        Directory.CreateDirectory(childDirectory);
        var child = Path.Combine(childDirectory, "child.jar");
        File.WriteAllBytes(child, Zip());
        var cacheDirectory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(cacheDirectory: cacheDirectory).Parse(path);
        new BudgetedJarParser(cacheDirectory: cacheDirectory).Parse(child);
        new BudgetedJarParser(JarParsingMode.Shallow, cacheDirectory: cacheDirectory).Parse(path);
        var parser = new BudgetedJarParser(cacheDirectory: cacheDirectory);
        await parser.ParseManyAsync([], completedScanDirectory: files.DirectoryPath);
        var entries = ReadCacheJson(Path.Combine(cacheDirectory, "JarInJar-v2.bin"))["Entries"]!.AsArray();
        Assert.AreEqual(2, entries.Count);
        Assert.IsTrue(entries.Any(entry => entry!["Key"]!["Path"]!.GetValue<string>() == child));
        Assert.IsTrue(entries.Any(entry => entry!["Key"]!["Mode"]!.GetValue<int>() == (int)JarParsingMode.Shallow));
    }

    [TestMethod]
    public async Task RecursiveEmptyScanPrunesNestedStaleEntriesWithoutTouchingAdjacentScopesOrModes()
    {
        using var files = new Files();
        var scope = Path.Combine(files.DirectoryPath, "mods");
        var nested = Path.Combine(scope, "nested", "deep");
        var adjacent = Path.Combine(files.DirectoryPath, "mods-other");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(adjacent);
        var root = Path.Combine(scope, "root.jar");
        var child = Path.Combine(nested, "child.jar");
        var neighbor = Path.Combine(adjacent, "neighbor.jar");
        foreach (var path in new[] { root, child, neighbor }) File.WriteAllBytes(path, Zip());
        var cacheDirectory = Path.Combine(files.DirectoryPath, "cache");
        foreach (var path in new[] { root, child, neighbor })
            new BudgetedJarParser(cacheDirectory: cacheDirectory).Parse(path);
        new BudgetedJarParser(JarParsingMode.Shallow, cacheDirectory: cacheDirectory).Parse(child);
        File.Delete(root);
        File.Delete(child);
        await new BudgetedJarParser(cacheDirectory: cacheDirectory).ParseManyAsync([],
            completedScanDirectory: scope + Path.DirectorySeparatorChar, completedScanRecursive: true);
        var entries = ReadCacheJson(Path.Combine(cacheDirectory, "JarInJar-v2.bin"))["Entries"]!.AsArray();
        Assert.AreEqual(2, entries.Count);
        Assert.IsTrue(entries.Any(entry => entry!["Key"]!["Path"]!.GetValue<string>() == neighbor));
        Assert.IsTrue(entries.Any(entry => entry!["Key"]!["Mode"]!.GetValue<int>() == (int)JarParsingMode.Shallow));
    }

    [TestMethod]
    public async Task RecursiveSuccessfulScanRetainsSeenNestedEntriesThroughLocalModParser()
    {
        using var files = new Files();
        var scope = Path.Combine(files.DirectoryPath, "mods");
        var nested = Path.Combine(scope, "nested");
        Directory.CreateDirectory(nested);
        var retained = Path.Combine(nested, "retained.jar");
        var stale = Path.Combine(nested, "stale.jar");
        File.WriteAllBytes(retained, Zip());
        File.WriteAllBytes(stale, Zip());
        await LocalModParser.ParseManyAsync([retained, stale], instancePath: files.DirectoryPath);
        File.Delete(stale);
        await LocalModParser.ParseManyAsync([retained], instancePath: files.DirectoryPath,
            completedScanDirectory: scope, completedScanRecursive: true);
        var entries = ReadCacheJson(Path.Combine(files.DirectoryPath, "PCL", "JarInJar-v2.bin"))["Entries"]!.AsArray();
        Assert.AreEqual(1, entries.Count);
        Assert.AreEqual(retained, entries[0]!["Key"]!["Path"]!.GetValue<string>());
    }

    [TestMethod]
    public async Task RecursiveScanRequiresExplicitScopeAndProtectsPartialAndCanceledScans()
    {
        using var files = new Files();
        var scope = Path.Combine(files.DirectoryPath, "mods");
        Directory.CreateDirectory(Path.Combine(scope, "nested"));
        var stale = Path.Combine(scope, "nested", "stale.jar");
        File.WriteAllBytes(stale, Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(cacheDirectory: directory).Parse(stale);
        File.Delete(stale);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var before = File.ReadAllBytes(cache);
        await new BudgetedJarParser(cacheDirectory: directory).ParseManyAsync([], completedScanRecursive: true);
        var bad = files.Add(DeclaredZip(("bad.jar", new byte[] { 1 })));
        await new BudgetedJarParser(cacheDirectory: directory).ParseManyAsync([bad],
            completedScanDirectory: scope, completedScanRecursive: true);
        await new BudgetedJarParser(cacheDirectory: directory).ParseManyAsync([stale],
            completedScanDirectory: scope, completedScanRecursive: true);
        using var cancellation = new CancellationTokenSource();
        var clean = files.Add(Zip());
        var inner = new TrackingParser { OnParse = _ => cancellation.Cancel() };
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).ParseManyAsync([clean],
                cancellationToken: cancellation.Token, completedScanDirectory: scope, completedScanRecursive: true));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(cache));
    }

    [TestMethod]
    public void CacheProbeOnlyReturnsFingerprintAndModeMatchingCompleteTreesWithoutParsing()
    {
        using var files = new Files();
        var path = files.Add(DeclaredZip(("child.jar", Zip())));
        var directory = Path.Combine(files.DirectoryPath, "cache");
        var inner = new TrackingParser { Fail = true };
        Assert.IsFalse(new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).TryGetCached(path, out _));
        Assert.IsFalse(Directory.Exists(directory));
        new BudgetedJarParser(cacheDirectory: directory).Parse(path);
        var parser = new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        var before = File.ReadAllBytes(cache);
        Assert.IsTrue(parser.TryGetCached(path, out var cached));
        Assert.AreEqual(1, cached.NestedJars.Count);
        Assert.IsTrue(parser.TryGetCached(path, out var memory));
        Assert.AreSame(cached, memory);
        Assert.IsFalse(new BudgetedJarParser(inner, JarParsingMode.Shallow, cacheDirectory: directory)
            .TryGetCached(path, out _));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsExactly<OperationCanceledException>(() => parser.TryGetCached(path, out _, cancellation.Token));
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddSeconds(2));
        Assert.IsFalse(parser.TryGetCached(path, out _));
        File.Delete(path);
        Assert.IsFalse(parser.TryGetCached(path, out _));
        Assert.AreEqual(0, inner.Calls);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(cache));
    }

    [TestMethod]
    public async Task CacheProbeReusesReadOnlyDiskSessionUntilBatchParsingInvalidatesIt()
    {
        using var files = new Files();
        var first = files.Add(Zip());
        var second = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        var writer = new BudgetedJarParser(cacheDirectory: directory);
        writer.Parse(first);
        writer.Parse(second);
        var reader = new BudgetedJarParser(new TrackingParser { Fail = true }, JarParsingMode.Full, cacheDirectory: directory);
        Assert.IsTrue(reader.TryGetCached(first, out _));
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        File.Delete(cache);
        Assert.IsTrue(reader.TryGetCached(second, out _));
        await reader.ParseManyAsync([]);
        var third = files.Add(Zip());
        writer.Parse(third);
        Assert.IsTrue(reader.TryGetCached(third, out _));
    }

    [TestMethod]
    public async Task PartialAndCanceledScansDoNotPruneAndHitsDoNotRewrite()
    {
        using var files = new Files();
        var path = files.Add(Zip());
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(cacheDirectory: directory).Parse(path);
        var cache = Path.Combine(directory, "JarInJar-v2.bin");
        File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddDays(-1));
        var stamp = File.GetLastWriteTimeUtc(cache);
        await new BudgetedJarParser(cacheDirectory: directory).ParseManyAsync([path]);
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(cache));
        var bad = files.Add(DeclaredZip(("bad.jar", new byte[] { 1 })));
        await new BudgetedJarParser(cacheDirectory: directory).ParseManyAsync([bad], completedScanDirectory: files.DirectoryPath);
        Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(cache));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await new BudgetedJarParser(cacheDirectory: directory).ParseManyAsync([],
                cancellationToken: canceled.Token, completedScanDirectory: files.DirectoryPath));
        Assert.AreEqual(1, ReadCacheJson(cache)["Entries"]!.AsArray().Count);
    }

    [TestMethod]
    public void DisabledRenameRebuildsRootAndParentsAndVerifiesFingerprint()
    {
        using var files = new Files();
        var path = files.Add(DeclaredZip(("child.jar", Zip())));
        var directory = Path.Combine(files.DirectoryPath, "cache");
        new BudgetedJarParser(cacheDirectory: directory).Parse(path);
        var disabled = path + ".disabled";
        File.Move(path, disabled);
        var inner = new TrackingParser { Fail = true };
        var root = new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(disabled);
        Assert.AreEqual(disabled, root.Path);
        Assert.AreSame(root, root.NestedJars.Single().Parent);
        StringAssert.Contains(root.NestedJars.Single().FullPath, disabled);
        Assert.AreEqual(0, inner.Calls);
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory)
            .ParseManyAsync([disabled], completedScanDirectory: files.DirectoryPath).GetAwaiter().GetResult();
        var again = new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(disabled);
        Assert.AreEqual(disabled, again.Path);
        Assert.AreEqual(0, inner.Calls);
        Assert.AreEqual(1, ReadCacheJson(Path.Combine(directory, "JarInJar-v2.bin"))["Entries"]!.AsArray().Count);
        File.SetLastWriteTimeUtc(disabled, File.GetLastWriteTimeUtc(disabled).AddSeconds(2));
        inner.Fail = false;
        new BudgetedJarParser(inner, JarParsingMode.Full, cacheDirectory: directory).Parse(disabled);
        Assert.AreEqual(1, inner.Calls);
    }

    private static System.Text.Json.Nodes.JsonNode ReadCacheJson(string path)
    {
        using var input = File.OpenRead(path);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        return System.Text.Json.Nodes.JsonNode.Parse(gzip)!;
    }

    private static void WriteCacheJson(string path, string json)
    {
        using var output = File.Create(path);
        using var gzip = new GZipStream(output, CompressionLevel.Optimal);
        gzip.Write(System.Text.Encoding.UTF8.GetBytes(json));
    }

    private static IEnumerable<string> ThrowingPaths()
    {
        yield return Fail();

        static string Fail() => throw new InvalidOperationException();
    }

    private static byte[] Metadata => """{"schemaVersion":1,"id":"root","version":"1","jars":[{"file":"lib.jar"}]}"""u8.ToArray();

    private static byte[] Zip(params (string Path, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var entry in entries)
            {
                using var output = archive.CreateEntry(entry.Path).Open();
                output.Write(entry.Content);
            }
        return stream.ToArray();
    }

    private static byte[] DeclarationMetadata(params string[] paths)
        => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            id = "root",
            version = "1",
            jars = paths.Select(path => new { file = path }).ToArray()
        });

    private static byte[] DeclaredZip(params (string Path, byte[] Content)[] entries)
        => Zip(entries.Prepend(("fabric.mod.json", DeclarationMetadata(entries.Select(entry => entry.Path).ToArray()))).ToArray());

    private static byte[] PaddedMetadata(int size)
    {
        var bytes = new byte[size];
        Array.Fill(bytes, (byte)' ');
        DeclarationMetadata().CopyTo(bytes, 0);
        return bytes;
    }

    private static byte[] WithDeclaredSizes(bool declared, params long[] sizes)
    {
        var entries = sizes.Select((_, index) => ($"{index}.dat", Array.Empty<byte>())).ToArray();
        var bytes = declared ? DeclaredZip(entries) : Zip(entries);
        var index = 0;
        for (var offset = 0; offset <= bytes.Length - 46; offset++)
        {
            if (BitConverter.ToUInt32(bytes, offset) != 0x02014b50)
                continue;
            var nameLength = BitConverter.ToUInt16(bytes, offset + 28);
            if (System.Text.Encoding.UTF8.GetString(bytes, offset + 46, nameLength) == "fabric.mod.json")
                continue;
            BitConverter.GetBytes((uint)sizes[index++]).CopyTo(bytes, offset + 24);
        }
        Assert.AreEqual(sizes.Length, index);
        return bytes;
    }

    private sealed class Files : IDisposable
    {
        public string DirectoryPath { get; } = Path.Combine(Path.GetTempPath(), "pcl-budget-test-" + Guid.NewGuid().ToString("N"));

        public string Add(byte[] bytes)
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = Path.Combine(DirectoryPath, Guid.NewGuid().ToString("N") + ".jar");
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void Dispose()
        {
            if (Directory.Exists(DirectoryPath))
                Directory.Delete(DirectoryPath, true);
        }
    }

    private sealed class TrackingParser : IJarParser
    {
        public int Calls;
        public int Peak;
        public int Delay;
        public bool Fail;
        public Action<CancellationToken>? OnParse;
        public CancellationToken LastToken;
        private int _active;

        public JarNode Parse(string path, CancellationToken cancellationToken = default)
        {
            using var stream = File.OpenRead(path);
            return Parse(stream, path, cancellationToken);
        }

        public JarNode Parse(Stream stream, string? name = null, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            var active = Interlocked.Increment(ref _active);
            int previous;
            do
            {
                previous = Peak;
            } while (active > previous && Interlocked.CompareExchange(ref Peak, active, previous) != previous);
            try
            {
                LastToken = cancellationToken;
                OnParse?.Invoke(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (Fail)
                    throw new InvalidOperationException("test failure");
                Thread.Sleep(Delay);
                return JarParser.Default.Parse(stream, name, cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }

    private sealed class CancelingStream(byte[] bytes, CancellationTokenSource cancellation) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, count);
            cancellation.Cancel();
            return read;
        }
    }
}
