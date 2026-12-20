using System.Buffers;
using System.IO.Compression;
using McModInfo.Parser;

namespace PCL;

public enum JarParsingMode
{
    Full,
    Shallow
}

public enum JarBudgetKind
{
    Nodes,
    RootBytes,
    BatchBytes,
    Depth,
    EntryBytes
}

public sealed class JarBudgetExceededException(
    JarBudgetKind kind, string archivePath, long limit, long actual) : IOException(
    $"JAR budget exceeded: {kind} at '{archivePath}' (limit {limit}, actual {actual}).")
{
    public JarBudgetKind Kind { get; } = kind;
    public string ArchivePath { get; } = archivePath;
    public long Limit { get; } = limit;
    public long Actual { get; } = actual;
}

public sealed partial class BudgetedJarParser : IJarParser
{
    public const int MaxNodes = 512;
    public const long MaxRootBytes = 512L << 20;
    public const long MaxBatchBytes = 2L << 30;
    public const int MaxDepth = 8;
    public const long MaxEntryBytes = 256L << 20;
    public const int MaxParallelism = 4;
    public const long MaxCacheBytes = 32L << 20;

    public static BudgetedJarParser Full { get; } = new(JarParsingMode.Full);
    public static BudgetedJarParser Shallow { get; } = new(JarParsingMode.Shallow);

