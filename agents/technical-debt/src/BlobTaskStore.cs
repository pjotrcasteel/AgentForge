using System.Runtime.CompilerServices;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace AgentForge.TechnicalDebt;

internal sealed class BlobTaskStore(BlobContainerClient container) : ITaskStore
{
    public Task<bool> CreateAsync(InvestigationTask task, CancellationToken cancellationToken) =>
        WriteAsync(task, new BlobRequestConditions { IfNoneMatch = ETag.All }, cancellationToken);

    public async Task<TaskSnapshot?> ReadAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await container.GetBlobClient(Name(id)).DownloadContentAsync(cancellationToken);
            var task = response.Value.Content.ToObjectFromJson<InvestigationTask>()
                ?? throw new InvalidOperationException("Invalid investigation record.");
            if (task.Id != id)
            {
                throw new InvalidOperationException("Investigation record ID mismatch.");
            }

            return new TaskSnapshot(task, response.Value.Details.ETag.ToString());
        }
        catch (RequestFailedException exception) when (exception.Status == 404 && exception.ErrorCode == "BlobNotFound")
        {
            return null;
        }
    }

    public Task<bool> ReplaceAsync(TaskSnapshot expected, InvestigationTask task, CancellationToken cancellationToken)
    {
        if (expected.Task.Id != task.Id || expected.Task.Owner != task.Owner)
        {
            throw new InvalidOperationException("Investigation identity cannot change.");
        }

        return WriteAsync(task, new BlobRequestConditions { IfMatch = new ETag(expected.Version) }, cancellationToken);
    }

    public async IAsyncEnumerable<TaskSnapshot> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var blob in container.GetBlobsAsync(prefix: "tasks/", cancellationToken: cancellationToken))
        {
            if (Guid.TryParseExact(blob.Name["tasks/".Length..], "N", out var id)
                && await ReadAsync(id, cancellationToken) is { } snapshot)
            {
                yield return snapshot;
            }
        }
    }

    private async Task<bool> WriteAsync(InvestigationTask task, BlobRequestConditions conditions, CancellationToken cancellationToken)
    {
        try
        {
            await container.GetBlobClient(Name(task.Id)).UploadAsync(BinaryData.FromObjectAsJson(task),
                new BlobUploadOptions { Conditions = conditions, HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" } },
                cancellationToken);
            return true;
        }
        catch (RequestFailedException exception) when (exception.Status == 412
            || (exception.Status == 409 && exception.ErrorCode == "BlobAlreadyExists"))
        {
            return false;
        }
    }

    private static string Name(Guid id) => $"tasks/{id:N}";
}
