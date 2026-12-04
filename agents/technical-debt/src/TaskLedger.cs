namespace AgentForge.TechnicalDebt;

internal sealed class TaskLedger(ITaskStore store, TimeProvider clock)
{
    private const int MaxAttempts = 2;
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RunDuration = TimeSpan.FromMinutes(3);

    internal async Task<InvestigationTask?> SubmitAsync(Guid id, Guid owner, CancellationToken cancellationToken)
    {
        var task = new InvestigationTask(id, owner, InvestigationStatus.Pending, 0, clock.GetUtcNow());
        if (await store.CreateAsync(task, cancellationToken))
        {
            return task;
        }

        return await GetAsync(id, owner, cancellationToken);
    }

    internal async Task<InvestigationTask?> GetAsync(Guid id, Guid owner, CancellationToken cancellationToken)
    {
        var current = await store.ReadAsync(id, cancellationToken);
        return current?.Task.Owner == owner ? current.Task : null;
    }

    internal async Task<InvestigationTask?> CancelAsync(Guid id, Guid owner, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var current = await store.ReadAsync(id, cancellationToken);
            if (current is null || current.Task.Owner != owner)
            {
                return null;
            }

            if (current.Task.Status is not (InvestigationStatus.Pending or InvestigationStatus.Running))
            {
                return current.Task;
            }

            var cancelled = current.Task with { Status = InvestigationStatus.Cancelled, LeaseUntil = null };
            if (await store.ReplaceAsync(current, cancelled, cancellationToken))
            {
                return cancelled;
            }
        }

        throw new InvalidOperationException("Concurrent cancellation updates exceeded the retry budget.");
    }

    internal async Task<bool> RunNextAsync(Func<CancellationToken, Task<FixtureResult>> investigate, CancellationToken stoppingToken)
    {
        await foreach (var snapshot in store.ListAsync(stoppingToken))
        {
            var now = clock.GetUtcNow();
            var task = snapshot.Task;
            if (task.Status != InvestigationStatus.Pending
                && !(task.Status == InvestigationStatus.Running && task.LeaseUntil <= now))
            {
                continue;
            }

            if (task.Attempt >= MaxAttempts)
            {
                await store.ReplaceAsync(snapshot, task with
                {
                    Status = InvestigationStatus.Failed,
                    LeaseUntil = null,
                    Failure = "RecoveryAttemptsExhausted"
                }, stoppingToken);
                continue;
            }

            var claimed = task with { Status = InvestigationStatus.Running, Attempt = task.Attempt + 1, LeaseUntil = now + LeaseDuration };
            if (!await store.ReplaceAsync(snapshot, claimed, stoppingToken))
            {
                continue;
            }

            var fence = await store.ReadAsync(task.Id, stoppingToken);
            if (fence is null || fence.Task != claimed)
            {
                continue;
            }

            await ExecuteAsync(fence, investigate, stoppingToken);
            return true;
        }

        return false;
    }

    private async Task ExecuteAsync(TaskSnapshot fence, Func<CancellationToken, Task<FixtureResult>> investigate, CancellationToken stoppingToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        deadline.CancelAfter(RunDuration);
        InvestigationTask outcome;
        try
        {
            var result = await investigate(deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            outcome = fence.Task with { Status = InvestigationStatus.Completed, Result = result, LeaseUntil = null };
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            throw; // Leave the lease to expire. A new worker can recover the task.
        }
        catch (Exception)
        {
            // Do not store exception details, which may contain model output or credentials.
            outcome = fence.Task with { Status = InvestigationStatus.Failed, Failure = "InvestigationFailed", LeaseUntil = null };
        }

        stoppingToken.ThrowIfCancellationRequested();
        if (fence.Task.LeaseUntil > clock.GetUtcNow())
        {
            // If cancellation or another worker changed the record, never overwrite its state.
            await store.ReplaceAsync(fence, outcome, stoppingToken);
        }
    }
}
