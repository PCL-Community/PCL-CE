using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO;

namespace PCL.Core.Test.IO;

[TestClass]
public sealed class FilesSyncTest
{
    private string _root = string.Empty;

    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(Path.GetTempPath(), $"pcl-files-sync-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, true);
    }

    [TestMethod]
    public void ReadAndWriteTextCreatesParentDirectory()
    {
        var path = Path.Combine(_root, "nested", "sample.txt");

        Files.WriteAllText(path, "hello", new UTF8Encoding(false));

        Assert.AreEqual("hello", Files.ReadAllTextOrEmpty(path));
        Assert.AreSequenceEqual([.. "hello"u8], Files.ReadAllBytesOrEmpty(path));
    }

    [TestMethod]
    public void ReadTextSkipsUtf8Bom()
    {
        var path = Path.Combine(_root, "bom.json");
        Files.WriteAllText(path, "{\"Key\":1}", new UTF8Encoding(true));

        var text = Files.ReadAllTextOrEmpty(path);

        Assert.AreEqual('{', text[0]);
        using var document = JsonDocument.Parse(text);
        Assert.AreEqual(1, document.RootElement.GetProperty("Key").GetInt32());
    }

    [TestMethod]
    public void ReadTextSkipsUtf8BomWhenEncodingHasNoBom()
    {
        var path = Path.Combine(_root, "bom-explicit.json");
        Files.WriteAllText(path, "{\"Key\":2}", new UTF8Encoding(true));

        var text = Files.ReadAllTextOrEmpty(path, new UTF8Encoding(false));

        Assert.AreEqual('{', text[0]);
        using var document = JsonDocument.Parse(text);
        Assert.AreEqual(2, document.RootElement.GetProperty("Key").GetInt32());
    }

    [TestMethod]
    public void ReadTextSkipsUtf16LeBom()
    {
        var path = Path.Combine(_root, "utf16.txt");
        byte[] bytes = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("hello")];
        Files.WriteAllBytes(path, bytes);

