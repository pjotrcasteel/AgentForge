using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;

namespace TokenBudget.Cloud.Persistence;

/// <summary>Azure SQL-compatible metrics ledger. Schema deployment is separate from application execution.</summary>
public sealed class SqlCloudForecastLedger(string connectionString) : ICloudForecastLedger
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Require encrypted, certificate-validated connections through an explicitly assigned identity.</summary>
    public static SqlCloudForecastLedger ForManagedIdentity(string server, string database, string clientId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentException.ThrowIfNullOrWhiteSpace(database);
        if (!Guid.TryParse(clientId, out _))
        {
            throw new ArgumentException("SQL managed identity client ID must be a GUID.", nameof(clientId));
        }

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = database,
            Authentication = SqlAuthenticationMethod.ActiveDirectoryManagedIdentity,
            UserID = clientId,
            Encrypt = SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = false,
            ConnectTimeout = 10,
            ConnectRetryCount = 0
        };
        return new SqlCloudForecastLedger(builder.ConnectionString);
    }

    /// <inheritdoc />
    public async Task BeginAsync(CloudCaller caller, CloudForecastMetrics forecast, bool reviewRequested, CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT INTO dbo.AbiForecastLedger (TenantId, SubjectId, EstimateId, GeneratedAt, ForecastJson, ReviewState)
            VALUES (@tenant, @subject, @id, @generated, @forecast, @state);
            """;
        await using var connection = new SqlConnection(connectionString);
        await using SqlCommand command = Command(connection, sql, caller, forecast.EstimateId);
        command.Parameters.Add("@generated", SqlDbType.DateTimeOffset).Value = forecast.GeneratedAt;
        command.Parameters.Add("@forecast", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(forecast, JsonOptions);
        command.Parameters.Add("@state", SqlDbType.Int).Value = (int)(reviewRequested ? CloudReviewState.Pending : CloudReviewState.NotRequested);
        await ExecuteWriteAsync(connection, command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task CompleteReviewAsync(CloudCaller caller, Guid estimateId, CloudReviewMetrics review, CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE dbo.AbiForecastLedger
            SET ReviewState = 2, ReviewJson = @review
            WHERE TenantId = @tenant AND SubjectId = @subject AND EstimateId = @id AND ReviewState = 1;
            """;
        await using var connection = new SqlConnection(connectionString);
        await using SqlCommand command = Command(connection, sql, caller, estimateId);
        command.Parameters.Add("@review", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(review, JsonOptions);
        await ExecuteWriteAsync(connection, command, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<CloudForecastEntry?> ReadAsync(CloudCaller caller, Guid estimateId, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT ForecastJson, ReviewState, ReviewJson
            FROM dbo.AbiForecastLedger
            WHERE TenantId = @tenant AND SubjectId = @subject AND EstimateId = @id;
            """;
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await using SqlCommand command = Command(connection, sql, caller, estimateId);
            await connection.OpenAsync(cancellationToken);
            await using SqlDataReader reader = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            CloudForecastMetrics forecast = JsonSerializer.Deserialize<CloudForecastMetrics>(reader.GetString(0), JsonOptions)
                ?? throw new CloudLedgerException("Stored forecast evidence is invalid.");
            CloudReviewMetrics? review = reader.IsDBNull(2) ? null :
                JsonSerializer.Deserialize<CloudReviewMetrics>(reader.GetString(2), JsonOptions);
            return new CloudForecastEntry(forecast, (CloudReviewState)reader.GetInt32(1), review);
        }
        catch (Exception exception) when (exception is SqlException or JsonException or InvalidOperationException)
        {
            throw new CloudLedgerException("Forecast evidence could not be read.", exception);
        }
    }

    private static SqlCommand Command(SqlConnection connection, string sql, CloudCaller caller, Guid estimateId)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (caller.TenantId == Guid.Empty || caller.ObjectId == Guid.Empty || estimateId == Guid.Empty)
        {
            throw new ArgumentException("Tenant, subject and estimate identifiers must be nonempty.");
        }

        var command = new SqlCommand(sql, connection) { CommandTimeout = 10 };
        command.Parameters.Add("@tenant", SqlDbType.UniqueIdentifier).Value = caller.TenantId;
        command.Parameters.Add("@subject", SqlDbType.UniqueIdentifier).Value = caller.ObjectId;
        command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = estimateId;
        return command;
    }

    private static async Task ExecuteWriteAsync(SqlConnection connection, SqlCommand command, CancellationToken cancellationToken)
    {
        try
        {
            await connection.OpenAsync(cancellationToken);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new CloudLedgerException("Forecast evidence write did not affect exactly one permitted row.");
            }
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            throw new CloudLedgerException("Forecast evidence write could not be confirmed.", exception);
        }
    }
}
