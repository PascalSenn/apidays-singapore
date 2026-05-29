using System.Collections.Frozen;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// In-memory BM25 lexical index over arbitrary keyed text documents.
/// Mirrors the TypeScript reference at lib/explore/bm25.ts.
///
/// Parameters: K1 = 1.5, B = 0.75 (standard BM25). Tokens are split on
/// non-alphanumeric boundaries plus camelCase boundaries; tokens shorter
/// than <c>TokenLengthFloor</c> are dropped.
/// </summary>
internal sealed class Bm25Index
{
    public const float K1 = 1.5f;
    public const float B = 0.75f;
    public const int TokenLengthFloor = 2;

    private readonly FrozenDictionary<string, int> _docLen;
    private readonly float _avgDocLen;
    private readonly int _docCount;
    private readonly FrozenDictionary<string, Posting[]> _postings;
    private readonly FrozenDictionary<string, float> _idf;

    private Bm25Index(
        FrozenDictionary<string, int> docLen,
        float avgDocLen,
        int docCount,
        FrozenDictionary<string, Posting[]> postings,
        FrozenDictionary<string, float> idf)
    {
        _docLen = docLen;
        _avgDocLen = avgDocLen;
        _docCount = docCount;
        _postings = postings;
        _idf = idf;
    }

    public int DocumentCount => _docCount;

    public static Bm25Index Build(IEnumerable<KeyValuePair<string, string>> documents)
    {
        if (documents is null)
        {
            throw new ArgumentNullException(nameof(documents));
        }

        var docLen = new Dictionary<string, int>(StringComparer.Ordinal);
        var rawPostings = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var totalLen = 0;

        foreach (var (key, text) in documents)
        {
            var tokens = Tokenize(text);
            docLen[key] = tokens.Count;
            totalLen += tokens.Count;
            var tf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var tok in tokens)
            {
                tf[tok] = tf.GetValueOrDefault(tok) + 1;
            }
            foreach (var (token, count) in tf)
            {
                if (!rawPostings.TryGetValue(token, out var bucket))
                {
                    bucket = new Dictionary<string, int>(StringComparer.Ordinal);
                    rawPostings[token] = bucket;
                }
                bucket[key] = count;
            }
        }

        var docCount = docLen.Count;
        var avgDocLen = docCount > 0 ? (float)totalLen / docCount : 1f;

        var postings = new Dictionary<string, Posting[]>(StringComparer.Ordinal);
        var idf = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (token, bucket) in rawPostings)
        {
            var df = bucket.Count;
            idf[token] = (float)Math.Log(1.0 + (docCount - df + 0.5) / (df + 0.5));
            var arr = new Posting[bucket.Count];
            var i = 0;
            foreach (var (key, tf) in bucket)
            {
                arr[i++] = new Posting(key, tf);
            }
            postings[token] = arr;
        }

        return new Bm25Index(
            docLen.ToFrozenDictionary(StringComparer.Ordinal),
            avgDocLen,
            docCount,
            postings.ToFrozenDictionary(StringComparer.Ordinal),
            idf.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>
    /// Score every document that any query token hits and return descending-sorted results.
    /// </summary>
    public List<Bm25Hit> Search(string query, int topK = 50, float minScore = 0f)
    {
        var qTokens = Tokenize(query);
        if (qTokens.Count == 0)
        {
            return [];
        }

        var scores = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var qt in qTokens)
        {
            if (!_postings.TryGetValue(qt, out var bucket))
            {
                continue;
            }
            var tokenIdf = _idf.GetValueOrDefault(qt);
            foreach (var posting in bucket)
            {
                var dl = _docLen.GetValueOrDefault(posting.Key, (int)_avgDocLen);
                var numerator = posting.Tf * (K1 + 1f);
                var denominator = posting.Tf + K1 * (1f - B + B * (dl / _avgDocLen));
                var contribution = tokenIdf * (numerator / denominator);
                scores[posting.Key] = scores.GetValueOrDefault(posting.Key) + contribution;
            }
        }

        var hits = new List<Bm25Hit>(scores.Count);
        foreach (var (key, score) in scores)
        {
            if (score < minScore)
            {
                continue;
            }
            hits.Add(new Bm25Hit(key, score));
        }
        hits.Sort(static (a, b) => b.Score.CompareTo(a.Score));
        if (hits.Count > topK)
        {
            hits.RemoveRange(topK, hits.Count - topK);
        }
        return hits;
    }

    /// <summary>
    /// Word-level tokenizer. Splits camelCase + non-alphanumeric, lowercases,
    /// drops tokens shorter than <see cref="TokenLengthFloor"/>.
    /// </summary>
    public static List<string> Tokenize(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var tokens = new List<string>();
        var span = text.AsSpan();
        var start = -1;
        char prev = '\0';

        void Flush(List<string> tokens, ReadOnlySpan<char> span, ref int start, int end)
        {
            if (start >= 0 && end > start)
            {
                if (end - start >= TokenLengthFloor)
                {
                    var slice = span[start..end];
                    Span<char> buf = stackalloc char[slice.Length];
                    for (var i = 0; i < slice.Length; i++)
                    {
                        buf[i] = char.ToLowerInvariant(slice[i]);
                    }
                    tokens.Add(new string(buf));
                }
                start = -1;
            }
        }

        for (var i = 0; i < span.Length; i++)
        {
            var ch = span[i];
            var isAlnum = char.IsLetterOrDigit(ch);
            if (!isAlnum)
            {
                Flush(tokens, span, ref start, i);
                prev = ch;
                continue;
            }

            // camelCase boundary: lower/digit → Upper
            if (start >= 0 && char.IsUpper(ch)
                && (char.IsLower(prev) || char.IsDigit(prev)))
            {
                Flush(tokens, span, ref start, i);
            }
            // ACRONYM boundary: Upper Upper Lower → split before second Upper
            else if (start >= 0 && char.IsUpper(prev) && char.IsUpper(ch)
                && i + 1 < span.Length && char.IsLower(span[i + 1]))
            {
                Flush(tokens, span, ref start, i);
            }

            if (start < 0)
            {
                start = i;
            }
            prev = ch;
        }
        Flush(tokens, span, ref start, span.Length);
        return tokens;
    }

    public readonly record struct Posting(string Key, int Tf);
}

internal readonly record struct Bm25Hit(string Key, float Score);
