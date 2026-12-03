using System.Runtime.CompilerServices;
using Azure.Storage.Blobs;

namespace AgentForge.TechnicalDebt;

internal static class DurableSelfTest
{
    internal static Task RunAsync() => VerifyAsync(new MemoryStore());

    internal static async Task RunStorageAsync(BlobContainerClient container)
    {
        await container.CreateIfNotExistsAsync();
        try
        {
            await VerifyAsync(new BlobTaskStore(container));
        }
        finally
        {
            await container.DeleteIfExistsAsync();
        }
    }

    private static async Task VerifyAsync(ITaskStore store)
    {
        var clock = new TestClock();
        var ledger = new TaskLedger(store, clock);
        var owner = Guid.NewGuid();
        var id = Guid.NewGuid();
        var ct = CancellationToken.None;
        var result = new FixtureResult(1, 2, "Fixture finding", "E1");
        Check((await ledger.SubmitAsync(id, owner, ct))?.Status == InvestigationStatus.Pending);
        Check((await ledger.SubmitAsync(id, owner, ct))?.Attempt == 0);
        Check(await ledger.SubmitAsync(id, Guid.NewGuid(), ct) is null);
        Check(await ledger.GetAsync(id, Guid.NewGuid(), ct) is null);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = ledger.RunNextAsync(async _ =>
        {
            started.SetResult();
            await release.Task;
            return result;
        }, ct);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Check(!await ledger.RunNextAsync(_ => throw new InvalidOperationException("Duplicate claim"), ct));
        release.SetResult();
        Check(await first);
        Check((await ledger.GetAsync(id, owner, ct))?.Result == result);
        Check((await ledger.CancelAsync(id, owner, ct))?.Status == InvestigationStatus.Completed);

        var cancelId = Guid.NewGuid();
        await ledger.SubmitAsync(cancelId, owner, ct);
        Check(await ledger.RunNextAsync(async _ =>
        {
            Check((await ledger.CancelAsync(cancelId, owner, ct))?.Status == InvestigationStatus.Cancelled);
            return result;
        }, ct));
        Check((await ledger.GetAsync(cancelId, owner, ct)) is { Status: InvestigationStatus.Cancelled, Result: null });

        var recoveryId = Guid.NewGuid();
        await store.CreateAsync(new InvestigationTask(recoveryId, owner, InvestigationStatus.Running, 1, clock.GetUtcNow(),
            clock.GetUtcNow().AddMinutes(-1)), ct);
        Check(await ledger.RunNextAsync(_ => Task.FromResult(result), ct));
        Check((await ledger.GetAsync(recoveryId, owner, ct)) is { Status: InvestigationStatus.Completed, Attempt: 2 });

        var exhaustedId = Guid.NewGuid();
        await store.CreateAsync(new InvestigationTask(exhaustedId, owner, InvestigationStatus.Running, 2, clock.GetUtcNow(),
            clock.GetUtcNow().AddMinutes(-1)), ct);
        Check(!await ledger.RunNextAsync(_ => throw new InvalidOperationException("Attempt budget bypassed"), ct));
        Check((await ledger.GetAsync(exhaustedId, owner, ct))?.Failure == "RecoveryAttemptsExhausted");
        Console.WriteLine("Durable task contract checks passed.");
    }

    private static void Check(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("Durable task contract failed.");
        }
    }

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }

    private sealed class MemoryStore : ITaskStore
    {
        private readonly Dictionary<Guid, TaskSnapshot> _tasks = [];
        private readonly object _gate = new();

        public Task<bool> CreateAsync(InvestigationTask task, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_tasks.TryAdd(task.Id, new TaskSnapshot(task, Guid.NewGuid().ToString())));
            }
        }

        public Task<TaskSnapshot?> ReadAsync(Guid id, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_tasks.GetValueOrDefault(id));
            }
        }

        public Task<bool> ReplaceAsync(TaskSnapshot expected, InvestigationTask task, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_tasks.GetValueOrDefault(task.Id)?.Version != expected.Version)
                {
                    return Task.FromResult(false);
                }

                _tasks[task.Id] = new TaskSnapshot(task, Guid.NewGuid().ToString());
                return Task.FromResult(true);
            }
        }

        public async IAsyncEnumerable<TaskSnapshot> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            TaskSnapshot[] snapshots;
            lock (_gate)
            {
                snapshots = _tasks.Values.ToArray();
            }

            foreach (var snapshot in snapshots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return snapshot;
            }

            await Task.CompletedTask;
        }
    }
}
