using Validation.Modules.Outbox;

namespace Validation.Orchestration;

public sealed record OutboxDispatchOptions(int BatchSize, TimeSpan Lease, int MaximumAttempts, TimeSpan BaseBackoff);
public sealed record OutboxDispatchResult(int Claimed, int Published, int PublishFailures, int Completed);

// Spike dispatcher for one polling iteration. The caller/host controls the polling cadence.
public sealed class OutboxDispatcher(
    IOutboxStore store,
    IOutboxPublisher publisher,
    TimeProvider clock,
    OutboxDispatchOptions options,
    IOutboxCrashHook crashHook)
{
    public async Task<OutboxDispatchResult> DispatchOnceAsync(CancellationToken cancellationToken = default)
    {
        var claims = await store.ClaimDueAsync(options.BatchSize, clock.GetUtcNow(), options.Lease,
            options.MaximumAttempts, cancellationToken);
        var published = 0;
        var failures = 0;
        var completed = 0;
        foreach (var claim in claims)
        {
            // A thrown hook simulates abrupt process loss: no completion/failure marker is written.
            await crashHook.AfterClaimAsync(claim, cancellationToken);
            try
            {
                await publisher.PublishAsync(claim, cancellationToken);
                published++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                failures++;
                await store.FailAsync(claim, clock.GetUtcNow(), options.BaseBackoff, options.MaximumAttempts,
                    error.Message, cancellationToken);
                continue;
            }

            await crashHook.AfterPublishBeforeCompleteAsync(claim, cancellationToken);
            if (await store.CompleteAsync(claim.EventId, claim.ClaimToken, cancellationToken)) completed++;
        }
        return new OutboxDispatchResult(claims.Count, published, failures, completed);
    }
}
