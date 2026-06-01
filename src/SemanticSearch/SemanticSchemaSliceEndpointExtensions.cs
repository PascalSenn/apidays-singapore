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
                var q = ctx.Request.Query["q"].ToString();
                var minScoreRaw = ctx.Request.Query["min_score"].ToString();
                float? minScore = float.TryParse(minScoreRaw, System.Globalization.CultureInfo.InvariantCulture, out var ms) ? ms : null;
                var budgetRaw = ctx.Request.Query["budget"].ToString();
                int? budget = int.TryParse(budgetRaw, System.Globalization.CultureInfo.InvariantCulture, out var b) && b > 0 ? b : null;
                var descriptionsRaw = ctx.Request.Query["descriptions"].ToString();
                var includeDescriptions = descriptionsRaw == "1"
                    || string.Equals(descriptionsRaw, "true", StringComparison.OrdinalIgnoreCase);
                var slicer = ctx.RequestServices.GetService<SchemaSliceProvider>();

                if (string.IsNullOrWhiteSpace(q) || slicer is null)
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
                    var result = await slicer.SliceAsync(executor.Schema, q, ct, minScore, budget, includeDescriptions);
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

        return endpoints;
    }

    private static string RenderDiagnostics(SliceResult result)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# mode={result.Mode}  hits={result.HitCount}  roots={result.Roots.Count}");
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
            sb.AppendLine("## variants (anchor / typeCos / score / picks / coords / used / decision / jaccard)");
            foreach (var v in d.Variants)
            {
                sb.AppendLine(
                    $"  {v.Anchor,-28} typeCos={v.AnchorTypeCos:F3} rrf={v.AnchorRrfScore:F3} score={v.Score:F3} picks={v.NumPicked,2} coords={v.CoordCount,3} used={v.UsedTokens,5:F1}  {v.MergeDecision}  jaccard={v.JaccardWithMerged:F2}");
            }
            sb.AppendLine();
            sb.AppendLine("## per-variant picks");
            foreach (var v in d.Variants)
            {
                if (v.Picks.Count == 0)
                {
                    continue;
                }
                sb.AppendLine($"  [{v.Anchor}] ({v.MergeDecision})");
                foreach (var p in v.Picks)
                {
                    sb.AppendLine($"    {p.Coord,-40} score={p.Score:F3}  cost={p.Cost,5:F1}  eff={p.Efficiency:F3}  {p.Decision}");
                }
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
