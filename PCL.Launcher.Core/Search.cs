namespace PCL;

public static class SearchService
{
    /// <summary>本地搜索返回的最大模糊结果数。</summary>
    public const int MaxLocalSearchDepth = 25;

    /// <summary>获取搜索文本的相似度。</summary>
    /// <param name="source">被搜索的长内容。</param>
    /// <param name="query">用户输入的搜索文本。</param>
    private static double SearchSimilarity(string source, string query)
    {
        var qp = 0;
        var lenSum = 0d;
        var sourceLength = source.Length;
        var queryLength = query.Length;
        scoped ReadOnlySpan<char> remaining = source;
        var scratch = sourceLength <= 512 ? stackalloc char[sourceLength] : default;
        while (qp < queryLength && !remaining.IsEmpty)
        {
            var sp = 0;
            var lenMax = 0;
            var spMax = 0;
            while (sp < remaining.Length)
            {
                var offset = remaining[sp..].IndexOf(query[qp]);
                if (offset < 0)
                    break;

                sp += offset;
                var len = remaining[sp..].CommonPrefixLength(query.AsSpan(qp));
                if (len > lenMax)
                {
                    lenMax = len;
                    spMax = sp;
                    if (qp + len == queryLength)
                        break;
                }

                sp += len;
            }

            if (lenMax > 0)
            {
                if (qp + lenMax < queryLength)
                {
                    if (spMax == 0)
                    {
                        remaining = remaining[lenMax..];
                    }
                    else if (spMax + lenMax == remaining.Length)
                    {
                        remaining = remaining[..spMax];
                    }
                    else
                    {
                        if (scratch.IsEmpty)
                            scratch = new char[sourceLength];
                        remaining[..spMax].CopyTo(scratch);
                        remaining[(spMax + lenMax)..].CopyTo(scratch[spMax..]);
                        remaining = scratch[..(remaining.Length - lenMax)];
                    }
                }

                var incWeight = Math.Pow(1.4d, 3 + lenMax) - 3.6d;
                incWeight *= 1d + 0.3d * Math.Max(0, 3 - Math.Abs(qp - spMax));
                lenSum += incWeight;
            }

            qp += Math.Max(1, lenMax);
        }

        return lenSum
            / queryLength
            * (3d / Math.Pow(sourceLength + 15, 0.5d))
            * (queryLength <= 2 ? 3 - queryLength : 1);
    }

    /// <summary>获取多段文本加权后的相似度。</summary>
    private static double SearchSimilarityWeighted(List<SearchSource> source, string query)
    {
        var totalWeight = 0d;
        var sum = 0d;
        foreach (var pair in source)
        {
            var best = 0d;
            for (var i = 0; i < pair.aliases.Length; i++)
            {
                var alias = pair.aliases[i].ToLower().Replace(" ", "");
                pair.aliases[i] = alias;
                best = Math.Max(best, SearchSimilarity(alias, query));
            }

            sum += best * pair.weight;
            totalWeight += pair.weight;
        }

        return sum / totalWeight;
    }

    /// <summary>进行多段文本加权搜索，获取相似度较高的数项结果。</summary>
    /// <param name="maxBlurCount">返回的最大模糊结果数。</param>
    /// <param name="minBlurSimilarity">返回结果要求的最低相似度。</param>
    public static List<SearchEntry<T>> Search<T>(
        List<SearchEntry<T>>? entries,
        string query,
        int maxBlurCount = 5,
        double minBlurSimilarity = 0.1d)
    {
        var resultList = new List<SearchEntry<T>>();

        if (entries is null
            || entries.Count == 0)
            return resultList;

        var queryParts = query.Split([' '], StringSplitOptions.RemoveEmptyEntries);
        if (queryParts.Length == 0)
        {
            resultList.AddRange(entries);
            return resultList;
        }

        var normalizedQuery = query.ToLower().Replace(" ", "");
        for (var i = 0; i < queryParts.Length; i++)
            queryParts[i] = queryParts[i].ToLower();

        foreach (var entry in entries)
        {
            var sources = entry.searchSource;
            if (sources is not { Count: > 0 })
            {
                entry.similarity = 0d;
                entry.absoluteRight = false;
                continue;
            }

            entry.similarity = SearchSimilarityWeighted(sources, normalizedQuery);
            entry.absoluteRight = true;
            foreach (var part in queryParts)
            {
                if (ContainsPart(sources, part))
                    continue;

                entry.absoluteRight = false;
                break;
            }
        }

        var sortedEntries = entries
            .OrderByDescending(e => e.absoluteRight)
            .ThenByDescending(e => e.similarity)
            .ToList();

        var blurCount = 0;
        foreach (var entry in sortedEntries)
            if (entry.absoluteRight)
            {
                resultList.Add(entry);
            }
            else
            {
                if (entry.similarity < minBlurSimilarity
                    || blurCount >= maxBlurCount) break;
                resultList.Add(entry);
                blurCount += 1;
            }

        return resultList;

        static bool ContainsPart(List<SearchSource> sources, string part)
        {
            return sources
                .SelectMany(source => source.aliases)
                .Any(alias => alias.Contains(part, StringComparison.Ordinal));
        }
    }

    /// <summary>用于搜索的项目。</summary>
    public class SearchEntry<T>
    {
        /// <summary>是否完全匹配。</summary>
        public bool absoluteRight;

        /// <summary>该项目对应的源数据。</summary>
        public T? item;

        /// <summary>该项目用于搜索的文本源。 在搜索时，会对每个文本源单独加权，但单个文本源内的多个别名只取最高的一个的相似度。</summary>
        public List<SearchSource>? searchSource;

        /// <summary>相似度。</summary>
        public double similarity;
    }

    /// <summary>单个用于搜索的文本源。</summary>
    public class SearchSource
    {
        public readonly string[] aliases;
        public readonly double weight;

        public SearchSource(string[] aliases, double weight = 1)
        {
            this.aliases = aliases;
            this.weight = weight;
        }

        public SearchSource(string text, double weight = 1)
        {
            aliases = [text];
            this.weight = weight;
        }
    }
}