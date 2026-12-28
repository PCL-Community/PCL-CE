using System;
using System.IO;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>A seekable caller-owned stream, which is not disposed.</summary>
internal sealed class StreamByteSource(Stream stream) : IByteSource
{
    public long Length { get; } = stream.Length;

    public int Read(long offset, Span<byte> destination)
    {
        stream.Position = offset;
        return stream.Read(destination);
    }

    public void Dispose()
    {
    }
}
