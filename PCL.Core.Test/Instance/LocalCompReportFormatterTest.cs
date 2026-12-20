using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using McModInfo.Parser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class LocalCompReportFormatterTest
{
    [TestMethod]
    public void TxtIncludesRootRecursivePathsAllModNamesVersionsAndLibraryCoordinates()
    {
        var entry = Entry(CreateTree());

        var text = LocalCompReportFormatter.FormatTxt([entry]);

        Assert.AreEqual(string.Join(Environment.NewLine,
            "root.jar - Root Mod (root) 1.0",
            "  - root.jar!/META-INF/jars/multi.jar - First Mod (first) 2.0, Second Mod (second) 3.0 [Fabric]",
            "    - root.jar!/META-INF/jars/multi.jar!/META-INF/jarjar/library.jar - com.example:library:4.0 [JarJar]",
            string.Empty), text);
    }

    [TestMethod]
    public void CsvRetainsOriginalColumnsAndAddsRecursiveEmbeddedSummary()
    {
        var text = LocalCompReportFormatter.FormatCsv([Entry(CreateTree())]);
        var summary = "root.jar!/META-INF/jars/multi.jar - First Mod (first) 2.0, Second Mod (second) 3.0 [Fabric]"
            + Environment.NewLine
            + "root.jar!/META-INF/jars/multi.jar!/META-INF/jarjar/library.jar - com.example:library:4.0 [JarJar]";

        Assert.AreEqual("文件名,资源名称,资源版本,此版本更新时间,Mod ID,对应平台工程 ID,文件大小（字节）,文件路径,内嵌摘要"
            + Environment.NewLine
            + "root.jar,Root Mod,1.0,2026-12-13 12:34:56,root,project,123,/mods/root.jar,\""
            + summary + "\"" + Environment.NewLine, text);
    }

    [TestMethod]
    public void CsvEscapesCommasQuotesAndCrLfInExistingColumnsAndEmbeddedNames()
    {
        const string name = "Embedded, \"quoted\"\r\nnext";
        var nested = Zip(("fabric.mod.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, id = "nested", version = "2", name
        })));
        var bytes = Zip(("fabric.mod.json", Encoding.UTF8.GetBytes("""
            {"schemaVersion":1,"id":"root","version":"1","jars":[{"file":"nested.jar"}]}
            """)), ("nested.jar", nested));
        using var stream = new MemoryStream(bytes);
        var entry = Entry(JarParser.Default.Parse(stream, "root.jar")) with
        {
            FileName = "a,b.jar",
            ResourceName = "Name \"quoted\"",
            Version = "line1\r\nline2",
            FilePath = "/mods/a,b.jar"
        };

        var text = LocalCompReportFormatter.FormatCsv([entry]);

        StringAssert.Contains(text, "\"a,b.jar\",\"Name \"\"quoted\"\"\",\"line1\r\nline2\"");
        StringAssert.Contains(text, ",123,\"/mods/a,b.jar\",\"root.jar!/nested.jar - Embedded, \"\"quoted\"\"\r\nnext (nested) 2 [Fabric]\"");
    }

    [TestMethod]
    public void EmptyAndNonModEntriesRemainExportableWithoutEmbeddedContent()
    {
        var entry = Entry(null) with { FileName = "resource.zip" };

        Assert.AreEqual("resource.zip" + Environment.NewLine, LocalCompReportFormatter.FormatTxt([entry]));
        StringAssert.EndsWith(LocalCompReportFormatter.FormatCsv([entry]), "/mods/root.jar," + Environment.NewLine);
        Assert.AreEqual(string.Empty, LocalCompReportFormatter.FormatTxt([]));
        Assert.AreEqual(1, LocalCompReportFormatter.FormatCsv([]).Split(Environment.NewLine,
            StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [TestMethod]
    public void PendingMetadataIsExplicitlyIncompleteInBothExports()
    {
        var entry = Entry(null) with { IsComplete = false };
        Assert.AreEqual("root.jar - [Incomplete]" + Environment.NewLine,
            LocalCompReportFormatter.FormatTxt([entry]));
        StringAssert.EndsWith(LocalCompReportFormatter.FormatCsv([entry]),
            ",[Incomplete]" + Environment.NewLine);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BrokenNestedArchiveProblemsAppearOnDescendants(bool descendant)
    {
        const string brokenPath = "broken,\"quoted\".jar";
        var owner = Zip(("fabric.mod.json", JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1, id = "owner", name = "Owner", version = "1",
            jars = new[] { new { file = brokenPath } }
        })), (brokenPath, Encoding.UTF8.GetBytes("not a zip")));
        var bytes = descendant
            ? Zip(("fabric.mod.json", Encoding.UTF8.GetBytes("""
                {"schemaVersion":1,"id":"root","name":"Root Mod","version":"1.0","jars":[{"file":"owner.jar"}]}
                """)), ("owner.jar", owner))
            : owner;
        using var stream = new MemoryStream(bytes);
        var entry = Entry(JarParser.Default.Parse(stream, "root.jar"));
        var label = "[Problems: InvalidArchive (entry: broken,\"quoted\".jar)]";
        var ownerPath = descendant ? "root.jar!/owner.jar" : "root.jar";
        var brokenSummary = ownerPath + "!/" + brokenPath + " - " + label + " [Fabric]";
        var summary = descendant
            ? ownerPath + " - Owner (owner) 1 [Fabric]" + Environment.NewLine + brokenSummary
            : brokenSummary;

        Assert.AreEqual(descendant
            ? "root.jar - Root Mod (root) 1.0" + Environment.NewLine
                + "  - " + ownerPath + " - Owner (owner) 1 [Fabric]" + Environment.NewLine
                + "    - " + brokenSummary + Environment.NewLine
            : "root.jar - Owner (owner) 1" + Environment.NewLine + "  - " + brokenSummary + Environment.NewLine,
            LocalCompReportFormatter.FormatTxt([entry]));
        StringAssert.EndsWith(LocalCompReportFormatter.FormatCsv([entry]),
            ",\"" + summary.Replace("\"", "\"\"") + "\"" + Environment.NewLine);
    }

    [TestMethod]
    public void RootLimitProblemWithoutModLabelAppearsInTxtAndCsvSummary()
    {
        var bytes = Zip(("fabric.mod.json", Encoding.UTF8.GetBytes("""
            {"schemaVersion":1,"id":"root","version":"1"}
            """)));
        using var stream = new MemoryStream(bytes);
        var parser = new JarParser(JarParserOptions.Default with { MaxMetadataSize = 1 });
        var entry = Entry(parser.Parse(stream, "root.jar"));
        const string summary = "root.jar - [Problems: LimitExceeded (entry: fabric.mod.json)]";

        Assert.AreEqual(summary + Environment.NewLine, LocalCompReportFormatter.FormatTxt([entry]));
        StringAssert.EndsWith(LocalCompReportFormatter.FormatCsv([entry]), "," + summary + Environment.NewLine);
    }

    private static LocalCompReportEntry Entry(JarNode? tree)
        => new("root.jar", "Root Mod", "1.0", "2026-12-13 12:34:56", "root", "project", 123, "/mods/root.jar", tree);

    private static JarNode CreateTree()
    {
        var library = Zip(("META-INF/MANIFEST.MF", Encoding.UTF8.GetBytes("Manifest-Version: 1.0\r\n")));
        var multi = Zip(
            ("META-INF/mods.toml", Encoding.UTF8.GetBytes("""
                modLoader="javafml"
                loaderVersion="[47,)"
                license="MIT"
                [[mods]]
                modId="first"
                version="2.0"
                displayName="First Mod"
                [[mods]]
                modId="second"
                version="3.0"
                displayName="Second Mod"
                """)),
            ("META-INF/jarjar/metadata.json", Encoding.UTF8.GetBytes("""
                {"jars":[{"identifier":{"group":"com.example","artifact":"library"},
                "version":{"range":"[4,)","artifactVersion":"4.0"},"path":"META-INF/jarjar/library.jar"}]}
                """)),
            ("META-INF/jarjar/library.jar", library));
        var bytes = Zip(
            ("fabric.mod.json", Encoding.UTF8.GetBytes("""
                {"schemaVersion":1,"id":"root","name":"Root Mod","version":"1.0",
                "jars":[{"file":"META-INF/jars/multi.jar"}]}
                """)),
            ("META-INF/jars/multi.jar", multi));
        using var stream = new MemoryStream(bytes);
        return JarParser.Default.Parse(stream, "root.jar");
    }

    private static byte[] Zip(params (string Path, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (path, content) in entries)
            {
                using var target = archive.CreateEntry(path).Open();
                target.Write(content);
            }
        return stream.ToArray();
    }
}
