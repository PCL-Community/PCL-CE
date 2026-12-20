using System;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PCL.Core.Test.Instance;

[TestClass]
public sealed class LocalArchiveIconExtractorTest
{
    [TestMethod]
    public void ReplacingArchiveInvalidatesSameLengthIcon()
    {
        var directory = Path.Combine(Path.GetTempPath(), "pcl-icon-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "pack.zip");
        string? first = null;
        string? second = null;
        try
        {
            var stamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            WriteIcon([1, 2, 3, 4], stamp);
            var length = new FileInfo(path).Length;
            first = LocalArchiveIconExtractor.TryExtractIcon(path, false);
            Assert.IsNotNull(first);
            Assert.AreEqual(first, LocalArchiveIconExtractor.TryExtractIcon(path, false));
            WriteIcon([4, 3, 2, 1], stamp.AddMinutes(1));
            Assert.AreEqual(length, new FileInfo(path).Length);
            second = LocalArchiveIconExtractor.TryExtractIcon(path, false);
            Assert.IsNotNull(second);
            Assert.AreNotEqual(first, second);
            CollectionAssert.AreEqual(new byte[] { 4, 3, 2, 1 }, File.ReadAllBytes(second));
        }
        finally
        {
            if (first is not null) File.Delete(first);
            if (second is not null) File.Delete(second);
            Directory.Delete(directory, true);
        }

        void WriteIcon(byte[] bytes, DateTime stamp)
        {
            using (var stream = File.Create(path))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            using (var output = archive.CreateEntry("pack.png", CompressionLevel.NoCompression).Open())
                output.Write(bytes);
            File.SetLastWriteTimeUtc(path, stamp);
        }
    }
}
