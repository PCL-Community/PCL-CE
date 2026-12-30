using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>
/// A minimal zip reader built for lookups: it loads only the central directory, finds
/// entries by scanning it without allocating, and decompresses only the entries asked for.
/// Supports ZIP64, archive comments and prepended data; entries may be stored or deflated.
/// </summary>
internal sealed class ZipJarArchive : IJarArchive
{
    private const uint LocalHeaderSignature = 0x04034b50;
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint Zip64LocatorSignature = 0x07064b50;
    private const uint Zip64EndSignature = 0x06064b50;
    private const int LocalHeaderSize = 30;
    private const int CentralHeaderSize = 46;
    private const int EndSize = 22;
    private const int Zip64LocatorSize = 20;
    private const int Zip64EndSize = 56;
    private const int FastTailSize = 4096;

    private const int
        MaxTailSize = EndSize + ushort.MaxValue; // End record plus the longest possible comment.

    private const ushort Stored = 0;
    private const ushort Deflated = 8;
    private const ushort EncryptedFlag = 1;
    private readonly long _baseOffset;
    private readonly ReadOnlyMemory<byte> _directory;
    private readonly IMemoryOwner<byte>? _directoryOwner;

    private readonly IByteSource _source;

    private ZipJarArchive(
        IByteSource source,
        IMemoryOwner<byte>? directoryOwner,
        ReadOnlyMemory<byte> directory,
        long baseOffset)
    {
        _source = source;
        _directoryOwner = directoryOwner;
        _directory = directory;
        _baseOffset = baseOffset;
    }

    public long Length => _source.Length;

    public bool TryGetEntry(string path, out ArchiveEntry entry)
    {
        var maxLength = Encoding.UTF8.GetMaxByteCount(path.Length);
        var name = maxLength <= 1024 ? stackalloc byte[maxLength] : new byte[maxLength];
        name = name[..Encoding.UTF8.GetBytes(path, name)];

        var directory = _directory.Span;
        for (int position = 0, next; position < directory.Length; position = next)
            if (_ReadRecordName(directory, position, out next).SequenceEqual(name))
            {
                entry = _ReadRecord(directory[position..]);
                return true;
            }

        entry = default;
        return false;
    }

    public void FindNamedEntries(ReadOnlySpan<byte[]> utf8Names, Span<ArchiveEntry?> results)
    {
        results.Clear();
        if (utf8Names.IsEmpty) return;

        if (utf8Names.Length > 16)
        {
            _FindManyEntries(utf8Names, results);
            return;
        }

        var minLen = int.MaxValue;
        var maxLen = 0;
        ulong lengths = 0;
        ulong endings = 0;
        var remaining = 0;
        for (var i = 0; i < utf8Names.Length; i++)
        {
            var len = utf8Names[i].Length;
            if (len == 0) continue;

            remaining++;
            lengths |= 1UL << len;
            endings |= 1UL << utf8Names[i][^1];
            if (len < minLen) minLen = len;

            if (len > maxLen) maxLen = len;
        }

        if (remaining == 0) return;

        var directory = _directory.Span;
        for (int position = 0, next; position < directory.Length; position = next)
        {
            var name = _ReadRecordName(directory, position, out next);
            if (name.Length < minLen
                || name.Length > maxLen
                || (lengths & (1UL << name.Length)) == 0
                || (endings & (1UL << name[^1])) == 0)
                continue;

            for (var i = 0; i < utf8Names.Length; i++)
            {
                if (results[i].HasValue || utf8Names[i].Length != name.Length) continue;

                if (name.SequenceEqual(utf8Names[i]))
                {
                    results[i] = _ReadRecord(directory[position..]);
                    if (--remaining == 0) return;
                }
            }
        }
    }

    public IReadOnlyList<string> FindEntries(string extension)
    {
        Span<byte> suffix = stackalloc byte[extension.Length];
        Encoding.ASCII.GetBytes(extension, suffix);

        List<string>? paths = null;
        var directory = _directory.Span;
        for (int position = 0, next; position < directory.Length; position = next)
        {
            var name = _ReadRecordName(directory, position, out next);
            if (name.Length > suffix.Length
                && Ascii.EqualsIgnoreCase(name[^suffix.Length..], suffix))
                (paths ??= []).Add(Encoding.UTF8.GetString(name));
        }

        return paths ?? (IReadOnlyList<string>)[];
    }

