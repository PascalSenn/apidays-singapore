using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace SemanticSearch.Tests;

/// <summary>
/// Embedding generator that persists every (model, text) → vector pair to a
/// JSON file on disk. On cache hit it returns the stored vector synchronously;
/// on miss it falls back to an inner generator (typically OpenAI) when
/// <see cref="OpenAIEnabled"/> is true, else throws
/// <see cref="EmbeddingCacheMissException"/>.
/// </summary>
internal sealed class RecordingEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly string _modelTag;
    private readonly string _cachePath;
    private readonly IEmbeddingGenerator<string, Embedding<float>>? _inner;
    private readonly Dictionary<string, float[]> _cache;
    private readonly object _gate = new();
    private bool _dirty;

    public RecordingEmbeddingGenerator(
        string modelTag,
        string cachePath,
        IEmbeddingGenerator<string, Embedding<float>>? inner)
    {
        _modelTag = modelTag;
        _cachePath = cachePath;
        _inner = inner;
        _cache = LoadCache(cachePath);
    }

    public bool OpenAIEnabled => _inner is not null;

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var inputs = values.ToList();
        var hits = new Embedding<float>?[inputs.Count];
        var missingIndices = new List<int>();

        lock (_gate)
        {
            for (var i = 0; i < inputs.Count; i++)
            {
                if (_cache.TryGetValue(Key(inputs[i]), out var vec))
                {
                    hits[i] = new Embedding<float>(vec);
                }
                else
                {
                    missingIndices.Add(i);
                }
            }
        }

        if (missingIndices.Count == 0)
        {
            return Task.FromResult(BuildResult(hits));
        }

        if (_inner is null)
        {
            var preview = inputs[missingIndices[0]];
            if (preview.Length > 80)
            {
                preview = preview[..80] + "…";
            }
            throw new EmbeddingCacheMissException(
                $"Embedding cache miss for {missingIndices.Count} text(s). " +
                $"Example missing text: \"{preview}\". " +
                "Set OPENAI_API_KEY and re-run to populate embeddings.cache.json.");
        }

        return InvokeInnerAsync(inputs, hits, missingIndices, options, cancellationToken);
    }

    private async Task<GeneratedEmbeddings<Embedding<float>>> InvokeInnerAsync(
        List<string> inputs,
        Embedding<float>?[] hits,
        List<int> missingIndices,
        EmbeddingGenerationOptions? options,
        CancellationToken ct)
    {
        var missingTexts = missingIndices.Select(i => inputs[i]).ToList();
        var generated = await _inner!.GenerateAsync(missingTexts, options, ct).ConfigureAwait(false);
        lock (_gate)
        {
            for (var i = 0; i < missingIndices.Count; i++)
            {
                var idx = missingIndices[i];
                var vec = generated[i].Vector.ToArray();
                hits[idx] = new Embedding<float>(vec);
                _cache[Key(inputs[idx])] = vec;
                _dirty = true;
            }
            PersistInternal();
        }
        return BuildResult(hits);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => _inner?.GetService(serviceType, serviceKey);

    public void Dispose()
    {
        _inner?.Dispose();
        Persist();
    }

    public void Persist()
    {
        lock (_gate)
        {
            PersistInternal();
        }
    }

    private void PersistInternal()
    {
        if (!_dirty)
        {
            return;
        }
        var payload = new CachePayload
        {
            Entries = _cache.Select(kvp => new CacheEntry
            {
                Key = kvp.Key,
                Vector = kvp.Value,
            }).OrderBy(e => e.Key, StringComparer.Ordinal).ToList(),
        };
        var dir = System.IO.Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        File.WriteAllText(
            _cachePath,
            JsonSerializer.Serialize(payload, JsonOpts),
            Encoding.UTF8);
        _dirty = false;
    }

    private string Key(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(_modelTag + "\n" + text));
        return Convert.ToHexString(bytes);
    }

    private static Dictionary<string, float[]> LoadCache(string cachePath)
    {
        if (!File.Exists(cachePath))
        {
            return new Dictionary<string, float[]>(StringComparer.Ordinal);
        }
        try
        {
            var text = File.ReadAllText(cachePath, Encoding.UTF8);
            var payload = JsonSerializer.Deserialize<CachePayload>(text, JsonOpts);
            if (payload?.Entries is null)
            {
                return new Dictionary<string, float[]>(StringComparer.Ordinal);
            }
            var dict = new Dictionary<string, float[]>(StringComparer.Ordinal);
            foreach (var entry in payload.Entries)
            {
                if (entry.Key is not null && entry.Vector is not null)
                {
                    dict[entry.Key] = entry.Vector;
                }
            }
            return dict;
        }
        catch (JsonException)
        {
            return new Dictionary<string, float[]>(StringComparer.Ordinal);
        }
    }

    private static GeneratedEmbeddings<Embedding<float>> BuildResult(Embedding<float>?[] hits)
    {
        var list = new List<Embedding<float>>(hits.Length);
        foreach (var h in hits)
        {
            list.Add(h ?? throw new InvalidOperationException("Unfilled embedding slot."));
        }
        return new GeneratedEmbeddings<Embedding<float>>(list);
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class CachePayload
    {
        [JsonPropertyName("entries")]
        public List<CacheEntry>? Entries { get; set; }
    }

    private sealed class CacheEntry
    {
        [JsonPropertyName("key")]
        public string? Key { get; set; }

        [JsonPropertyName("vector")]
        public float[]? Vector { get; set; }
    }
}

internal sealed class EmbeddingCacheMissException : Exception
{
    public EmbeddingCacheMissException(string message) : base(message) { }
}
