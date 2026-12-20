using System.IO.Compression;
using System.Reflection;
using McModInfo.Parser;

namespace PCL;

public sealed partial class BudgetedJarParser
{
    private readonly string? _diskDirectory;
    private DiskSession? _probeDisk;
    private const int DiskVersion = 2;
    private const int DiskCapacity = 128;
    private static readonly JsonSerializerOptions DiskJson = new()
    {
        MaxDepth = 48,
        RespectRequiredConstructorParameters = true
    };
    private static readonly ConstructorInfo NodeConstructor = typeof(JarNode).GetConstructor(
        BindingFlags.Instance | BindingFlags.NonPublic, null,
        [typeof(string), typeof(long), typeof(JarInJarSource), typeof(MavenArtifact),
            typeof(IReadOnlyList<ModInfo>), typeof(IReadOnlyList<JarNode>), typeof(IReadOnlyList<JarProblem>)], null)!;

    private static readonly object DiskLock = new();
    private string DiskPath => Path.Combine(_diskDirectory!, "JarInJar-v2.bin");

    private sealed class DiskSession(List<DiskEntry> entries)
    {
        public List<DiskEntry> Entries { get; } = entries;
        public List<DiskEntry> Pending { get; } = [];
    }

    private DiskSession BeginDisk(CancellationToken token)
    {
        if (_diskDirectory is null || _cacheCapacity == 0 || !File.Exists(DiskPath))
            return new DiskSession([]);
        try
        {
            lock (DiskLock)
            {
                using var lease = OpenDiskLock();
                return new DiskSession(LoadDisk(token));
            }
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return new DiskSession([]);
        }
    }

    private CacheEntry? ReadDisk(DiskSession session, Fingerprint key, CancellationToken token)
    {
        DiskEntry? data;
        lock (session)
        {
            data = session.Entries.LastOrDefault(entry => entry.Key == key) ??
                session.Entries.LastOrDefault(entry => entry.Key.Mode == key.Mode &&
                    entry.Key.Mtime == key.Mtime && entry.Key.Length == key.Length &&
                    TogglePath(entry.Key.Path) == TogglePath(key.Path));
        }
        if (data is null || key != GetFingerprint(key.Path))
            return null;
        try
        {
            if (data.Key.Path != key.Path)
                data = data with { Key = key, Tree = data.Tree with { Path = key.Path } };
            return RestoreEntry(data, token);
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            token.ThrowIfCancellationRequested();
            return null;
        }
    }

    private static string TogglePath(string path)
        => path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? path[..^9] : path;

    private void FlushDisk(DiskSession session, string? scanDirectory, List<string>? paths,
        bool scanRecursive, CancellationToken token)
    {
        if (_diskDirectory is null || _cacheCapacity == 0)
            return;
        try
        {
            token.ThrowIfCancellationRequested();
            lock (DiskLock)
            {
                if (session.Pending.Count == 0 && scanDirectory is null)
                    return;
                Directory.CreateDirectory(_diskDirectory);
                using var lease = OpenDiskLock();
                var entries = LoadDisk(token);
                var changed = false;
                if (scanDirectory is not null)
                {
                    var scope = Path.TrimEndingDirectorySeparator(Path.GetFullPath(scanDirectory));
                    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                    var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                    var prefix = Path.EndsInDirectorySeparator(scope) ? scope : scope + Path.DirectorySeparatorChar;
                    var seen = paths!.Select(Path.GetFullPath).ToHashSet(comparer);
                    changed = entries.RemoveAll(entry => entry.Key.Mode == _mode &&
                        (scanRecursive ? entry.Key.Path.StartsWith(prefix, comparison) :
                            string.Equals(Path.GetDirectoryName(entry.Key.Path), scope, comparison)) &&
                        !seen.Contains(entry.Key.Path)) != 0;
                }
                foreach (var entry in session.Pending)
                {
                    entries.RemoveAll(existing => TogglePath(existing.Key.Path) == TogglePath(entry.Key.Path)
                        && existing.Key.Mode == entry.Key.Mode);
                    entries.Add(entry);
                    changed = true;
                }
                if (changed)
                    SaveDisk(entries, token);
            }
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            token.ThrowIfCancellationRequested();
        }
    }

    private static CacheEntry? RestoreEntry(DiskEntry data, CancellationToken token)
    {
        var key = data.Key;
        if (data.Version != DiskVersion || data.ParserVersion != typeof(JarNode).Assembly.FullName
            || data.RootLimit != MaxRootBytes || data.EntryLimit != MaxEntryBytes
            || data.BatchLimit != MaxBatchBytes || data.NodeLimit != MaxNodes || data.DepthLimit != MaxDepth
            || !data.Complete || data.ExpandedBytes < 0 || data.ExpandedBytes > MaxRootBytes
            || string.IsNullOrEmpty(key.Path) || !Enum.IsDefined(key.Mode) || key.Length < 0 || key.Length > MaxRootBytes
            || data.Tree is null || data.Tree.Path != key.Path || data.Tree.Size != key.Length)
            return null;
        var count = 0;
        var nestedBytes = 0L;
        var jar = Restore(data.Tree, 0, ref count, ref nestedBytes, token);
        var weight = Math.Max(4096, data.ExpandedBytes + key.Length);
        if (nestedBytes > data.ExpandedBytes || (key.Mode == JarParsingMode.Shallow && count != 1)
            || weight > MaxCacheBytes)
            return null;
        return new CacheEntry(key, jar, data.ExpandedBytes, weight);
    }

