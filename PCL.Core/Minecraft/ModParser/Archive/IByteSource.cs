using System;
using System.IO;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>A read-only, random-access sequence of bytes: a file, a buffer, or a window of another source.</summary>
internal interface IByteSource : IDisposable
{
    /// <summary>The number of bytes in the source.</summary>
    long Length { get; }

    /// <summary>Reads up to <c>destination.Length</c> bytes starting at <paramref name="offset"/>.</summary>
    /// <returns>The number of bytes read; 0 at or beyond the end.</returns>
    int Read(long offset, Span<byte> destination);
}

internal static class ByteSourceExtensions
{
    /// <summary>Fills <paramref name="destination"/> from <paramref name="offset"/>.</summary>
    /// <exception cref="InvalidDataException">The source ends first.</exception>
    public static void ReadExactly(this IByteSource source, long offset, Span<byte> destination)
    {
        while (!destination.IsEmpty)
        {
            var read = source.Read(offset, destination);
            if (read <= 0)
            {
                throw new InvalidDataException("Unexpected end of archive data.");
            }

            offset += read;
            destination = destination[read..];
        }
    }
}
