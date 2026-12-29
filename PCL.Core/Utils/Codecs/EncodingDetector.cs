using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Unicode;

namespace PCL.Core.Utils.Codecs;

public static class EncodingDetector
{
    /// <summary>检测流中的文本编码方式（支持 Seek 的流）</summary>
    /// <param name="stream">输入流，必须支持 Seek</param>
    /// <param name="readFromBegin">是否将流重置到起始点</param>
    /// <returns>检测到的编码，有BOM的时候返回BOM对应的编码，没有BOM但传入的内容是合法的UTF-8的时候，返回UTF-8，其余情况返回GB18030</returns>
    public static Encoding DetectEncoding(Stream stream, bool readFromBegin = false)
    {
        if (!stream.CanRead)
            throw new ArgumentException("流必须支持读操作");
        if (!stream.CanSeek)
            throw new ArgumentException("流必须支持 Seek 操作");

        var originalPosition = stream.Position;
        var start = readFromBegin ? 0 : originalPosition;
        try
        {
            stream.Position = start;
            Span<byte> sample = stackalloc byte[4];
            var length = stream.ReadAtLeast(sample, sample.Length, false);
            if (_DetectByBom(sample[..length]) is { } encoding)
                return encoding;

            stream.Position = start;
            return _IsValidUtf8(stream) ? Encoding.UTF8 : Encodings.GB18030;
        }
        finally
        {
            stream.Position = originalPosition;
        }
    }

    public static Encoding DetectEncoding(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return DetectEncoding(bytes.AsSpan());
    }

    internal static Encoding DetectEncoding(ReadOnlySpan<byte> bytes)
    {
        if (_DetectByBom(bytes) is { } encoding)
            return encoding;
        if (Utf8.IsValid(bytes))
            return Encoding.UTF8;

        var tail = bytes.Length - 1;
        while (tail > 0 && bytes.Length - tail < 4 && (bytes[tail] & 0xc0) == 0x80)
            tail--;
        return Rune.DecodeFromUtf8(bytes[tail..], out _, out _) == OperationStatus.NeedMoreData
            && Utf8.IsValid(bytes[..tail])
                ? Encoding.UTF8
                : Encodings.GB18030;
    }

    private static Encoding? _DetectByBom(ReadOnlySpan<byte> buffer)
    {
        return buffer switch
        {
            [0xef, 0xbb, 0xbf, ..] => Encoding.UTF8,
            [0xff, 0xfe, 0x00, 0x00, ..] => Encoding.UTF32,
            [0x00, 0x00, 0xfe, 0xff, ..] => Encoding.GetEncoding("utf-32BE"),
            [0xfe, 0xff, ..] => Encoding.BigEndianUnicode,
            [0xff, 0xfe, ..] => Encoding.Unicode,
            _ => null
        };
    }

    /// <summary>验证流内容是否为合法 UTF-8（严格解码，遇到非法字节则判定不是UTF-8）</summary>
    private static bool _IsValidUtf8(Stream stream)
    {
        const int sampleSize = 1024;
        Span<byte> buffer = stackalloc byte[sampleSize];
        Span<char> chars = stackalloc char[Encoding.UTF8.GetMaxCharCount(sampleSize)];
        var decoder = new UTF8Encoding(false, true).GetDecoder();

        try
        {
            int read;
            while ((read = stream.Read(buffer)) > 0)
                decoder.GetChars(buffer[..read], chars, false);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}