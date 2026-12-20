namespace PCL;

/// <summary>隔离每轮本地元数据补全，过期任务只能结束，不能写回后续列表。</summary>
public sealed class LocalCompMetadataCoordinator
{
    private readonly object _gate = new();
    private Session? _current;
    private long _generation;

    public Session Begin(object? page, string instancePath, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _current?.Cancel();
            return _current = new Session(this, ++_generation, page, Path.GetFullPath(instancePath), cancellationToken);
        }
    }

    public void Cancel(object page)
    {
        lock (_gate)
            if (ReferenceEquals(_current?.Page, page))
                _current.Cancel();
    }

    public sealed class Session : IDisposable
    {
        private readonly LocalCompMetadataCoordinator _owner;
        private readonly CancellationTokenSource _source;
        private readonly CancellationToken _token;

        internal Session(LocalCompMetadataCoordinator owner, long generation, object? page,
            string instancePath, CancellationToken cancellationToken)
        {
            _owner = owner;
            Generation = generation;
            Page = page;
            InstancePath = instancePath;
            _source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _token = _source.Token;
        }

        public long Generation { get; }
        public object? Page { get; }
        public string InstancePath { get; }
        public CancellationToken Token => _token;

        public bool TryApply(object? page, string instancePath, Action apply)
        {
            lock (_owner._gate)
            {
                if (!ReferenceEquals(_owner._current, this) || Token.IsCancellationRequested
                    || !ReferenceEquals(Page, page)
                    || !string.Equals(InstancePath, Path.GetFullPath(instancePath), StringComparison.Ordinal))
                    return false;
                apply();
                return true;
            }
        }

        internal void Cancel()
        {
            if (!Token.IsCancellationRequested)
                _source.Cancel();
        }

        public void Dispose()
        {
            lock (_owner._gate)
            {
                if (ReferenceEquals(_owner._current, this))
                    _owner._current = null;
                Cancel();
                _source.Dispose();
            }
        }
    }
}

public readonly record struct LocalCompFileStamp(string Path, long Length, long LastWriteTicks)
{
    public static LocalCompFileStamp? Capture(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists ? new(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public bool Matches(string path) => string.Equals(Path, System.IO.Path.GetFullPath(path), StringComparison.Ordinal)
        && Capture(path) == this;
}
