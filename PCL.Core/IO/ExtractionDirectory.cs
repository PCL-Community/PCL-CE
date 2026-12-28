using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PCL.Core.Platform;
using PCL.Core.Utils.OS;

namespace PCL.Core.IO;

public sealed partial class ExtractionDirectory : IDisposable
{
    private static readonly bool _Windows = Path.DirectorySeparatorChar == '\\';
    private static readonly bool _Darwin = EnvironmentInterop.GetCurrentOsName() == "osx";
    private readonly List<SafeFileHandle> _handles = [];
    private bool _disposed;

    public string FullName { get; }

    public ExtractionDirectory(string directory)
    {
        FullName = NormalizeRoot(directory);
        var volume = Path.GetPathRoot(FullName)!;
        try
        {
            if (!_Windows)
                _handles.Add(
                    _CheckHandle(
                        new SafeFileHandle(_OpenRoot(volume, _DirectoryFlags), true),
                        volume));
            _Walk(volume, FullName[volume.Length..], _Windows ? null : _handles[0]);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private ExtractionDirectory(ExtractionDirectory parent, string relative)
    {
        FullName = Path.Join(parent.FullName, relative);
        try
        {
            _Walk(parent.FullName, relative, _Windows ? null : parent._handles[^1]);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal static string NormalizeRoot(string directory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!_Darwin) return root;

        if (
            new[]
            {
                "/tmp",
                "/var",
                "/etc"
            }.Any(alias =>
                root == alias || root.StartsWith($"{alias}/", StringComparison.Ordinal)))
            return $"/private{root}";
        return root;
    }

    public string GetPath(string entryName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Files.GetExtractionPath(FullName, entryName);
    }

    public void CreateDirectory(string entryName)
    {
        var path = Path.TrimEndingDirectorySeparator(GetPath(entryName));
        if (path == FullName) return;
        using var child = new ExtractionDirectory(this, Path.GetRelativePath(FullName, path));
    }

    public FileStream CreateFile(string entryName)
    {
        var path = GetPath(entryName);
        var name = Path.GetFileName(path);
        if (name.Length == 0) throw new InvalidDataException($"无效的文件名：{entryName}");
        var relative = Path.GetRelativePath(FullName, Path.GetDirectoryName(path)!);
        using var child = relative == "." ? null : new ExtractionDirectory(this, relative);
        var parent = child ?? this;

        if (_Windows)
        {
            File.Delete(path);
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }

        var handle = parent._handles[^1];
        var file = _CreateAt(handle, name);
        if (file.IsInvalid && Marshal.GetLastPInvokeError() == AlreadyExists)
        {
            file.Dispose();
            parent._Delete(name);
            file = _CreateAt(handle, name);
        }

        return new FileStream(_CheckHandle(file, path), FileAccess.Write);
    }

    public void DeleteFile(string name)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (name is null or "" or "." or ".."
            || name.AsSpan().ContainsAny('/', '\\', '\0')
            || (_Windows && (name.Contains(':') || name.EndsWith(' ') || name.EndsWith('.'))))
            throw new InvalidDataException($"无效的文件名：{name}");
        _Delete(name);
    }

    private void _Delete(string name)
    {
        if (_Windows)
            File.Delete(Path.Join(FullName, name));
        else if (_UnlinkAt(_handles[^1], name, 0) != 0 && Marshal.GetLastPInvokeError() != NotFound)
            throw _Error(name);
    }

    private void _Walk(string path, string relative, SafeFileHandle? parent)
    {
        foreach (
            var name in relative.Split(
                Path.DirectorySeparatorChar,
                StringSplitOptions.RemoveEmptyEntries))
        {
            if (name is "." or "..")
                throw new InvalidDataException($"无效的目录：{relative}");
            path = Path.Join(path, name);
            if (_Windows)
            {
                Directory.CreateDirectory(path);
                var handle = _CheckHandle(
                    _OpenWindowsDirectory(
                        path,
                        ListDirectory | ReadAttributes,
                        FileShare.Read,
                        0,
                        FileMode.Open,
                        BackupSemantics | OpenReparsePoint,
                        0),
                    path);
                _handles.Add(handle);
                var attributes = File.GetAttributes(handle);
                if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint))
                    != FileAttributes.Directory)
                    throw new InvalidDataException($"无效的解压目录：{path}");
                continue;
            }

            var next = new SafeFileHandle(_OpenAt(parent!, name, _DirectoryFlags), true);
            if (next.IsInvalid && Marshal.GetLastPInvokeError() == NotFound)
            {
                next.Dispose();
                if (_MkdirAt(parent!, name, DirectoryMode) != 0
                    && Marshal.GetLastPInvokeError() != AlreadyExists)
                    throw _Error(path);
                next = new SafeFileHandle(_OpenAt(parent!, name, _DirectoryFlags), true);
            }

            _handles.Add(_CheckHandle(next, path));
            parent = next;
        }
    }

    private static SafeFileHandle _CheckHandle(SafeFileHandle handle, string path)
    {
        if (!handle.IsInvalid) return handle;
        var error = _Error(path);
        handle.Dispose();
        throw error;
    }

    private static Exception _Error(string path)
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        var message = $"{path}: {error.Message}";
        return !_Windows && error.NativeErrorCode is OperationNotPermitted or PermissionDenied
            ? new UnauthorizedAccessException(message, error)
            : new IOException(message, error);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var handle in _handles)
            handle.Dispose();
    }

    private const int OperationNotPermitted = 1;
    private const int NotFound = 2;
    private const int PermissionDenied = 13;
    private const int AlreadyExists = 17;
    private const int DirectoryMode = 0x1FF;
    private const int FileModeBits = 0x1B6;
    private const uint ListDirectory = 0x01;
    private const uint ReadAttributes = 0x80;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;

    private static readonly bool _Arm64 =
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    private static readonly int _NoFollow = _Darwin ? 0x100 : _Arm64 ? 0x8000 : 0x20000;
    private static readonly int _Directory = _Darwin ? 0x100000 : _Arm64 ? 0x4000 : 0x10000;
    private static readonly int _CloseOnExec = _Darwin ? 0x1000000 : 0x80000;
    private static readonly int _DirectoryFlags = _Directory | _NoFollow | _CloseOnExec;
    private static readonly int _ExclusiveCreate = _Darwin ? 0x200 | 0x800 : 0x40 | 0x80;
    private static readonly int _CreateFlags = 1 | _NoFollow | _CloseOnExec | _ExclusiveCreate;

    private static SafeFileHandle _CreateAt(SafeFileHandle parent, string name)
    {
        return new SafeFileHandle(
            _Darwin && _Arm64
                ? _CreateAtDarwinArm64(parent, name, _CreateFlags, 0, 0, 0, 0, 0, FileModeBits)
                : _OpenAt(parent, name, _CreateFlags, FileModeBits),
            true);
    }

    [AllowNativeImport("取得文件系统根目录的句柄，作为逐级校验解压路径的起点。")]
    [LibraryImport(
        "libc",
        EntryPoint = "open",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf8)]
    private static partial int _OpenRoot(string path, int flags);

    [AllowNativeImport("依据已校验的父目录句柄打开子目录或创建文件，禁止跟随符号链接。")]
    [LibraryImport(
        "libc",
        EntryPoint = "openat",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf8)]
    private static partial int _OpenAt(
        SafeFileHandle parent,
        string name,
        int flags,
        int mode = 0);

    [AllowNativeImport("在 macOS ARM64 上按 openat 的可变参数调用约定传递新文件的权限位。")]
    [LibraryImport(
        "libc",
        EntryPoint = "openat",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf8)]
    private static partial int _CreateAtDarwinArm64(
        SafeFileHandle parent,
        string name,
        int flags,
        nint x3,
        nint x4,
        nint x5,
        nint x6,
        nint x7,
        int mode);

    [AllowNativeImport("在已校验的父目录中创建子目录，避免重新解析完整路径。")]
    [LibraryImport(
        "libc",
        EntryPoint = "mkdirat",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf8)]
    private static partial int _MkdirAt(SafeFileHandle parent, string name, int mode);

    [AllowNativeImport("通过父目录句柄删除指定的目录项，避免跟随符号链接删除目标文件。")]
    [LibraryImport(
        "libc",
        EntryPoint = "unlinkat",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf8)]
    private static partial int _UnlinkAt(SafeFileHandle parent, string name, int flags);

    [AllowNativeImport("在 Windows 上打开目录本身，通过句柄检查重解析点并防止目录在解压时被替换。")]
    [LibraryImport(
        "kernel32.dll",
        EntryPoint = "CreateFileW",
        SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle _OpenWindowsDirectory(
        string path,
        uint access,
        FileShare share,
        nint security,
        FileMode mode,
        uint flags,
        nint template);
}