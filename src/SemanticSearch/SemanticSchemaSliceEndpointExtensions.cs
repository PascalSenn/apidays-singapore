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
                var slicer = ctx.RequestServices.GetService<SchemaSliceProvider>();

                if (string.IsNullOrWhiteSpace(q) || slicer is null)
                {
                    ctx.Response.Headers["X-Schema-Slice-Mode"] = slicer is null ? "disabled" : "full";
                    ctx.Response.Headers["Access-Control-Expose-Headers"] =
                        "X-Schema-Slice-Mode,X-Schema-Slice-Roots,X-Schema-Slice-Hits";
                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    await ctx.Response.WriteAsync(executor.Schema.ToString(), ct);
                    return;
                }

                try
                {
                    var result = await slicer.SliceAsync(executor.Schema, q, ct);
                    ctx.Response.Headers["X-Schema-Slice-Mode"] = result.Mode;
                    ctx.Response.Headers["X-Schema-Slice-Roots"] = string.Join(",", result.Roots);
                    ctx.Response.Headers["X-Schema-Slice-Hits"] = result.HitCount.ToString();
                    ctx.Response.Headers["Access-Control-Expose-Headers"] =
                        "X-Schema-Slice-Mode,X-Schema-Slice-Roots,X-Schema-Slice-Hits";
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
}