    private FileStream OpenDiskLock()
        => new(DiskPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private List<DiskEntry> LoadDisk(CancellationToken token)
    {
        try
        {
            using var input = File.OpenRead(DiskPath);
            if (input.Length < 18 || input.Length > MaxCacheBytes)
                return [];
            Span<byte> trailerSize = stackalloc byte[4];
            input.Seek(-trailerSize.Length, SeekOrigin.End);
            input.ReadExactly(trailerSize);
            input.Position = 0;
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var content = new MemoryStream();
            var buffer = new byte[81920];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var read = gzip.Read(buffer, 0, buffer.Length);
                if (read == 0)
                    break;
                if (checked(content.Length + read) > MaxCacheBytes)
                    return [];
                content.Write(buffer, 0, read);
            }
            token.ThrowIfCancellationRequested();
            if (content.Length != System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(trailerSize))
                return [];
            content.Position = 0;
            var container = JsonSerializer.Deserialize<DiskContainer>(content, DiskJson);
            if (container is null || container.Version != DiskVersion || container.Entries is null
                || container.Entries.Length > DiskCapacity || container.Entries.Any(entry => entry is null))
                return [];
            return container.Entries.Where(entry => RestoreEntry(entry, token) is not null).ToList();
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            return [];
        }
    }

    private void WriteDisk(DiskSession session, CacheEntry entry, CancellationToken token)
    {
        if (_diskDirectory is null || _cacheCapacity == 0 || entry.Weight > MaxCacheBytes)
            return;
        try
        {
            token.ThrowIfCancellationRequested();
            var data = new DiskEntry(DiskVersion, typeof(JarNode).Assembly.FullName!, entry.Key,
                MaxRootBytes, MaxEntryBytes, MaxBatchBytes, MaxNodes, MaxDepth, true, entry.ExpandedBytes,
                Capture(entry.Jar, token));
            if (RestoreEntry(data, token) is null)
                return;
            lock (session)
                session.Pending.Add(data);
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            token.ThrowIfCancellationRequested();
        }
    }

    private void SaveDisk(List<DiskEntry> entries, CancellationToken token)
    {
        string? temporary = null;
        try
        {
            var weight = entries.Sum(entry => Math.Max(4096, entry.ExpandedBytes + entry.Key.Length));
            while (entries.Count > DiskCapacity || weight > MaxCacheBytes)
            {
                var oldest = entries[0];
                weight -= Math.Max(4096, oldest.ExpandedBytes + oldest.Key.Length);
                entries.RemoveAt(0);
            }
            byte[] content;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                content = JsonSerializer.SerializeToUtf8Bytes(new DiskContainer(DiskVersion, entries.ToArray()), DiskJson);
                if (content.Length <= MaxCacheBytes)
                    break;
                entries.RemoveAt(0);
            }
            temporary = DiskPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var gzip = new GZipStream(output, CompressionLevel.Optimal, true))
                    gzip.Write(content);
                output.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, DiskPath, true);
        }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (IsCacheFailure(error)) { }
            }
        }
    }

    private static bool IsCacheFailure(Exception error)
        => error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException
            or ArgumentException or InvalidOperationException or TargetInvocationException;

    private static NodeDto Capture(JarNode node, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (node.Problems.Count != 0 || node.Depth > MaxDepth)
            throw new InvalidDataException();
        return new NodeDto(node.Path, node.Size, node.Source, node.Artifact, node.Mods.ToArray(),
            node.NestedJars.Select(child => Capture(child, token)).ToArray());
    }

    private static JarNode Restore(NodeDto node, int depth, ref int count, ref long nestedBytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (++count > MaxNodes || depth > MaxDepth || string.IsNullOrEmpty(node.Path) || node.Size < 0
            || node.Mods is null || node.Children is null || (depth > 0 && node.Size > MaxEntryBytes)
            || node.Mods.Any(mod => mod is null || mod.Id is null || mod.Authors is null
                || mod.Dependencies is null || mod.Provides is null))
            throw new InvalidDataException();
        if (depth > 0)
            nestedBytes = checked(nestedBytes + node.Size);
        var children = new JarNode[node.Children.Length];
        for (var index = 0; index < children.Length; index++)
            children[index] = Restore(node.Children[index] ?? throw new InvalidDataException(), depth + 1,
                ref count, ref nestedBytes, token);
        return (JarNode)NodeConstructor.Invoke([node.Path, node.Size, node.Source, node.Artifact,
            Array.AsReadOnly(node.Mods), Array.AsReadOnly(children), Array.Empty<JarProblem>()]);
    }

    private sealed record NodeDto(string Path, long Size, JarInJarSource Source, MavenArtifact? Artifact,
        ModInfo[] Mods, NodeDto[] Children);

    private sealed record DiskContainer(int Version, DiskEntry[] Entries);

    private sealed record DiskEntry(int Version, string ParserVersion, Fingerprint Key, long RootLimit,
        long EntryLimit, long BatchLimit, int NodeLimit, int DepthLimit, bool Complete, long ExpandedBytes, NodeDto Tree);
}
