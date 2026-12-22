using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PCL.Core.Minecraft.ModParser;

/// <summary>Batch operations over any <see cref="IJarParser"/>.</summary>
public static class JarParserExtensions
{
    /// <summary>
    /// Parses many jar files in parallel on the thread pool. A file that cannot be read or parsed yields a failed
    /// <see cref="JarParseResult"/> instead of failing the batch.
    /// </summary>
    /// <param name="parser">The parser.</param>
    /// <param name="paths">The jar files, for example <c>Directory.EnumerateFiles(modsDir, "*.jar")</c>.</param>
    /// <param name="maxDegreeOfParallelism">The most files parsed at once; <see langword="null"/> for the processor count.
    /// Lower it on slow disks to reduce I/O pressure.</param>
    /// <param name="cancellationToken">Cancels the batch.</param>
    /// <returns>One result per path, in input order.</returns>
    public static async Task<IReadOnlyList<JarParseResult>> ParseManyAsync(
        this IJarParser parser,
        IEnumerable<string> paths,
        int? maxDegreeOfParallelism = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(parser);
        ArgumentNullException.ThrowIfNull(paths);

        string[] files = [.. paths];
        var results = new JarParseResult[files.Length];
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxDegreeOfParallelism ?? Environment.ProcessorCount,
            CancellationToken = cancellationToken,
        };

        await Parallel.ForAsync(0, files.Length, parallelOptions, (i, token) =>
        {
            results[i] = TryParse(parser, files[i], token);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);

        return results;
    }

    private static JarParseResult TryParse(IJarParser parser, string path, CancellationToken cancellationToken)
    {
        try
        {
            return new JarParseResult(path, parser.Parse(path, cancellationToken), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return new JarParseResult(path, null, e);
        }
    }
}
