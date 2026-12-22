using System;
using System.Buffers;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>An exact-length buffer rented from <see cref="ArrayPool{T}.Shared"/> and returned on dispose.</summary>
internal sealed class RentedBuffer(int length) : IMemoryOwner<byte>
{
    private byte[]? _array = length == 0 ? [] : ArrayPool<byte>.Shared.Rent(length);

    public Memory<byte> Memory => (_array ?? throw new ObjectDisposedException(nameof(RentedBuffer))).AsMemory(0, length);

    public void Dispose()
    {
        if (_array is { Length: > 0 } array)
        {
            ArrayPool<byte>.Shared.Return(array);
        }

        _array = null;
    }
}
