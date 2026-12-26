using System;
using System.Buffers;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>
/// An exact-length buffer rented from <see cref="ArrayPool{T}.Shared"/> up to <see cref="MaxPooledLength"/> and
/// returned on dispose. Larger buffers (such as multi-megabyte compressed nested jars) are allocated at exact size so
/// concurrent parses do not pin tens of megabytes in the global shared pool.
/// </summary>
internal sealed class RentedBuffer(int length) : IMemoryOwner<byte>
{
    private const int MaxPooledLength = 512 * 1024;

    private readonly bool _pooled = length is > 0 and <= MaxPooledLength;
    private byte[]? _array = length == 0
        ? []
        : length <= MaxPooledLength
            ? ArrayPool<byte>.Shared.Rent(length)
            : new byte[length];

    public Memory<byte> Memory => (_array ?? throw new ObjectDisposedException(nameof(RentedBuffer))).AsMemory(0, length);

    public void Dispose()
    {
        if (_pooled && _array is { Length: > 0 } array)
        {
            ArrayPool<byte>.Shared.Return(array);
        }

        _array = null;
    }
}
