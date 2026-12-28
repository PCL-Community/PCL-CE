using System;
using System.IO;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>Bytes held in memory, optionally owned (and released on dispose).</summary>
internal sealed class MemoryByteSource(ReadOnlyMemory<byte> memory, IDisposable? owner = null) : IByteSource
{
    public long Length => memory.Length;

    /// <summary>Buffers a non-seekable stream.</summary>
    public static MemoryByteSource CopyFrom(Stream stream)
    {
        var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return new MemoryByteSource(buffer.GetBuffer().AsMemory(0, (int)buffer.Length));
    }

    public int Read(long offset, Span<byte> destination)
    {
        if (offset >= memory.Length)
        {
            return 0;
        }

        var available = memory.Span[(int)offset..];
        var count = Math.Min(available.Length, destination.Length);
        available[..count].CopyTo(destination);
        return count;
    }

    public void Dispose() => owner?.Dispose();
}
