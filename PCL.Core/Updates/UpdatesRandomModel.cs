using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Updates;

public class UpdatesRandomModel : IUpdateSource
{
    private readonly int _randIndex;
    private readonly IReadOnlyList<IUpdateSource> _sources;

    public UpdatesRandomModel(IEnumerable<IUpdateSource> sources)
    {
        _sources = [.. sources];
        _randIndex = new Random(DateTime.Now.Millisecond).Next(0, _sources.Count);
    }

    public string SourceName => _sources[_randIndex].SourceName;

    public bool IsAvailable(UpdateTarget target)
    {
        return _sources[_randIndex].IsAvailable(target);
    }

    public Task<UpdateRelease?> GetLatestAsync(
        UpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        return _sources[_randIndex].GetLatestAsync(request, cancellationToken);
    }
}