    public IMemoryOwner<byte> ReadEntry(in ArchiveEntry entry)
    {
        if ((ulong)entry.UncompressedSize > (ulong)Array.MaxLength)
            throw _Corrupt("Entry is too large to be read into memory.");

        var buffer = new RentedBuffer((int)entry.UncompressedSize);
        try
        {
            _Extract(entry, buffer.Memory.Span);
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    public IJarArchive OpenNested(in ArchiveEntry entry)
    {
        if (entry.Method == Stored)
        {
            // Zero-copy: the nested archive reads straight from this one.
            var offset = _GetDataOffset(entry);
            if (_source is MemoryByteSource memory)
                return Open(
                    new MemoryByteSource(
                        memory.Memory.Slice((int)offset, (int)entry.UncompressedSize)));

            return Open(new SliceByteSource(_source, offset, entry.UncompressedSize));
        }

        var content = ReadEntry(entry);
        return Open(new MemoryByteSource(content.Memory, content));
    }

    public void Dispose()
    {
        _directoryOwner?.Dispose();
        _source.Dispose();
    }

    /// <summary>
    /// Opens an archive and takes ownership of <paramref name="source" />, even when
    /// opening fails.
    /// </summary>
    public static ZipJarArchive Open(IByteSource source)
    {
        try
        {
            return _ReadCentralDirectory(source);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    private void _FindManyEntries(ReadOnlySpan<byte[]> names, Span<ArchiveEntry?> results)
    {
        var count = names.Length;
        var buffer = ArrayPool<int>.Shared.Rent(checked(count * 2));
        try
        {
            var heads = buffer.AsSpan(0, count);
            var links = buffer.AsSpan(count, count);
            heads.Fill(-1);
            var remaining = 0;
            ulong endings = 0;
            for (var i = 0; i < count; i++)
            {
                var name = names[i];
                if (name.Length == 0) continue;

                remaining++;
                endings |= 1UL << name[^1];
                ref var head = ref heads[Bucket(name, count)];
                links[i] = head;
                head = i;
            }

            var directory = _directory.Span;
            for (int position = 0, next;
                 position < directory.Length && remaining > 0;
                 position = next)
            {
                var name = _ReadRecordName(directory, position, out next);
                if (name.IsEmpty || (endings & (1UL << name[^1])) == 0) continue;

                for (var i = heads[Bucket(name, count)]; i >= 0; i = links[i])
                    if (!results[i].HasValue && name.SequenceEqual(names[i]))
                    {
                        results[i] = _ReadRecord(directory[position..]);
                        remaining--;
                    }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(buffer);
        }

        static int Bucket(ReadOnlySpan<byte> name, int count)
        {
            var hash = new HashCode();
            hash.AddBytes(name);
            return (int)((uint)hash.ToHashCode() % (uint)count);
        }
    }

    private static ZipJarArchive _ReadCentralDirectory(IByteSource source)
    {
        var tailSize = (int)Math.Min(source.Length, FastTailSize);
        var tailStart = source.Length - tailSize;
        RentedBuffer? owner = null;
        try
        {
            var tail = ReadRange(tailStart, tailSize);
            var span = tail.Span;
            if (!_TryFindEndRecord(span, out var end))
            {
                if (tailSize >= source.Length || tailSize >= MaxTailSize)
                    throw _Corrupt("End of central directory not found: not a zip archive.");

                tailSize = (int)Math.Min(source.Length, MaxTailSize);
                tailStart = source.Length - tailSize;
                tail = ReadRange(tailStart, tailSize);
                span = tail.Span;
                if (!_TryFindEndRecord(span, out end))
                    throw _Corrupt("End of central directory not found: not a zip archive.");
            }

            var endPosition = tailStart + end;
            long directorySize = _ReadUInt32(span, end + 12);
            long directoryOffset = _ReadUInt32(span, end + 16);
            var directoryEnd = endPosition;

            var needsZip64 = directorySize == uint.MaxValue
                || directoryOffset == uint.MaxValue
                || _ReadUInt16(span, end + 10) == ushort.MaxValue;
            if (needsZip64
                && end >= Zip64LocatorSize
                && _ReadUInt32(span, end - Zip64LocatorSize) == Zip64LocatorSignature)
            {
                directoryEnd = (long)_ReadUInt64(span, end - Zip64LocatorSize + 8);
                if (directoryEnd < 0 || directoryEnd > endPosition - Zip64EndSize)
                    throw _Corrupt("Invalid ZIP64 end of central directory locator.");

                Span<byte> record = stackalloc byte[Zip64EndSize];
                source.ReadExactly(directoryEnd, record);
                if (_ReadUInt32(record, 0) != Zip64EndSignature)
                    throw _Corrupt("Invalid ZIP64 end of central directory record.");

                directorySize = (long)_ReadUInt64(record, 40);
                directoryOffset = (long)_ReadUInt64(record, 48);
            }

            // Bytes prepended to the archive (such as a launcher stub) shift every recorded offset.
            var baseOffset = directoryEnd - directorySize - directoryOffset;
            if (directorySize < 0
                || directoryOffset < 0
                || baseOffset < 0
                || directorySize > Array.MaxLength)
                throw _Corrupt("Invalid central directory location.");

            var directoryStart = baseOffset + directoryOffset;
            ReadOnlyMemory<byte> directory;
            if (directoryStart >= tailStart)
            {
                // Small archives: the tail read already holds the whole directory.
                directory = tail.Slice((int)(directoryStart - tailStart), (int)directorySize);
                if (tailStart == 0 && owner is not null)
                {
                    source.Dispose();
                    source = new MemoryByteSource(tail);
                }
            }
            else
            {
                directory = ReadRange(directoryStart, (int)directorySize);
            }

            return new ZipJarArchive(source, owner, directory, baseOffset);
        }
        catch
        {
            owner?.Dispose();
            throw;
        }

        ReadOnlyMemory<byte> ReadRange(long offset, int length)
        {
            if (source is MemoryByteSource bytes) return bytes.Memory.Slice((int)offset, length);

            owner?.Dispose();
            owner = new RentedBuffer(length);
            source.ReadExactly(offset, owner.Memory.Span);
            return owner.Memory;
        }
    }

    private static bool _TryFindEndRecord(ReadOnlySpan<byte> tail, out int endOffset)
    {
        ReadOnlySpan<byte> signature = [0x50, 0x4b, 0x05, 0x06];
        var searchEnd = tail.Length - EndSize + signature.Length;
        while (searchEnd >= signature.Length)
        {
            var index = tail[..searchEnd].LastIndexOf(signature);
            if (index < 0) break;

            if (index + EndSize + _ReadUInt16(tail, index + 20) <= tail.Length)
            {
                endOffset = index;
                return true;
            }

            searchEnd = index + signature.Length - 1;
        }

        endOffset = -1;
        return false;
    }

    /// <summary>
    /// Validates the central directory record at <paramref name="position" /> and returns
    /// its name.
    /// </summary>
    private static ReadOnlySpan<byte> _ReadRecordName(
        ReadOnlySpan<byte> directory,
        int position,
        out int next)
    {
        if (directory.Length - position < CentralHeaderSize
            || _ReadUInt32(directory, position) != CentralHeaderSignature)
            throw _Corrupt("Invalid central directory record.");

        var nameLength = _ReadUInt16(directory, position + 28);
        next = position
            + CentralHeaderSize
            + nameLength
            + _ReadUInt16(directory, position + 30)
            + _ReadUInt16(directory, position + 32);
        return next > directory.Length
            ? throw _Corrupt("Central directory record exceeds the directory.")
            : directory.Slice(position + CentralHeaderSize, nameLength);
    }

    private static ArchiveEntry _ReadRecord(ReadOnlySpan<byte> record)
    {
        long compressed = _ReadUInt32(record, 20);
        long uncompressed = _ReadUInt32(record, 24);
        long offset = _ReadUInt32(record, 42);
        if (compressed == uint.MaxValue || uncompressed == uint.MaxValue || offset == uint.MaxValue)
        {
            var extra = record.Slice(
                CentralHeaderSize + _ReadUInt16(record, 28),
                _ReadUInt16(record, 30));
            _ReadZip64Extra(extra, ref uncompressed, ref compressed, ref offset);
        }

        return new ArchiveEntry(
            offset,
            compressed,
            uncompressed,
            _ReadUInt16(record, 10),
            _ReadUInt16(record, 8),
            _ReadUInt32(record, 16));
    }

    private static void _ReadZip64Extra(
        ReadOnlySpan<byte> extra,
        ref long uncompressed,
        ref long compressed,
        ref long offset)
    {
        while (extra.Length >= 4)
        {
            var size = Math.Min(_ReadUInt16(extra, 2), extra.Length - 4);
            if (_ReadUInt16(extra, 0) == 0x0001)
            {
                // Only the fields saturated in the fixed header are present, in this order.
                var data = extra.Slice(4, size);
                Take(ref data, ref uncompressed);
                Take(ref data, ref compressed);
                Take(ref data, ref offset);
                return;
            }

            extra = extra[(4 + size)..];
        }

        return;

        static void Take(ref ReadOnlySpan<byte> data, ref long field)
        {
            if (field == uint.MaxValue && data.Length >= 8)
            {
                field = (long)_ReadUInt64(data, 0);
                data = data[8..];
            }
        }
    }

    private void _Extract(in ArchiveEntry entry, Span<byte> destination)
    {
        var offset = _GetDataOffset(entry);
        if (entry.Method == Stored)
        {
            _source.ReadExactly(offset, destination);
            return;
        }

        var data = new SliceByteSource(_source, offset, entry.CompressedSize);
        using var inflater = new DeflateStream(
            new ByteSourceStream(data),
            CompressionMode.Decompress);
        try
        {
            inflater.ReadExactly(destination);
        }
        catch (EndOfStreamException e)
        {
            throw _Corrupt("Compressed entry data is truncated.", e);
        }
    }

    /// <summary>Validates an entry and returns where its data starts.</summary>
    private long _GetDataOffset(in ArchiveEntry entry)
    {
        if ((entry.Flags & EncryptedFlag) != 0)
            throw _Corrupt("Encrypted entries are not supported.");

        if (entry.Method is not (Stored or Deflated))
            throw _Corrupt($"Unsupported compression method {entry.Method}.");

        if (entry.CompressedSize < 0
            || entry.UncompressedSize < 0
            || (entry.Method == Stored && entry.CompressedSize != entry.UncompressedSize))
            throw _Corrupt("Invalid entry sizes.");

        var position = _baseOffset + entry.LocalHeaderOffset;
        if (entry.LocalHeaderOffset < 0
            || position < 0
            || position > _source.Length - LocalHeaderSize)
            throw _Corrupt("Local file header is outside the archive.");

        scoped ReadOnlySpan<byte> header;
        if (_source is MemoryByteSource bytes)
        {
            header = bytes.Memory.Span.Slice((int)position, LocalHeaderSize);
        }
        else
        {
            Span<byte> buffer = stackalloc byte[LocalHeaderSize];
            _source.ReadExactly(position, buffer);
            header = buffer;
        }

        if (_ReadUInt32(header, 0) != LocalHeaderSignature)
            throw _Corrupt("Invalid local file header.");

        var dataOffset =
            position + LocalHeaderSize + _ReadUInt16(header, 26) + _ReadUInt16(header, 28);
        return entry.CompressedSize > _source.Length - dataOffset
            ? throw _Corrupt("Entry data exceeds the archive.")
            : dataOffset;
    }

    private static InvalidDataException _Corrupt(string message, Exception? inner = null)
    {
        return new InvalidDataException(message, inner);
    }

    private static ushort _ReadUInt16(ReadOnlySpan<byte> span, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(span[offset..]);
    }

    private static uint _ReadUInt32(ReadOnlySpan<byte> span, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(span[offset..]);
    }

    private static ulong _ReadUInt64(ReadOnlySpan<byte> span, int offset)
    {
        return BinaryPrimitives.ReadUInt64LittleEndian(span[offset..]);
    }
}