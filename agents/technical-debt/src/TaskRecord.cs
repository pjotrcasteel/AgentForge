namespace AgentForge.TechnicalDebt;

internal enum InvestigationStatus
{
    Pending,
    Running,
    Completed,
    Cancelled,
    Failed
}

internal sealed record InvestigationTask(
    Guid Id,
    Guid Owner,
    InvestigationStatus Status,
    int Attempt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LeaseUntil = null,
    FixtureResult? Result = null,
    string? Failure = null);

internal sealed record TaskSnapshot(InvestigationTask Task, string Version);

internal interface ITaskStore
{
    Task<bool> CreateAsync(InvestigationTask task, CancellationToken cancellationToken);
    Task<TaskSnapshot?> ReadAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> ReplaceAsync(TaskSnapshot expected, InvestigationTask task, CancellationToken cancellationToken);
    IAsyncEnumerable<TaskSnapshot> ListAsync(CancellationToken cancellationToken);
}
