using System.ClientModel;
using Microsoft.Extensions.AI;
using OpenAI;

namespace SemanticSearch.Tests;

/// <summary>
/// Shared test scaffolding: locates the embeddings cache file, wires an
/// optional OpenAI fallback when <c>OPENAI_API_KEY</c> is set, and exposes a
/// helper to skip tests cleanly when no live embeddings are available.
/// </summary>
internal static class IntegrationTestContext
{
    public const string CacheFileName = "embeddings.cache.json";
    public const string ModelTag = "text-embedding-3-small";
    public const int Dimensions = 1536;

    public static string CachePath { get; } = ResolveCachePath();

    public static RecordingEmbeddingGenerator CreateEmbeddingGenerator()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        IEmbeddingGenerator<string, Embedding<float>>? inner = null;
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            inner = new OpenAIClient(new ApiKeyCredential(apiKey))
                .GetEmbeddingClient(ModelTag)
                .AsIEmbeddingGenerator(Dimensions);
        }
        return new RecordingEmbeddingGenerator(ModelTag, CachePath, inner);
    }

    public static string ReadFixture(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
        return File.ReadAllText(path);
    }

    private static string ResolveCachePath()
    {
        // Prefer the source-tree cache file so committing it ships fixture
        // embeddings; fall back to the build output directory if running
        // outside the workspace.
        var sourceDir = LocateSourceDir();
        if (sourceDir is not null)
        {
            return Path.Combine(sourceDir, CacheFileName);
        }
        return Path.Combine(AppContext.BaseDirectory, CacheFileName);
    }

    private static string? LocateSourceDir()
    {
        // Walk up from AppContext.BaseDirectory until we find a folder
        // containing this test project's .csproj.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SemanticSearch.Tests.csproj")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return null;
    }
}
