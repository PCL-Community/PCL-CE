using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Utils.Hash;

public class MurmurHash2Provider : IHashProvider
{
    private static readonly SearchValues<byte> _Whitespace = SearchValues.Create("\t\n\r "u8);
    public static MurmurHash2Provider Instance { get; } = new();
    public int Length => 8;

    public byte[] ComputeHash(ReadOnlySpan<byte> data)
    {
        if (!data.ContainsAny(_Whitespace))
            return _ComputeHash(data);

        var buffer = ArrayPool<byte>.Shared.Rent(data.Length);
        try
        {
            return _FilterAndHash(data, buffer);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public byte[] ComputeHash(string input, Encoding? encoding = null)
    {
        encoding ??= Encoding.UTF8;
        return ComputeHash(encoding.GetBytes(input));
    }

    public byte[] ComputeHash(Stream input)
    {
        using var ms = new MemoryStream();
        input.CopyTo(ms);
        var data = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        return _FilterAndHash(data, data);
    }

    public async ValueTask<byte[]> ComputeHashAsync(
        Stream input,
        CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        cancellationToken.ThrowIfCancellationRequested();
        if (input is FileStream { CanSeek: true } file)
        {
            var remaining = file.Length - file.Position;
            if (remaining is >= 0 and < 16 * 1024 * 1024)
            {
                var buffer = ArrayPool<byte>.Shared.Rent((int)remaining + 1);
                try
                {
                    var count = await file
                        .ReadAtLeastAsync(
                            buffer,
                            buffer.Length,
                            false,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (count < buffer.Length)
                        return _FilterAndHash(buffer.AsSpan(0, count), buffer);
                    ms.Write(buffer);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        await input.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        var data = ms.GetBuffer().AsSpan(0, (int)ms.Length);
        return _FilterAndHash(data, data);
    }

    private static byte[] _FilterAndHash(ReadOnlySpan<byte> data, Span<byte> buffer)
    {
        var count = 0;
        foreach (var value in data)
            if (value is not (9 or 10 or 13 or 32))
                buffer[count++] = value;
        return _ComputeHash(buffer[..count]);
    }

    private static byte[] _ComputeHash(ReadOnlySpan<byte> data)
    {
        var h = (uint)(1 ^ data.Length);
        var i = 0;
        var loopTo = data.Length - 4;

        for (; i <= loopTo; i += 4)
        {
            var k = BinaryPrimitives.ReadUInt32LittleEndian(data[i..]);
            k *= 0x5BD1E995;
            k ^= k >> 24;
            k *= 0x5BD1E995;
            h *= 0x5BD1E995;
            h ^= k;
        }

        switch (data.Length - i)
        {
            case 3:
                h ^= data[i] | ((uint)data[i + 1] << 8);
                h ^= (uint)data[i + 2] << 16;
                h *= 0x5BD1E995;
                break;
            case 2:
                h ^= data[i] | ((uint)data[i + 1] << 8);
                h *= 0x5BD1E995;
                break;
            case 1:
                h ^= data[i];
                h *= 0x5BD1E995;
                break;
        }

        h ^= h >> 13;
        h *= 0x5BD1E995;
        h ^= h >> 15;

        return BitConverter.GetBytes(h);
    }
}