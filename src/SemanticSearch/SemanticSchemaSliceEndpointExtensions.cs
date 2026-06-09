using HotChocolate;
using HotChocolate.Execution;
using HotChocolate.SemanticSearch;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Builder;

public static class SemanticSchemaSliceEndpointExtensions
{
    public static IEndpointRouteBuilder MapSemanticSchemaSlice(
        this IEndpointRouteBuilder endpoints,
        string pattern = "/graphql/schema")
    {
        endpoints.MapGet(
            pattern,
            async (HttpContext ctx, IRequestExecutorProvider executorProvider, CancellationToken ct) =>
            {
                var executor = await executorProvider.GetExecutorAsync(ISchemaDefinition.DefaultName, ct).ConfigureAwait(false);
                // Multiple ?q= values run as independent cosine searches, unioned
                // into one schema (e.g. ?q=repository+commits&q=pull+request+reviews).
                var queries = ctx.Request.Query["q"]
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s!)
                    .ToList();
                var budgetRaw = ctx.Request.Query["budget"].ToString();
                int? budgetOverride = int.TryParse(budgetRaw, System.Globalization.CultureInfo.InvariantCulture, out var b) && b > 0 ? b : null;
                var descriptionsRaw = ctx.Request.Query["descriptions"].ToString();
                var includeDescriptions = descriptionsRaw == "1"
                    || string.Equals(descriptionsRaw, "true", StringComparison.OrdinalIgnoreCase);
                // Explicit on/off; absent or malformed falls through to the configured default.
                var compactRaw = ctx.Request.Query["compact"].ToString();
                bool? compactOverride =
                    compactRaw is "1" || string.Equals(compactRaw, "true", StringComparison.OrdinalIgnoreCase) ? true
                    : compactRaw is "0" || string.Equals(compactRaw, "false", StringComparison.OrdinalIgnoreCase) ? false
                    : null;
                var slicer = ctx.RequestServices.GetService<SchemaSliceProvider>();

                if (queries.Count == 0 || slicer is null)
                {
                    ctx.Response.Headers["X-Schema-Slice-Mode"] = slicer is null ? "disabled" : "full";
                    ctx.Response.Headers["Access-Control-Expose-Headers"] =
                        "X-Schema-Slice-Mode,X-Schema-Slice-Roots,X-Schema-Slice-Hits";
                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    await ctx.Response.WriteAsync(
                        SchemaDescriptionStripper.ToSdl(executor.Schema, includeDescriptions), ct);
                    return;
                }

                try
                {
                    var result = await slicer.SliceAsync(executor.Schema, queries, ct, includeDescriptions, budgetOverride, compactOverride);
                    ctx.Response.Headers["X-Schema-Slice-Mode"] = result.Mode;
                    ctx.Response.Headers["X-Schema-Slice-Roots"] = string.Join(",", result.Roots);
                    ctx.Response.Headers["X-Schema-Slice-Hits"] = result.HitCount.ToString();
                    ctx.Response.Headers["Access-Control-Expose-Headers"] =
                        "X-Schema-Slice-Mode,X-Schema-Slice-Roots,X-Schema-Slice-Hits";

                    var debug = ctx.Request.Query["debug"].ToString();
                    if (debug == "1" || debug == "true")
                    {
                        ctx.Response.ContentType = "text/plain; charset=utf-8";
                        await ctx.Response.WriteAsync(RenderDiagnostics(result), ct);
                        return;
                    }

                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    await ctx.Response.WriteAsync(result.Sdl, ct);
                }
                catch (SearchQueryTooLargeException)
                {
                    ctx.Response.StatusCode = 400;
                    ctx.Response.ContentType = "text/plain";
                    await ctx.Response.WriteAsync("Query too long", ct);
                }
            });

