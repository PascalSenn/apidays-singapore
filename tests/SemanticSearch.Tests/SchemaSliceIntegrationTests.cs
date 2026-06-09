using HotChocolate.Language;
using HotChocolate.SemanticSearch;
using Xunit;

namespace SemanticSearch.Tests;

[Trait("Category", "Integration")]
public class SchemaSliceIntegrationTests
{
    private const string SkipMessage =
        "Embedding cache miss. Set OPENAI_API_KEY and re-run to populate embeddings.cache.json.";

    public static IEnumerable<object[]> SingaporeCases()
    {
        yield return new object[]
        {
            "show me dengue clusters",
            new[] { "Query.allDengueClusters", "Query.areas", "Query.areaByName" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "what schools are available in singapore",
            new[] { "Query.allSchools", "Query.areaByName", "Query.areas" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "list the available hawker centres",
            new[] { "Query.allHawkerCentres", "Query.areas", "Query.areaByName" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "find clinics near me",
            new[] { "Query.allClinics", "Query.areas", "Query.areaByName" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "what is the four day weather forecast",
            new[] { "Query.fourDayForecast", "Query.regionByName", "Query.regions" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "how many taxis are available",
            new[] { "Query.totalAvailableTaxis", "Query.areaByName", "Query.areas" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "what is the uv index right now",
            new[] { "Query.uvIndex", "Query.regions", "Query.regionByName" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "what is the total population of singapore",
            new[] { "Query.totalPopulation", "Query.areaByName", "Query.areas" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "show me traffic cameras",
            new[] { "Query.trafficCameras", "Query.areaByName", "Query.areas" },
            Array.Empty<string>(),
        };
        yield return new object[]
        {
            "what's the weather like in the central area",
            new[] { "Query.areaByName", "Query.regionByName", "Query.regions" },
            Array.Empty<string>(),
        };
    }

    [SkippableTheory]
    [MemberData(nameof(SingaporeCases))]
    public async Task SliceAsync_Should_IncludeRelevantRootFields_When_QueriedWithNaturalLanguage(
        string query,
        string[] expectedAnyOf,
        string[] mustExclude)
    {
        var (snapshot, embedding) = await TryBuildSliceContextAsync("singapore.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);

        Assert.Equal("sliced", result.Mode);
        Assert.NotEmpty(result.Sdl);
        var reparsed = Utf8GraphQLParser.Parse(result.Sdl);
        Assert.NotNull(reparsed);

        Assert.True(
            expectedAnyOf.Any(e => result.Sdl.Contains(e.Split('.')[1], StringComparison.Ordinal)),
            $"Slice for '{query}' missed all expected root fields ({string.Join(",", expectedAnyOf)}).");

        foreach (var excluded in mustExclude)
        {
            Assert.DoesNotContain(excluded, result.Sdl, StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    public async Task PureKnn_Should_ProduceTightSlice_When_QueryIsFocused()
    {
        // Regression guard for the coordinate-driven renderer + scalar-anchor
        // closure fix, exercised via the pure-kNN baseline at small K.
        const string query = "show me dengue clusters";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("singapore.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var selection = PureKnnSliceStrategy.Run(snapshot!, embedding!.Value, new KnnSliceConfig { K = 8 });
        var rewriter = new SchemaSliceRewriter(
            selection.SelectedCoordinates,
            snapshot!.QueryRoot,
            snapshot.MutationRoot,
            snapshot.SubscriptionRoot);
        var sdl = rewriter.Rewrite(snapshot.ParsedDocument.Value).ToString(true);

        // The slice must be a small fraction of the 27-type schema — the renderer
        // must render only selected coordinates, not transitively pull in every
        // type reachable from the root.
        var typeCount = System.Text.RegularExpressions.Regex
            .Matches(sdl, @"(?m)^(type|input|enum|interface|union|scalar)\s")
            .Count;
        Assert.InRange(typeCount, 1, 10);

        // The relevant domain is present...
        Assert.Contains("type DengueCluster", sdl, StringComparison.Ordinal);
        // ...and entirely unrelated domains do not bleed in (the closure must not
        // anchor on scalar return types and drag in every Int/String field).
        Assert.DoesNotContain("type TrafficCamera", sdl, StringComparison.Ordinal);
        Assert.DoesNotContain("type HawkerCentre", sdl, StringComparison.Ordinal);
        Assert.DoesNotContain("type School", sdl, StringComparison.Ordinal);
        Assert.DoesNotContain("type Clinic", sdl, StringComparison.Ordinal);
        Assert.DoesNotContain("totalPopulation", sdl, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task SliceAsync_Should_IncludeBothSchoolsAndCarparks_When_QueryHasMultipleEntities()
    {
        const string query = "show me the closest school and the closest car park near Singapore";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("singapore.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);
        Assert.Equal("sliced", result.Mode);

        var hasSchools = result.Sdl.Contains("School", StringComparison.Ordinal)
            || result.Sdl.Contains("allSchools", StringComparison.Ordinal);
        var hasCarparks = result.Sdl.Contains("Carpark", StringComparison.Ordinal)
            || result.Sdl.Contains("carparks", StringComparison.Ordinal);
        Assert.True(hasSchools, "Slice did not mention any school-related type.");
        Assert.True(hasCarparks, "Slice did not mention any carpark-related type.");
    }

    [SkippableFact]
    public async Task SliceAsync_Should_IncludeAreaByName_When_QueryAsksAboutACentralArea()
    {
        const string query = "what's the weather like in the central area";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("singapore.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);
        Assert.Equal("sliced", result.Mode);

        var hasEntry = result.Sdl.Contains("areaByName", StringComparison.Ordinal)
            || result.Sdl.Contains("regionByName", StringComparison.Ordinal);
        Assert.True(hasEntry, "Expected an area/region entry-point field in the slice.");
    }

    [SkippableFact]
    public async Task SliceAsync_Should_KeepWeakFieldsViaParentCosFloor_When_TypeIsRelevant()
    {
        const string query = "list the dengue clusters and their case counts";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("singapore.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);
        Assert.Equal("sliced", result.Mode);
        Assert.Contains("DengueCluster", result.Sdl, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task SliceAsync_Should_RespectCustomRootTypeNames_When_SchemaUsesQueryRoot()
    {
        const string query = "find recent posts";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("non-default-roots.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);
        Assert.Equal("sliced", result.Mode);
        Assert.DoesNotContain("WriteAPI", result.Sdl, StringComparison.Ordinal);
        Assert.DoesNotContain("createUser", result.Sdl, StringComparison.Ordinal);
        Assert.Contains("QueryRoot", result.Sdl, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task SliceAsync_Should_UnwrapConnectionWrappers_When_QueryTargetsWrappedType()
    {
        const string query = "list user pull requests";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("connection-wrapper.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);
        Assert.Equal("sliced", result.Mode);
        Assert.Contains("PullRequest", result.Sdl, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task SliceAsync_Should_BeReachableFromRoot_When_AnyCoordIsPicked()
    {
        const string query = "what schools are in the central area";
        var (snapshot, embedding) = await TryBuildSliceContextAsync("singapore.graphqls", query);
        Skip.If(snapshot is null || embedding is null, SkipMessage);

        var result = SchemaSliceProvider.SliceWithSnapshot(snapshot!, query, embedding!.Value);
        Assert.Equal("sliced", result.Mode);
        var doc = Utf8GraphQLParser.Parse(result.Sdl);
        var hasQuery = doc.Definitions.OfType<ObjectTypeDefinitionNode>()
            .Any(o => o.Name.Value == "Query");
        Assert.True(hasQuery, "Slice must contain the Query root type.");
    }

    private static async Task<(SchemaSliceIndexSnapshot? Snapshot, ReadOnlyMemory<float>? Embedding)>
        TryBuildSliceContextAsync(string fixture, string query)
    {
        var sdl = IntegrationTestContext.ReadFixture(fixture);
        var generator = IntegrationTestContext.CreateEmbeddingGenerator();
        SchemaSliceIndexSnapshot? snapshot;
        try
        {
            snapshot = await SchemaSnapshotBuilder.BuildAsync(sdl, generator);
        }
        catch (EmbeddingCacheMissException)
        {
            return (null, null);
        }
        try
        {
            var emb = await generator.GenerateAsync(new[] { query });
            return (snapshot, emb[0].Vector);
        }
        catch (EmbeddingCacheMissException)
        {
            return (snapshot, null);
        }
    }
}
