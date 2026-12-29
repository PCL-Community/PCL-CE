using System;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>A zero-copy window of another source, which it does not own.</summary>
internal readonly struct SliceByteSource(
    IByteSource inner,
    long start,
    long length) : IByteSource
{
    public long Length => length;

    public int Read(long offset, Span<byte> destination)
    {
        var remaining = length - offset;
        if (remaining <= 0)
        {
            return 0;
        }

        if (destination.Length > remaining)
        {
            destination = destination[..(int)remaining];
        }

        return inner.Read(start + offset, destination);
    }

    public void Dispose()
    {
    }
}
