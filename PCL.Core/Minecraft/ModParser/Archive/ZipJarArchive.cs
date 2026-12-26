using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>
/// A minimal zip reader built for lookups: it loads only the central directory, finds entries by scanning it
/// without allocating, and decompresses only the entries asked for. Supports ZIP64, archive comments and
/// prepended data; entries may be stored or deflated.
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
    private const int MaxTailSize = EndSize + ushort.MaxValue; // End record plus the longest possible comment.
    private const ushort Stored = 0;
    private const ushort Deflated = 8;
    private const ushort EncryptedFlag = 1;

    private readonly IByteSource _source;
    private readonly IMemoryOwner<byte> _directoryOwner;
    private readonly ReadOnlyMemory<byte> _directory;
    private readonly long _baseOffset;

    private ZipJarArchive(IByteSource source, IMemoryOwner<byte> directoryOwner, ReadOnlyMemory<byte> directory, long baseOffset)
    {
        _source = source;
        _directoryOwner = directoryOwner;
        _directory = directory;
        _baseOffset = baseOffset;
    }

    public long Length => _source.Length;

    /// <summary>Opens an archive and takes ownership of <paramref name="source"/>, even when opening fails.</summary>
    public static ZipJarArchive Open(IByteSource source)
    {
        try
        {
            return ReadCentralDirectory(source);
        }
        catch
        {
            source.Dispose();
            throw;
        }
    }

    public bool TryGetEntry(string path, out ArchiveEntry entry)
    {
        var maxLength = Encoding.UTF8.GetMaxByteCount(path.Length);
        Span<byte> name = maxLength <= 1024 ? stackalloc byte[1024] : new byte[maxLength];
        name = name[..Encoding.UTF8.GetBytes(path, name)];

        var directory = _directory.Span;
        for (int position = 0, next; position < directory.Length; position = next)
        {
            if (ReadRecordName(directory, position, out next).SequenceEqual(name))
            {
                entry = ReadRecord(directory[position..]);
                return true;
            }
        }

        entry = default;
        return false;
    }

    public void FindNamedEntries(ReadOnlySpan<byte[]> utf8Names, Span<ArchiveEntry?> results)
    {
        results.Clear();
        if (utf8Names.IsEmpty)
        {
            return;
        }

        var minLen = int.MaxValue;
        var maxLen = 0;
        var remaining = 0;
        for (var i = 0; i < utf8Names.Length; i++)
        {
            var len = utf8Names[i].Length;
            if (len == 0)
            {
                continue;
            }

            remaining++;
            if (len < minLen)
            {
                minLen = len;
            }

            if (len > maxLen)
            {
                maxLen = len;
            }
        }

        if (remaining == 0)
        {
            return;
        }

        var directory = _directory.Span;
        for (int position = 0, next; position < directory.Length; position = next)
        {
            var name = ReadRecordName(directory, position, out next);
            if (name.Length < minLen || name.Length > maxLen)
            {
                continue;
            }

            for (var i = 0; i < utf8Names.Length; i++)
            {
                if (results[i].HasValue || utf8Names[i].Length != name.Length)
                {
                    continue;
                }

                if (name.SequenceEqual(utf8Names[i]))
                {
                    results[i] = ReadRecord(directory[position..]);
                    if (--remaining == 0)
                    {
                        return;
                    }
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
            var name = ReadRecordName(directory, position, out next);
            if (name.Length > suffix.Length && Ascii.EqualsIgnoreCase(name[^suffix.Length..], suffix))
            {
                (paths ??= []).Add(Encoding.UTF8.GetString(name));
            }
        }

        return paths ?? (IReadOnlyList<string>)[];
    }

    public IMemoryOwner<byte> ReadEntry(in ArchiveEntry entry)
    {
        if ((ulong)entry.UncompressedSize > (ulong)Array.MaxLength)
        {
            throw Corrupt("Entry is too large to be read into memory.");
        }

        var buffer = new RentedBuffer((int)entry.UncompressedSize);
        try
        {
            Extract(entry, buffer.Memory.Span);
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
            return Open(new SliceByteSource(_source, GetDataOffset(entry), entry.UncompressedSize));
        }

        var content = ReadEntry(entry);
        return Open(new MemoryByteSource(content.Memory, content));
    }

    public void Dispose()
    {
        _directoryOwner.Dispose();
        _source.Dispose();
    }

    private static ZipJarArchive ReadCentralDirectory(IByteSource source)
    {
        var tailSize = (int)Math.Min(source.Length, FastTailSize);
        var tailStart = source.Length - tailSize;
        var tail = new RentedBuffer(tailSize);
        var owner = tail;
        try
        {
            var span = tail.Memory.Span;
            source.ReadExactly(tailStart, span);

            if (!TryFindEndRecord(span, out var end))
            {
                if (tailSize >= source.Length || tailSize >= MaxTailSize)
                {
                    throw Corrupt("End of central directory not found: not a zip archive.");
                }

                tail.Dispose();
                tailSize = (int)Math.Min(source.Length, MaxTailSize);
                tailStart = source.Length - tailSize;
                tail = new RentedBuffer(tailSize);
                owner = tail;
                span = tail.Memory.Span;
                source.ReadExactly(tailStart, span);
                if (!TryFindEndRecord(span, out end))
                {
                    throw Corrupt("End of central directory not found: not a zip archive.");
                }
            }
            var endPosition = tailStart + end;
            long directorySize = ReadUInt32(span, end + 12);
            long directoryOffset = ReadUInt32(span, end + 16);
            var directoryEnd = endPosition;

            var needsZip64 = directorySize == uint.MaxValue || directoryOffset == uint.MaxValue || ReadUInt16(span, end + 10) == ushort.MaxValue;
            if (needsZip64 && end >= Zip64LocatorSize && ReadUInt32(span, end - Zip64LocatorSize) == Zip64LocatorSignature)
            {
                directoryEnd = (long)ReadUInt64(span, end - Zip64LocatorSize + 8);
                if (directoryEnd < 0 || directoryEnd > endPosition - Zip64EndSize)
                {
                    throw Corrupt("Invalid ZIP64 end of central directory locator.");
                }

                Span<byte> record = stackalloc byte[Zip64EndSize];
                source.ReadExactly(directoryEnd, record);
                if (ReadUInt32(record, 0) != Zip64EndSignature)
                {
                    throw Corrupt("Invalid ZIP64 end of central directory record.");
                }

                directorySize = (long)ReadUInt64(record, 40);
                directoryOffset = (long)ReadUInt64(record, 48);
            }

            // Bytes prepended to the archive (such as a launcher stub) shift every recorded offset.
            var baseOffset = directoryEnd - directorySize - directoryOffset;
            if (directorySize < 0 || directoryOffset < 0 || baseOffset < 0 || directorySize > Array.MaxLength)
            {
                throw Corrupt("Invalid central directory location.");
            }

            var directoryStart = baseOffset + directoryOffset;
            ReadOnlyMemory<byte> directory;
            if (directoryStart >= tailStart)
            {
                // Small archives: the tail read already holds the whole directory.
                directory = tail.Memory.Slice((int)(directoryStart - tailStart), (int)directorySize);
            }
            else
            {
                tail.Dispose();
                owner = new RentedBuffer((int)directorySize);
                source.ReadExactly(directoryStart, owner.Memory.Span);
                directory = owner.Memory;
            }

            return new ZipJarArchive(source, owner, directory, baseOffset);
        }
        catch
        {
            owner.Dispose();
            throw;
        }
    }

    private static bool TryFindEndRecord(ReadOnlySpan<byte> tail, out int endOffset)
    {
        ReadOnlySpan<byte> signature = [0x50, 0x4b, 0x05, 0x06];
        var searchEnd = tail.Length - EndSize + signature.Length;
        while (searchEnd >= signature.Length)
        {
            var index = tail[..searchEnd].LastIndexOf(signature);
            if (index < 0)
            {
                break;
            }

            if (index + EndSize + ReadUInt16(tail, index + 20) <= tail.Length)
            {
                endOffset = index;
                return true;
            }

            searchEnd = index + signature.Length - 1;
        }

        endOffset = -1;
        return false;
    }

    /// <summary>Validates the central directory record at <paramref name="position"/> and returns its name.</summary>
    private static ReadOnlySpan<byte> ReadRecordName(ReadOnlySpan<byte> directory, int position, out int next)
    {
        if (directory.Length - position < CentralHeaderSize || ReadUInt32(directory, position) != CentralHeaderSignature)
        {
            throw Corrupt("Invalid central directory record.");
        }

        var nameLength = ReadUInt16(directory, position + 28);
        next = position + CentralHeaderSize + nameLength + ReadUInt16(directory, position + 30) + ReadUInt16(directory, position + 32);
        if (next > directory.Length)
        {
            throw Corrupt("Central directory record exceeds the directory.");
        }

        return directory.Slice(position + CentralHeaderSize, nameLength);
    }

    private static ArchiveEntry ReadRecord(ReadOnlySpan<byte> record)
    {
        long compressed = ReadUInt32(record, 20);
        long uncompressed = ReadUInt32(record, 24);
        long offset = ReadUInt32(record, 42);
        if (compressed == uint.MaxValue || uncompressed == uint.MaxValue || offset == uint.MaxValue)
        {
            var extra = record.Slice(CentralHeaderSize + ReadUInt16(record, 28), ReadUInt16(record, 30));
            ReadZip64Extra(extra, ref uncompressed, ref compressed, ref offset);
        }

        return new ArchiveEntry(offset, compressed, uncompressed, Method: ReadUInt16(record, 10), Flags: ReadUInt16(record, 8));
    }

    private static void ReadZip64Extra(ReadOnlySpan<byte> extra, ref long uncompressed, ref long compressed, ref long offset)
    {
        while (extra.Length >= 4)
        {
            var size = Math.Min(ReadUInt16(extra, 2), extra.Length - 4);
            if (ReadUInt16(extra, 0) == 0x0001)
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

        static void Take(ref ReadOnlySpan<byte> data, ref long field)
        {
            if (field == uint.MaxValue && data.Length >= 8)
            {
                field = (long)ReadUInt64(data, 0);
                data = data[8..];
            }
        }
    }

    private void Extract(in ArchiveEntry entry, Span<byte> destination)
    {
        var data = new SliceByteSource(_source, GetDataOffset(entry), entry.CompressedSize);
        if (entry.Method == Stored)
        {
            data.ReadExactly(0, destination);
            return;
        }

        using var inflater = new DeflateStream(new ByteSourceStream(data), CompressionMode.Decompress);
        try
        {
            inflater.ReadExactly(destination);
        }
        catch (EndOfStreamException e)
        {
            throw Corrupt("Compressed entry data is truncated.", e);
        }
    }

    /// <summary>Validates an entry and returns where its data starts.</summary>
    private long GetDataOffset(in ArchiveEntry entry)
    {
        if ((entry.Flags & EncryptedFlag) != 0)
        {
            throw Corrupt("Encrypted entries are not supported.");
        }

        if (entry.Method is not (Stored or Deflated))
        {
            throw Corrupt($"Unsupported compression method {entry.Method}.");
        }

        if (entry.CompressedSize < 0 || entry.UncompressedSize < 0 || (entry.Method == Stored && entry.CompressedSize != entry.UncompressedSize))
        {
            throw Corrupt("Invalid entry sizes.");
        }

        var position = _baseOffset + entry.LocalHeaderOffset;
        if (entry.LocalHeaderOffset < 0 || position > _source.Length - LocalHeaderSize)
        {
            throw Corrupt("Local file header is outside the archive.");
        }

        Span<byte> header = stackalloc byte[LocalHeaderSize];
        _source.ReadExactly(position, header);
        if (ReadUInt32(header, 0) != LocalHeaderSignature)
        {
            throw Corrupt("Invalid local file header.");
        }

        var dataOffset = position + LocalHeaderSize + ReadUInt16(header, 26) + ReadUInt16(header, 28);
        if (entry.CompressedSize > _source.Length - dataOffset)
        {
            throw Corrupt("Entry data exceeds the archive.");
        }

        return dataOffset;
    }

    private static InvalidDataException Corrupt(string message, Exception? inner = null) => new(message, inner);

    private static ushort ReadUInt16(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(span[offset..]);

    private static uint ReadUInt32(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(span[offset..]);

    private static ulong ReadUInt64(ReadOnlySpan<byte> span, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(span[offset..]);
}
