using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Platform;

namespace PCL.Test.Platform;

[TestClass]
public sealed class PciIdsDatabaseTest
{
    [TestMethod]
    public void ParseKeepsFirstRequestedDevicePerVendorAcrossReads()
    {
        var database = new PciIdsDatabase();
        database.Add(" 0X10DE ", "0x1abc");
        database.Add("10de", "2000");
        database.Add("1002", "1ABC");
        var name = new string('X', 65536);
        using var reader = new StringReader(
            "10de  Vendor A\r\n"
            + "\t1ABC  Core [Model A]\r\n"
            + "\t1abc  Duplicate\n"
            + "\t1234  Unrequested\n"
            + $"\t2000\t{name}\n"
            + "1002  Vendor B\n"
            + "\t1abc  Model B");

        Assert.IsTrue(database.Parse(reader));
        Assert.IsTrue(database.TryGetDevice("10de", "1abc", out var codename, out var model));
        Assert.AreEqual("Core", codename);
        Assert.AreEqual("Model A", model);
        Assert.IsFalse(database.TryGetDevice("10de", "1234", out _, out _));
        Assert.IsTrue(database.TryGetDevice("10DE", "2000", out _, out model));
        Assert.AreEqual(name, model);
        Assert.IsTrue(database.TryGetDevice("0x1002", "0X1ABC", out codename, out model));
        Assert.IsNull(codename);
        Assert.AreEqual("Model B", model);
    }

    [TestMethod]
    public void ParseAcceptsValidDatabaseWithoutRequestedDevices()
    {
        var database = new PciIdsDatabase();
        database.Add("10de", "2000");
        using var reader = new StringReader("10de  Vendor\n\t1000  Other\n\t\t2000  Subsystem\n");

        Assert.IsTrue(database.Parse(reader));
        Assert.IsFalse(database.TryGetDevice("10de", "2000", out _, out _));
    }

    [TestMethod]
    public void ParseIgnoresMalformedDevicesAndStopsAtClasses()
    {
        var database = new PciIdsDatabase();
        database.Add("10de", "2000");
        using var reader = new StringReader(
            "# Header\n10de  Vendor\n\t123  Short\n\t2000  \nC 03  Display\n10de  Vendor\n\t2000  Ignored");

        Assert.IsFalse(database.Parse(reader));
        Assert.IsFalse(database.TryGetDevice("10de", "2000", out _, out _));
    }
}