        Assert.AreEqual("hello", Files.ReadAllTextOrEmpty(path, new UnicodeEncoding(false, false)));
    }

    [TestMethod]
    public void ReadMissingFileReturnsEmptyValues()
    {
        var path = Path.Combine(_root, "missing.txt");

        Assert.AreEqual("", Files.ReadAllTextOrEmpty(path));
        Assert.IsEmpty(Files.ReadAllBytesOrEmpty(path));
    }

    [TestMethod]
    public void FileHashUsesLowercaseHex()
    {
        var path = Path.Combine(_root, "hash.txt");
        Files.WriteAllBytes(path, [.. "abc"u8]);

        Assert.AreEqual(
            "900150983cd24fb0d6963f7d28e17f72",
            Files.GetFileMd5(path));
        Assert.AreEqual(
            "a9993e364706816aba3e25717850c26c9cd0d89d",
            Files.GetFileSha1(path));
    }


    [TestMethod]
    public void IniRoundTripAndRemoveKey()
    {
        var path = Path.Combine(_root, "config.ini");
        Ini.Write(path, "Version", "1.0");
        Ini.Write(path, "Name", "PCL");

        Assert.AreEqual("1.0", Ini.Read(path, "Version"));
        Assert.AreEqual("PCL", Ini.Read(path, "Name"));

        Ini.Write(path, "Version", null);
        Assert.AreEqual("default", Ini.Read(path, "Version", "default"));
    }

    [TestMethod]
    public void CopyFileCreatesTargetDirectory()
    {
        var source = Path.Combine(_root, "source.bin");
        var target = Path.Combine(_root, "nested", "target.bin");
        Files.WriteAllBytes(source, [1, 2, 3]);

        Files.CopyFile(source, target);

        Assert.AreSequenceEqual(
            new byte[]
            {
                1,
                2,
                3
            },
            File.ReadAllBytes(target));
    }

    [TestMethod]
    public void PathWithinDirectoryRejectsSiblingAndParent()
    {
        var baseDir = Path.Combine(_root, "base");

        Assert.IsTrue(Files.IsPathWithinDirectory(Path.Combine(baseDir, "a", "b.txt"), baseDir));
        Assert.IsFalse(Files.IsPathWithinDirectory(Path.Combine(_root, "base2", "b.txt"), baseDir));
        Assert.IsFalse(Files.IsPathWithinDirectory(Path.Combine(baseDir, "..", "b.txt"), baseDir));
    }

    [TestMethod]
    public void PathWithinDirectoryFollowsPlatformCaseRule()
    {
        var baseDir = Path.Combine(_root, "base");
        var child = Path.Combine(_root, "BASE", "b.txt");

        Assert.AreEqual(OperatingSystem.IsWindows(), Files.IsPathWithinDirectory(child, baseDir));
    }

    [TestMethod]
    [DataRow("../other/file.dll")]
    [DataRow(@"..\other\file.dll")]
    [DataRow("/tmp/file.dll")]
    [DataRow(@"C:\file.dll")]
    [DataRow("C:/file.dll")]
    public void ExtractionRejectsEscapingOrRootedPaths(string entry)
    {
        Assert.ThrowsExactly<InvalidDataException>(() => Files.GetExtractionPath(_root, entry));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ExtractionRejectsSymlinkToSibling()
    {
        var dest = Directory.CreateDirectory(Path.Combine(_root, "dest"));
        Directory.CreateSymbolicLink(Path.Combine(dest.FullName, "link"), _root);

        Assert.ThrowsExactly<InvalidDataException>(() =>
            Files.GetExtractionPath(dest.FullName, "link/file.so"));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow("")]
    [DataRow("nested")]
    public void ExtractionRejectsLinkedRootOrAncestorBeforeCreatingDirectories(string child)
    {
        var outside = Directory.CreateDirectory(Path.Combine(_root, "outside"));
        var link = Directory.CreateSymbolicLink(Path.Combine(_root, "link"), outside.FullName);
        var root = Path.Combine(link.FullName, child);
        Assert.ThrowsExactly<InvalidDataException>(() => Files.GetExtractionPath(root, "file"));
        Assert.Throws<IOException>(() =>
        {
            using var destination = new ExtractionDirectory(root);
        });
        Assert.IsEmpty(outside.GetFileSystemInfos());
    }

    [TestMethod]
    [OSCondition(ConditionMode.Include, OperatingSystems.Windows)]
    public void WindowsLocksRootUntilExtractionCompletes()
    {
        var path = Path.Combine(_root, "dest");
        var moved = Path.Combine(_root, "moved");
        using (new ExtractionDirectory(path))
        {
            Assert.Throws<IOException>(() => Directory.Move(path, moved));
        }

        Directory.Move(path, moved);
        Assert.IsTrue(Directory.Exists(moved));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ReadOnlyDirectoryReportsAccessDeniedForNativeFiles()
    {
        if (OperatingSystem.IsWindows()) return;
        if (Environment.IsPrivilegedProcess)
            Assert.Inconclusive("需要普通用户的 Unix 文件权限。");

        using var destination = new ExtractionDirectory(_root);
        var path = Path.Combine(_root, "library.so");
        File.WriteAllText(path, "keep");
        var mode = File.GetUnixFileMode(_root);
        try
        {
            File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => destination.CreateFile("new.so"));
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => destination.CreateFile("library.so"));
            Assert.ThrowsExactly<UnauthorizedAccessException>(() => destination.DeleteFile("library.so"));
            Assert.AreEqual("keep", File.ReadAllText(path));
        }
        finally
        {
            File.SetUnixFileMode(_root, mode);
        }
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void DeleteFileRemovesSymlinkWithoutTouchingTarget()
    {
        using var destination = new ExtractionDirectory(Path.Combine(_root, "dest"));
        var target = Path.Combine(_root, "library.so");
        File.WriteAllText(target, "keep");
        File.CreateSymbolicLink(Path.Combine(destination.FullName, "stale.so"), target);

        Assert.ThrowsExactly<InvalidDataException>(() => destination.CreateFile("stale.so"));
        destination.DeleteFile("stale.so");

        Assert.IsEmpty(Directory.GetFileSystemEntries(destination.FullName));
        Assert.AreEqual("keep", File.ReadAllText(target));
    }

    [TestMethod]
    [DataRow("../library.so")]
    [DataRow(@"..\library.so")]
    [DataRow("library.so\0suffix")]
    public void DeleteFileRejectsInvalidNames(string name)
    {
        using var destination = new ExtractionDirectory(_root);
        Assert.ThrowsExactly<InvalidDataException>(() => destination.DeleteFile(name));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ReplacingRootCannotRedirectWritesOrDeletes()
    {
        var root = Path.Combine(_root, "dest");
        var original = Path.Combine(_root, "original");
        using var destination = new ExtractionDirectory(root);
        Directory.Move(root, original);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "old"), "keep");

        using (var file = destination.CreateFile("nested/file"))
        {
            file.WriteByte(42);
        }

        destination.DeleteFile("old");

        Assert.AreEqual(42, File.ReadAllBytes(Path.Combine(original, "nested/file"))[0]);
        Assert.IsFalse(Directory.Exists(Path.Combine(root, "nested")));
        Assert.AreEqual("keep", File.ReadAllText(Path.Combine(root, "old")));
    }

    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public void ReplacingCheckedDirectoryWithSymlinkCannotRedirectExtraction()
    {
        using var destination = new ExtractionDirectory(Path.Combine(_root, "dest"));
        destination.CreateDirectory("nested");
        var path = destination.GetPath("nested/file");
        var parent = Path.GetDirectoryName(path)!;
        Directory.Delete(parent);
        Directory.CreateSymbolicLink(parent, _root);

        Assert.ThrowsExactly<InvalidDataException>(() => destination.CreateFile("nested/file"));
        Assert.IsFalse(File.Exists(Path.Combine(_root, "file")));
    }

    [TestMethod]
    public void ColonInEntryFollowsPlatformRules()
    {
        using var destination = new ExtractionDirectory(_root);
        const string entry = "logs/12:30.txt";
        if (OperatingSystem.IsWindows())
        {
            Assert.ThrowsExactly<InvalidDataException>(() => destination.CreateFile(entry));
            return;
        }

        using (var file = destination.CreateFile(entry))
        {
            file.WriteByte(42);
        }

        Assert.IsTrue(File.Exists(Path.Combine(_root, entry)));
    }

    [TestMethod]
    public async Task ZipExtractionReplacesFileAndPreservesEmptyDirectory()
    {
        var zip = Path.Combine(_root, "archive.zip");
        var root = Path.Combine(_root, "dest");
        await using (
            var archive = await ZipFile.OpenAsync(
                zip,
                ZipArchiveMode.Create,
                TestContext.CancellationToken))
        {
            archive.CreateEntry("empty/");
            await using var file = await archive
                .CreateEntry("nested/file")
                .OpenAsync(TestContext.CancellationToken);
            file.Write("new"u8);
        }

        var path = Path.Combine(root, "nested/file");
        Files.WriteAllText(path, "old contents");
        Files.ExtractFile(zip, root, Encoding.UTF8);
        Assert.AreEqual("new", await File.ReadAllTextAsync(path, TestContext.CancellationToken));
        Assert.IsTrue(Directory.Exists(Path.Combine(root, "empty")));
        await File.WriteAllTextAsync(path, "old contents", TestContext.CancellationToken);
        await Files.ExtractFileAsync(zip, root, cancellationToken: TestContext.CancellationToken);
        Assert.AreEqual("new", await File.ReadAllTextAsync(path, TestContext.CancellationToken));
    }

    [TestMethod]
    [DataRow(".tar")]
    [DataRow(".tar.gz")]
    [DataRow(".tgz")]
    public async Task TarExtractionReportsProgressBetweenFiles(string extension)
    {
        var tar = Path.Combine(_root, $"archive{extension}");
        var root = Path.Combine(_root, "dest");
        await using (var file = File.Create(tar))
        await using (var writer = new TarWriter(
                         extension == ".tar"
                             ? file
                             : new GZipStream(file, CompressionLevel.Fastest)))
        {
            foreach (var name in new[]
                     {
                         "first",
                         "nested/second"
                     })
            {
                using var data = new MemoryStream(Encoding.UTF8.GetBytes(name));
                await writer.WriteEntryAsync(
                    new PaxTarEntry(TarEntryType.RegularFile, name)
                    {
                        DataStream = data
                    },
                    TestContext.CancellationToken);
            }
        }

        var progress = new List<double>();
        var reportedBetweenFiles = false;
        await Files.ExtractFileAsync(
            tar,
            root,
            value =>
            {
                if (value is > 0 and < 1
                    && File.Exists(Path.Combine(root, "first"))
                    && !File.Exists(Path.Combine(root, "nested/second")))
                    reportedBetweenFiles = true;
                progress.Add(value);
            },
            TestContext.CancellationToken);
        Assert.IsTrue(reportedBetweenFiles);
        Assert.AreEqual(1d, progress[^1]);
        for (var i = 1; i < progress.Count; i++)
            Assert.IsTrue(progress[i] >= progress[i - 1] && progress[i - 1] < 1d);
        Assert.AreEqual(
            "first",
            await File.ReadAllTextAsync(
                Path.Combine(root, "first"),
                TestContext.CancellationToken));
        Assert.AreEqual(
            "nested/second",
            await File.ReadAllTextAsync(
                Path.Combine(root, "nested/second"),
                TestContext.CancellationToken));
    }

    [TestMethod]
    public void ExtractZipRejectsEntryOutsideDestination()
    {
        var zipPath = Path.Combine(_root, "evil.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            archive.CreateEntry("../dest2/evil.txt");
        }

        var dest = Path.Combine(_root, "dest");

        Assert.ThrowsExactly<InvalidDataException>(() => Files.ExtractFile(
            zipPath,
            dest,
            Encoding.UTF8));
        Assert.IsFalse(File.Exists(Path.Combine(_root, "dest2", "evil.txt")));
    }
}