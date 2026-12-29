using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.Utils.Exts;
using PCL.Core.Utils.Hash;

namespace PCL.Test.Hash;

[TestClass]
public class MurmurHash2Test
{
    [TestMethod]
    public void Test()
    {
        const string input =
            "aklerfdhvkore;fhjbgoiwrfgbuio34htgb889rguiyufgvueirefvrvu9vhgg9wygf94u8fgw249fyhuwygf293ghf8h";
        const uint output = 2672531333;
        var buf = Encoding.UTF8.GetBytes(input);
        var result = MurmurHash2Provider.Instance.ComputeHash(buf);
        Assert.AreEqual(output, BitConverter.ToUInt32(result));

        var hex = result.ToHexString().HexToBytes();
        Assert.AreEqual(output, BitConverter.ToUInt32(hex));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(15)]
    [DataRow(16)]
    [DataRow(17)]
    [DataRow(4096)]
    public async Task FingerprintSkipsOnlySupportedWhitespaceFromCurrentPosition(int length)
    {
        var provider = MurmurHash2Provider.Instance;
        var expected = provider.ComputeHash(new string('a', length) + "\v\f");
        var data = Encoding.UTF8.GetBytes("prefix \r" + new string('a', length) + "\n\t\v\f ");
        var original = data.AsSpan().ToArray();
        CollectionAssert.AreEqual(expected, provider.ComputeHash(data.AsSpan(6)));
        using var memory = new MemoryStream(data)
        {
            Position = 6
        };
        CollectionAssert.AreEqual(expected, await provider.ComputeHashAsync(memory));
        CollectionAssert.AreEqual(original, data);

        var path = Path.GetTempFileName();
        await using var file = new FileStream(
            path,
            FileMode.Truncate,
            FileAccess.ReadWrite,
            FileShare.None,
            4096,
            FileOptions.DeleteOnClose);
        await file.WriteAsync(data);
        file.Position = 6;
        CollectionAssert.AreEqual(expected, await provider.ComputeHashAsync(file));
        Assert.AreEqual(file.Length, file.Position);
        CollectionAssert.AreEqual(provider.ComputeHash(""), await provider.ComputeHashAsync(file));
    }
}