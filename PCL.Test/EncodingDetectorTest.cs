using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PCL.Core.IO;
using PCL.Core.Utils.Codecs;

namespace PCL.Test;

[TestClass]
public class EncodingDetectorTest
{
    public TestContext TestContext { get; set; }

    [ClassInitialize]
    public static void Initialize(TestContext context)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [TestMethod]
    public void TestEncoding()
    {
        var utf8 = "Hi, There!"u8.ToArray();
        Assert.AreEqual(EncodingDetector.DetectEncoding(utf8), Encoding.UTF8);
        utf8 = [.. "棍斤拷烫烫烫"u8];
        Assert.AreEqual(EncodingDetector.DetectEncoding(utf8), Encoding.UTF8);
        var gb = Encoding.GetEncoding("gb2312").GetBytes("你好世界");
        Assert.AreEqual(EncodingDetector.DetectEncoding(gb), Encoding.GetEncoding("GB18030"));
        // var gbnew = Encoding.GetEncoding("GB18030").GetBytes("你好世界");
        // Assert.AreEqual(EncodingDetector.DetectEncoding(gbnew), Encoding.GetEncoding("GB18030"));
        byte[] nonEncode = [0xfe, 0x5f, 0xa1];
        Assert.AreEqual(
            Encoding.GetEncoding("GB18030"),
            EncodingDetector.DetectEncoding(nonEncode));
    }

    [TestMethod]
    public void TestGbkAfterAsciiHead()
    {
        var gb = Encoding.GetEncoding("GB18030").GetBytes(new string('a', 10000) + "你好世界");
        Assert.AreEqual(Encoding.GetEncoding("GB18030"), EncodingDetector.DetectEncoding(gb));
    }

    [TestMethod]
    public void TestUtf8AcrossReadBoundary()
    {
        for (var shift = 0; shift < 3; shift++)
        {
            var utf8 = Encoding.UTF8.GetBytes(new string('a', shift) + new string('中', 5000));
            Assert.AreEqual(Encoding.UTF8, EncodingDetector.DetectEncoding(utf8));
        }
    }

    [TestMethod]
    public void StreamDetectionUsesRequestedStartAndRestoresPosition()
    {
        using var stream = new MemoryStream(
            [0xff, 0xfe, .. Encoding.UTF8.GetBytes(new string('a', 1023) + "中文")]);
        stream.Position = 2;
        Assert.AreEqual(Encoding.UTF8, EncodingDetector.DetectEncoding(stream));
        Assert.AreEqual(2L, stream.Position);
        Assert.AreEqual(Encoding.Unicode, EncodingDetector.DetectEncoding(stream, true));
        Assert.AreEqual(2L, stream.Position);
    }

    [TestMethod]
    public void IncompleteUtf8AtEndDoesNotMaskAnEarlierInvalidSequence()
    {
        byte[] bytes = [0xc0, 0xaf, 0xf0, 0x9f, 0x98];
        Assert.AreEqual(Encoding.GetEncoding("GB18030"), EncodingDetector.DetectEncoding(bytes));
        Assert.AreEqual(Encoding.UTF8, EncodingDetector.DetectEncoding(bytes[2..]));
    }

    [TestMethod]
    public void TestTruncatedUtf8Tail()
    {
        var utf8 = "日志中文"u8.ToArray();
        Assert.AreEqual(Encoding.UTF8, EncodingDetector.DetectEncoding(utf8[..^1]));
    }

    [TestMethod]
    public void TestBomWithContent()
    {
        byte[] utf8WithBadByte = [0xef, 0xbb, 0xbf, .. "中文"u8.ToArray(), 0xff];
        Assert.AreEqual(Encoding.UTF8, EncodingDetector.DetectEncoding(utf8WithBadByte));
        byte[] utf16Le = [0xff, 0xfe, .. Encoding.Unicode.GetBytes("中文")];
        Assert.AreEqual(Encoding.Unicode, EncodingDetector.DetectEncoding(utf16Le));
        byte[] utf16Be = [0xfe, 0xff, .. Encoding.BigEndianUnicode.GetBytes("中文")];
        Assert.AreEqual(Encoding.BigEndianUnicode, EncodingDetector.DetectEncoding(utf16Be));
        byte[] utf32Le = [0xff, 0xfe, 0x00, 0x00, .. Encoding.UTF32.GetBytes("中文")];
        Assert.AreEqual(Encoding.UTF32, EncodingDetector.DetectEncoding(utf32Le));
    }

    [TestMethod]
    public async Task TestReadStreamWithTruncatedUtf8Tail()
    {
        var utf8 = "abc中文"u8.ToArray();
        var text = await Files.ReadAllTextOrEmptyAsync(
            new MemoryStream(utf8[..^1]),
            cancelToken: TestContext.CancellationToken);
        Assert.AreEqual("abc中\uFFFD", text);
    }
}