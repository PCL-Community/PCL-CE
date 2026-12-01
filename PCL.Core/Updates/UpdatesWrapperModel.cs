using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PCL.Core.Logging;

namespace PCL.Core.Updates;

public class UpdatesWrapperModel(IEnumerable<IUpdateSource> sources) : IUpdateSource
{
    private readonly IReadOnlyList<IUpdateSource> _sources = [.. sources];
    private IUpdateSource? _versionSource;

    public string SourceName => _versionSource?.SourceName ?? string.Empty;

    public bool IsAvailable(UpdateTarget target)
    {
        return _sources.Any(source => source.IsAvailable(target));
    }

    public async Task<UpdateRelease?> GetLatestAsync(
        UpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        foreach (var source in _sources)
        {
            if (!source.IsAvailable(request.Target)) continue;

            try
            {
                if (_versionSource is not null)
                    try
                    {
                        var cached = await _versionSource
                            .GetLatestAsync(request, cancellationToken)
                            .ConfigureAwait(false);

                        if (cached is not null)
                            return cached;
                    }
                    catch (Exception ex)
                    {
                        LogWrapper.Warn(
                            ex,
                            "Update",
                            $"缓存的更新源 {_versionSource.SourceName} 不可用");
                    }

                var release = await source
                    .GetLatestAsync(request, cancellationToken)
                    .ConfigureAwait(false);

                if (release is null) continue;

                _versionSource = source;
                return release;
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Update", $"更新源 {source.SourceName} 无法获取版本信息");
            }
        }

        throw new InvalidOperationException("所有更新源都无法获取版本信息");
    }
}