        // POST the schema you already have (request body) with the same ?q= search
        // queries; the response is the DIFF — only types/fields the slice adds,
        // existing types emitted as `extend type Foo { ... }`.
        endpoints.MapPost(
            pattern,
            async (HttpContext ctx, IRequestExecutorProvider executorProvider, CancellationToken ct) =>
            {
                var executor = await executorProvider.GetExecutorAsync(ISchemaDefinition.DefaultName, ct).ConfigureAwait(false);
                var queries = ctx.Request.Query["q"]
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s!)
                    .ToList();
                var budgetRaw = ctx.Request.Query["budget"].ToString();
                int? budgetOverride = int.TryParse(budgetRaw, System.Globalization.CultureInfo.InvariantCulture, out var pb) && pb > 0 ? pb : null;
                var descriptionsRaw = ctx.Request.Query["descriptions"].ToString();
                var includeDescriptions = descriptionsRaw == "1"
                    || string.Equals(descriptionsRaw, "true", StringComparison.OrdinalIgnoreCase);
                var compactRaw = ctx.Request.Query["compact"].ToString();
                bool? compactOverride =
                    compactRaw is "1" || string.Equals(compactRaw, "true", StringComparison.OrdinalIgnoreCase) ? true
                    : compactRaw is "0" || string.Equals(compactRaw, "false", StringComparison.OrdinalIgnoreCase) ? false
                    : null;
                var slicer = ctx.RequestServices.GetService<SchemaSliceProvider>();

                using var reader = new StreamReader(ctx.Request.Body);
                var existingSdl = await reader.ReadToEndAsync(ct);

                ctx.Response.Headers["Access-Control-Expose-Headers"] =
                    "X-Schema-Slice-Mode,X-Schema-Slice-Roots,X-Schema-Slice-Hits";
                ctx.Response.ContentType = "text/plain; charset=utf-8";

                HotChocolate.Language.DocumentNode existing;
                try
                {
                    existing = string.IsNullOrWhiteSpace(existingSdl)
                        ? new HotChocolate.Language.DocumentNode([])
                        : HotChocolate.Language.Utf8GraphQLParser.Parse(existingSdl);
                }
                catch
                {
                    ctx.Response.StatusCode = 400;
                    await ctx.Response.WriteAsync("Request body is not valid GraphQL SDL", ct);
                    return;
                }

                string sliceSdl;
                if (queries.Count == 0 || slicer is null)
                {
                    ctx.Response.Headers["X-Schema-Slice-Mode"] = slicer is null ? "disabled" : "full";
                    sliceSdl = SchemaDescriptionStripper.ToSdl(executor.Schema, includeDescriptions);
                }
                else
                {
                    try
                    {
                        var result = await slicer.SliceAsync(executor.Schema, queries, ct, includeDescriptions, budgetOverride, compactOverride);
                        ctx.Response.Headers["X-Schema-Slice-Mode"] = result.Mode;
                        ctx.Response.Headers["X-Schema-Slice-Roots"] = string.Join(",", result.Roots);
                        ctx.Response.Headers["X-Schema-Slice-Hits"] = result.HitCount.ToString();
                        sliceSdl = result.Sdl;
                    }
                    catch (SearchQueryTooLargeException)
                    {
                        ctx.Response.StatusCode = 400;
                        await ctx.Response.WriteAsync("Query too long", ct);
                        return;
                    }
                }

                var diff = SchemaSliceDiff.Diff(
                    HotChocolate.Language.Utf8GraphQLParser.Parse(sliceSdl), existing);
                await ctx.Response.WriteAsync(diff.ToString(true), ct);
            });

        return endpoints;
    }

    private static string RenderDiagnostics(SliceResult result)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# mode={result.Mode}  seeds={result.HitCount}  roots={result.Roots.Count}");
        if (result.Diagnostics is { } d)
        {
            sb.AppendLine($"# per-variant budget limit={d.BudgetLimit}");
            sb.AppendLine();
            sb.AppendLine("## top type hits (RRF score)");
            foreach (var h in d.TopTypeHits)
            {
                sb.AppendLine($"  {h.Type,-32} {h.Score:F4}");
            }
            sb.AppendLine();
            sb.AppendLine("## variants (anchor / typeCos / score / picks / coords / decision)");
            foreach (var v in d.Variants)
            {
                sb.AppendLine(
                    $"  {v.Anchor,-28} typeCos={v.AnchorTypeCos:F3} score={v.Score:F3} picks={v.NumPicked,3} coords={v.CoordCount,4}  {v.MergeDecision}");
            }
        }
        sb.AppendLine();
        sb.AppendLine("## selected roots");
        foreach (var r in result.Roots)
        {
            sb.AppendLine($"  {r}");
        }
        return sb.ToString();
    }
}