    public static BudgetedJarParser ForInstance(string instancePath, JarParsingMode mode = JarParsingMode.Full)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instancePath);
        var cacheDirectory = Path.Combine(Path.GetFullPath(instancePath), "PCL");
        return new BudgetedJarParser(mode, cacheDirectory: cacheDirectory);
    }

    private static readonly IReadOnlyList<IJarMetadataReader> Readers =
        [.. JarMetadataReaders.All, new FmlCacheAnnotationReader()];

    private readonly IJarParser _inner;
    private readonly JarParsingMode _mode;
    private readonly int _cacheCapacity;
    private readonly object _cacheLock = new();
    private readonly Dictionary<Fingerprint, LinkedListNode<CacheEntry>> _cache = new();
    private readonly LinkedList<CacheEntry> _lru = new();
    private long _cacheBytes;

    public BudgetedJarParser(JarParsingMode mode = JarParsingMode.Full, int cacheCapacity = 128, string? cacheDirectory = null)
        : this(mode switch
        {
            JarParsingMode.Full => LocalModParser.FullParser,
            JarParsingMode.Shallow => LocalModParser.ShallowParser,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        }, mode, cacheCapacity, cacheDirectory)
    {
    }

    public BudgetedJarParser(IJarParser inner, JarParsingMode mode, int cacheCapacity = 128, string? cacheDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        ArgumentOutOfRangeException.ThrowIfNegative(cacheCapacity);
        _inner = inner;
        _mode = mode;
        _cacheCapacity = cacheCapacity;
        _diskDirectory = cacheDirectory is null ? null : Path.GetFullPath(cacheDirectory);
    }

    public JarNode Parse(string path, CancellationToken cancellationToken = default)
    {
        lock (_cacheLock)
            _probeDisk = null;
        var disk = BeginDisk(cancellationToken);
        var jar = ParseFile(path, new BatchBudget(), disk, cancellationToken);
        FlushDisk(disk, null, null, false, cancellationToken);
        return jar;
    }

    public bool TryGetCached(string path, out JarNode jar, CancellationToken cancellationToken = default)
    {
        jar = null!;
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        try
        {
            var fingerprint = GetFingerprint(fullPath);
            Check(JarBudgetKind.RootBytes, path, MaxRootBytes, fingerprint.Length);
            var cached = Find(fingerprint);
            if (cached is null)
            {
                DiskSession disk;
                lock (_cacheLock)
                    disk = _probeDisk ??= BeginDisk(cancellationToken);
                cached = ReadDisk(disk, fingerprint, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (cached is null || cached.ExpandedBytes > MaxRootBytes || fingerprint != GetFingerprint(fullPath))
                return false;
            new BatchBudget().Add(cached.ExpandedBytes, path);
            cancellationToken.ThrowIfCancellationRequested();
            Store(cached);
            jar = cached.Jar;
            return true;
        }
        catch (Exception error) when (IsCacheFailure(error))
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    public JarNode Parse(Stream stream, string? name = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        name ??= "stream.jar";
        cancellationToken.ThrowIfCancellationRequested();
        using var snapshot = CreateTemporaryFile();
        try
        {
            Copy(stream, snapshot, MaxRootBytes, JarBudgetKind.RootBytes, name, cancellationToken);
            return ValidateAndParse(snapshot, name, new BatchBudget(), cancellationToken).Jar;
        }
        finally
        {
            DeleteTemporaryFile(snapshot);
        }
    }

    public async Task<IReadOnlyList<JarParseResult>> ParseManyAsync(
        IEnumerable<string> paths,
        int? maxDegreeOfParallelism = null,
        CancellationToken cancellationToken = default,
        string? completedScanDirectory = null,
        bool completedScanRecursive = false)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (maxDegreeOfParallelism is <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));
        cancellationToken.ThrowIfCancellationRequested();
        var input = new List<string>();
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            input.Add(path);
        }
        var results = new JarParseResult[input.Count];
        var budget = new BatchBudget();
        lock (_cacheLock)
            _probeDisk = null;
        var disk = BeginDisk(cancellationToken);
        await Parallel.ForEachAsync(Enumerable.Range(0, input.Count), new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Min(maxDegreeOfParallelism ?? MaxParallelism, MaxParallelism),
            CancellationToken = cancellationToken
        }, (index, _) =>
        {
            try
            {
                results[index] = new JarParseResult(input[index], ParseFile(input[index], budget, disk, cancellationToken), null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception error)
            {
                results[index] = new JarParseResult(input[index], null, error);
            }
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        FlushDisk(disk, results.All(result => result.Succeeded &&
            !result.Jar!.DescendantsAndSelf().Any(node => node.Problems.Count != 0))
                ? completedScanDirectory : null, input, completedScanRecursive, cancellationToken);
        return results;
    }

    private JarNode ParseFile(string path, BatchBudget batch, DiskSession disk, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        var fingerprint = GetFingerprint(fullPath);
        Check(JarBudgetKind.RootBytes, path, MaxRootBytes, fingerprint.Length);
        var cached = Find(fingerprint) ?? ReadDisk(disk, fingerprint, token);
        if (cached is not null)
        {
            try
            {
                batch.Add(cached.ExpandedBytes, path);
            }
            catch (JarBudgetExceededException error)
            {
                token.ThrowIfCancellationRequested();
                return CreateNode(fullPath, cached.Jar.Size, cached.Jar.Source, cached.Jar.Artifact,
                    cached.Jar.Mods, [], new[] { new JarProblem(JarProblemKind.LimitExceeded, fullPath, error.Message) });
            }
            token.ThrowIfCancellationRequested();
            lock (disk)
            {
                if (disk.Entries.Any(entry => entry.Key.Path != fingerprint.Path &&
                    TogglePath(entry.Key.Path) == TogglePath(fingerprint.Path) && entry.Key.Mode == fingerprint.Mode))
                    WriteDisk(disk, cached, token);
            }
            Store(cached);
            return cached.Jar;
        }
        using var snapshot = CreateTemporaryFile();
        try
        {
            using (var source = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                Copy(source, snapshot, MaxRootBytes, JarBudgetKind.RootBytes, path, token);
            var parsed = ValidateAndParse(snapshot, fullPath, batch, token);
            token.ThrowIfCancellationRequested();
            if (fingerprint == GetFingerprint(fullPath)
                && !parsed.Jar.DescendantsAndSelf().Any(node => node.Problems.Count != 0))
            {
                var entry = new CacheEntry(fingerprint, parsed.Jar, parsed.ExpandedBytes,
                    Math.Max(4096, parsed.ExpandedBytes + fingerprint.Length));
                WriteDisk(disk, entry, token);
                Store(entry);
            }
            token.ThrowIfCancellationRequested();
            return parsed.Jar;
        }
        finally
        {
            DeleteTemporaryFile(snapshot);
        }
    }

    private (JarNode Jar, long ExpandedBytes) ValidateAndParse(
        FileStream snapshot, string name, BatchBudget batch, CancellationToken token)
    {
        snapshot.Position = 0;
        var root = new RootBudget(batch);
        var validated = ValidateArchive(snapshot, name, 0, root, token);
        token.ThrowIfCancellationRequested();
        if (ReferenceEquals(_inner, LocalModParser.FullParser) || ReferenceEquals(_inner, LocalModParser.ShallowParser)
            || validated.DescendantsAndSelf().Any(node => node.Problems.Count != 0))
            return (validated, root.Bytes);
        snapshot.Position = 0;
        var jar = _inner.Parse(snapshot, name, token);
        token.ThrowIfCancellationRequested();
        return (jar, root.Bytes);
    }

    private JarNode ValidateArchive(Stream stream, string path, int depth, RootBudget budget, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Check(JarBudgetKind.Depth, path, MaxDepth, depth);
        Check(JarBudgetKind.Nodes, path, MaxNodes, ++budget.Nodes);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, true);
        var declarations = new Dictionary<string, (JarInJarSource Source, MavenArtifact? Artifact)>(StringComparer.Ordinal);
        var problems = new List<JarProblem>();
        var allowedReaders = new List<IJarMetadataReader>();
        foreach (var reader in Readers)
        {
            token.ThrowIfCancellationRequested();
            var entry = archive.GetEntry(reader.EntryPath);
            if (entry is null)
                continue;
            var entryPath = path + "!/" + entry.FullName;
            try
            {
                Check(JarBudgetKind.EntryBytes, entryPath, MaxEntryBytes, entry.Length);
                budget.Add(entry.Length, entryPath);
                allowedReaders.Add(new DeclarationReader(reader, declarations));
            }
            catch (JarBudgetExceededException error)
            {
                problems.Add(new JarProblem(JarProblemKind.LimitExceeded, entry.FullName, error.Message));
            }
        }
        stream.Position = 0;
        var shallow = new JarParser(JarParserOptions.Default with
        {
            ScanNestedJars = false,
            MetadataReaders = allowedReaders
        }).Parse(stream, path, token);
        problems.AddRange(shallow.Problems);
        var children = new List<JarNode>();
        if (_mode == JarParsingMode.Full)
        {
            foreach (var (declaration, metadata) in declarations)
            {
                token.ThrowIfCancellationRequested();
                var entry = archive.GetEntry(declaration);
                if (entry is null)
                {
                    children.Add(CreateNode(declaration, 0, metadata.Source, metadata.Artifact, [], [],
                        new[] { new JarProblem(JarProblemKind.MissingEntry, declaration, "Declared nested JAR is missing.") }));
                    continue;
                }
                var entryPath = path + "!/" + entry.FullName;
                try
                {
                    Check(JarBudgetKind.Depth, entryPath, MaxDepth, depth + 1);
                    Check(JarBudgetKind.Nodes, entryPath, MaxNodes, budget.Nodes + 1);
                    Check(JarBudgetKind.EntryBytes, entryPath, MaxEntryBytes, entry.Length);
                    budget.Add(entry.Length, entryPath);
                    using var temporary = CreateTemporaryFile();
                    using (var input = entry.Open())
                    {
                        var size = Copy(input, temporary, MaxEntryBytes, JarBudgetKind.EntryBytes, entryPath, token);
                        if (size != entry.Length)
                            throw new InvalidDataException($"ZIP entry length mismatch at '{entryPath}'.");
                    }
                    temporary.Position = 0;
                    var child = ValidateArchive(temporary, entry.FullName, depth + 1, budget, token);
                    children.Add(CreateNode(child.Path, child.Size, metadata.Source, metadata.Artifact,
                        child.Mods, child.NestedJars, child.Problems));
                }
                catch (JarBudgetExceededException error)
                {
                    problems.Add(new JarProblem(JarProblemKind.LimitExceeded, entry.FullName, error.Message));
                }
                catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException)
                {
                    token.ThrowIfCancellationRequested();
                    children.Add(CreateNode(entry.FullName, entry.Length, metadata.Source, metadata.Artifact, [], [],
                        new[] { new JarProblem(JarProblemKind.InvalidArchive, entry.FullName, error.Message) }));
                }
            }
        }
        token.ThrowIfCancellationRequested();
        return CreateNode(path, stream.Length, shallow.Source, shallow.Artifact, shallow.Mods,
            children.AsReadOnly(), problems.AsReadOnly());
    }

    private static JarNode CreateNode(string path, long size, JarInJarSource source, MavenArtifact? artifact,
        IReadOnlyList<ModInfo> mods, IReadOnlyList<JarNode> children, IReadOnlyList<JarProblem> problems)
        => (JarNode)NodeConstructor.Invoke([path, size, source, artifact, mods, children, problems]);

    private static long Copy(Stream source, Stream target, long limit, JarBudgetKind kind, string path, CancellationToken token)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            var total = 0L;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, Math.Max(1, limit - total + 1)));
                token.ThrowIfCancellationRequested();
                if (read == 0)
                    return total;
                total += read;
                Check(kind, path, limit, total);
                target.Write(buffer, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static FileStream CreateTemporaryFile()
        => new(Path.Combine(Path.GetTempPath(), "pcl-jar-" + Guid.NewGuid().ToString("N") + ".tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);

    private static void DeleteTemporaryFile(FileStream file)
    {
        var path = file.Name;
        file.Dispose();
        File.Delete(path);
    }

    private static void Check(JarBudgetKind kind, string path, long limit, long actual)
    {
        if (actual > limit)
            throw new JarBudgetExceededException(kind, path, limit, actual);
    }

    private Fingerprint GetFingerprint(string path)
    {
        var info = new FileInfo(path);
        return new Fingerprint(path, info.LastWriteTimeUtc.Ticks, info.Length, _mode);
    }

    private CacheEntry? Find(Fingerprint key)
    {
        lock (_cacheLock)
        {
            if (!_cache.TryGetValue(key, out var node))
                return null;
            _lru.Remove(node);
            _lru.AddFirst(node);
            return node.Value;
        }
    }

    private void Store(CacheEntry entry)
    {
        if (_cacheCapacity == 0 || entry.Weight > MaxCacheBytes)
            return;
        lock (_cacheLock)
        {
            if (_cache.ContainsKey(entry.Key))
                return;
            while (_lru.Count >= _cacheCapacity || _cacheBytes + entry.Weight > MaxCacheBytes)
            {
                var last = _lru.Last!;
                _cache.Remove(last.Value.Key);
                _cacheBytes -= last.Value.Weight;
                _lru.RemoveLast();
            }
            _cache.Add(entry.Key, _lru.AddFirst(entry));
            _cacheBytes += entry.Weight;
        }
    }

    private readonly record struct Fingerprint(string Path, long Mtime, long Length, JarParsingMode Mode);
    private sealed record CacheEntry(Fingerprint Key, JarNode Jar, long ExpandedBytes, long Weight);

    private sealed class DeclarationReader(IJarMetadataReader reader, Dictionary<string, (JarInJarSource Source, MavenArtifact? Artifact)> declarations) : IJarMetadataReader
    {
        public string EntryPath => reader.EntryPath;

        public void Read(ReadOnlySpan<byte> content, IJarMetadataSink sink)
            => reader.Read(content, new DeclarationSink(sink, declarations));
    }

    private sealed class DeclarationSink(IJarMetadataSink sink, Dictionary<string, (JarInJarSource Source, MavenArtifact? Artifact)> declarations) : IJarMetadataSink
    {
        public void AddMod(ModInfo modInfo) => sink.AddMod(modInfo);

        public void SetJarVersion(string version) => sink.SetJarVersion(version);

        public void AddNestedJar(string path, JarInJarSource source, MavenArtifact? artifact = null)
        {
            path = path.Trim().TrimStart('/');
            if (path.Length != 0)
                declarations[path] = declarations.TryGetValue(path, out var previous)
                    ? (previous.Source | source, previous.Artifact ?? artifact) : (source, artifact);
            sink.AddNestedJar(path, source, artifact);
        }
    }

    private sealed class BatchBudget
    {
        private long _bytes;

        public void Add(long bytes, string path)
            => Check(JarBudgetKind.BatchBytes, path, MaxBatchBytes, Interlocked.Add(ref _bytes, bytes));
    }

    private sealed class RootBudget(BatchBudget batch)
    {
        public int Nodes;
        public long Bytes;

        public void Add(long bytes, string path)
        {
            Bytes += bytes;
            Check(JarBudgetKind.RootBytes, path, MaxRootBytes, Bytes);
            batch.Add(bytes, path);
        }
    }
}
