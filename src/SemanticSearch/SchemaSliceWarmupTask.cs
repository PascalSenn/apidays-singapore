using HotChocolate.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HotChocolate.SemanticSearch;

internal sealed class SchemaSliceWarmupTask(
    SchemaSliceProvider provider,
    IOptionsMonitor<SchemaSliceOptions> optionsMonitor,
    ILogger<SchemaSliceWarmupTask> logger) : IRequestExecutorWarmupTask
{
    public bool ApplyOnlyOnStartup => false;

    public async Task WarmupAsync(IRequestExecutor executor, CancellationToken ct)
    {
        var options = optionsMonitor.CurrentValue;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(options.WarmupTimeout);

        try
        {
            await provider
                .EnsureIndexAsync(executor.Schema, timeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (options.FailExecutorOnWarmupError)
            {
                throw;
            }

            logger.LogError(
                ex,
                "Schema slice warmup failed. Slice endpoint will return full SDL until next warmup.");
        }
    }
}
