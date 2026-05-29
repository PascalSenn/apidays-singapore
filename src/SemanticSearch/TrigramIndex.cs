using System.Collections.Frozen;

namespace HotChocolate.SemanticSearch;

/// <summary>
/// In-memory anchored-trigram inverted index over identifier tokens.
/// Mirrors the TypeScript reference at lib/explore/trigram.ts.
///
/// Each token is padded with anchors (e.g. <c>"stars" → "^stars$"</c>) and
/// decomposed into character trigrams. Per-trigram postings carry weight
/// <c>tokenNorm * idf</c> where <c>tokenNorm = 1 / sqrt(numTrigrams)</c>.
/// </summary>
internal sealed class TrigramIndex
{
    public const int TokenLengthFloor = 3;
    public const int PostingsListCap = 800;

    private readonly FrozenDictionary<string, Posting[]> _postings;
    private readonly FrozenDictionary<string, float> _idf;
    private readonly int _docCount;

    private TrigramIndex(
        FrozenDictionary<string, Posting[]> postings,
        FrozenDictionary<string, float> idf,
        int docCount)
    {
        _postings = postings;
        _idf = idf;
        _docCount = docCount;
    }

    public int DocumentCount => _docCount;

    /// <summary>
    /// Build a trigram index from a sequence of (key, tokens) pairs.
    /// Tokens are caller-tokenized (so callers control camelCase / identifier
    /// extraction rules).
    /// </summary>
    public static TrigramIndex Build(
        IEnumerable<KeyValuePair<string, IReadOnlyCollection<string>>> docs)
    {
        if (docs is null)
        {
            throw new ArgumentNullException(nameof(docs));
        }

        var rawPostings = new Dictionary<string, Dictionary<string, float>>(StringComparer.Ordinal);
        var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        var docCount = 0;

        foreach (var (key, tokens) in docs)
        {
            docCount++;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                if (token.Length < TokenLengthFloor)
                {
                    continue;
                }
                var tris = TokenTrigrams(token);
                if (tris.Count == 0)
                {
                    continue;
                }
                var tokenNorm = 1f / MathF.Sqrt(tris.Count);
                foreach (var tri in tris)
                {
                    if (!rawPostings.TryGetValue(tri, out var bucket))
                    {
                        bucket = new Dictionary<string, float>(StringComparer.Ordinal);
                        rawPostings[tri] = bucket;
                    }
                    bucket[key] = bucket.GetValueOrDefault(key) + tokenNorm;
                    if (seen.Add(tri))
                    {
                        docFreq[tri] = docFreq.GetValueOrDefault(tri) + 1;
                    }
                }
            }
        }

        var postings = new Dictionary<string, Posting[]>(StringComparer.Ordinal);
        var idf = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (tri, bucket) in rawPostings)
        {
            var df = docFreq.GetValueOrDefault(tri, 1);
            var idfVal = (float)Math.Log(1.0 + (double)docCount / (1.0 + df));
            idf[tri] = idfVal;
            var ordered = bucket
                .Select(kvp => new Posting(kvp.Key, kvp.Value * idfVal))
                .OrderByDescending(p => p.Weight)
                .Take(PostingsListCap)
                .ToArray();
            postings[tri] = ordered;
        }

        return new TrigramIndex(
            postings.ToFrozenDictionary(StringComparer.Ordinal),
            idf.ToFrozenDictionary(StringComparer.Ordinal),
            docCount);
    }

    public List<TrigramHit> Search(string query, int topK = 50, float minScore = 0f)
    {
        var qTokens = QueryTokens(query);
        if (qTokens.Count == 0)
        {
            return [];
        }

        var coordScore = new Dictionary<string, (float Score, int Matches)>(StringComparer.Ordinal);
        foreach (var token in qTokens)
        {
            var tris = TokenTrigrams(token);
            if (tris.Count == 0)
            {
                continue;
            }
            var tokenNorm = 1f / MathF.Sqrt(tris.Count);
            foreach (var tri in tris)
            {
                if (!_postings.TryGetValue(tri, out var bucket))
                {
                    continue;
                }
                var triIdf = _idf.GetValueOrDefault(tri);
                var triScore = tokenNorm * triIdf;
                foreach (var entry in bucket)
                {
                    var inc = entry.Weight * triScore;
                    if (coordScore.TryGetValue(entry.Key, out var cur))
                    {
                        coordScore[entry.Key] = (cur.Score + inc, cur.Matches + 1);
                    }
                    else
                    {
                        coordScore[entry.Key] = (inc, 1);
                    }
                }
            }
        }

        var hits = new List<TrigramHit>(coordScore.Count);
        foreach (var (key, info) in coordScore)
        {
            if (info.Score < minScore)
            {
                continue;
            }
            hits.Add(new TrigramHit(key, info.Score, info.Matches));
        }
        hits.Sort(static (a, b) => b.Score.CompareTo(a.Score));
        if (hits.Count > topK)
        {
            hits.RemoveRange(topK, hits.Count - topK);
        }
        return hits;
    }

    /// <summary>
    /// Decompose a token into anchored character trigrams (e.g. "go" → "^go$").
    /// </summary>
    public static List<string> TokenTrigrams(string token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return [];
        }
        var padded = "^" + token + "$";
        if (padded.Length < 3)
        {
            return [padded];
        }
        var result = new List<string>(padded.Length - 2);
        for (var i = 0; i <= padded.Length - 3; i++)
        {
            result.Add(padded.Substring(i, 3));
        }
        return result;
    }

    /// <summary>
    /// Same tokenization as BM25 (camelCase aware) but with a length floor of 3
    /// to drop short noise tokens.
    /// </summary>
    public static HashSet<string> QueryTokens(string query)
    {
        var bag = Bm25Index.Tokenize(query);
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in bag)
        {
            if (t.Length >= TokenLengthFloor)
            {
                set.Add(t);
            }
        }
        return set;
    }

    public readonly record struct Posting(string Key, float Weight);
}

internal readonly record struct TrigramHit(string Key, float Score, int Matches);
