using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace PCL.Core.Minecraft.ModParser.Archive;

/// <summary>A file read with positional I/O (<see cref="RandomAccess"/>): no shared position, no stream buffering.</summary>
internal sealed class FileByteSource : IByteSource
{
    private readonly SafeFileHandle _handle;

    private FileByteSource(SafeFileHandle handle)
    {
        _handle = handle;
        Length = RandomAccess.GetLength(handle);
    }

    public long Length { get; }

    /// <summary>
    /// Opens <paramref name="path"/> for reading while letting any other process read, write, rename or delete it.
    /// </summary>
    public static FileByteSource Open(string path) =>
        new(File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

    public int Read(long offset, Span<byte> destination) =>
        offset >= Length ? 0 : RandomAccess.Read(_handle, destination, offset);

    public void Dispose() => _handle.Dispose();
}
