using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;

namespace PlayTimeMonitor.Functions;

public abstract class SyncService
{
    private readonly IConfiguration _configuration;

    protected SyncService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    protected async Task SavePlayLogsAsync(List<PlayRecord> records)
    {
        string connectionString = _configuration["SqlConnectionString"]
            ?? throw new InvalidOperationException("SQL connection string is missing.");

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);

        const string query = """
            UPDATE dbo.PlatformGame
            SET Title = @Title,
                ImageUrl = COALESCE(@ImageUrl, ImageUrl)
            WHERE Platform = @Platform AND ExternalId = @ExternalId;

            IF @@ROWCOUNT = 0
            BEGIN
                INSERT INTO dbo.PlatformGame (Platform, ExternalId, Title, ImageUrl)
                VALUES (@Platform, @ExternalId, @Title, @ImageUrl);
            END;

            UPDATE dbo.PlayLog
            SET Minutes = @Minutes
            WHERE Platform = @Platform
                AND PlayerId = @PlayerId
                AND ExternalId = @ExternalId
                AND PlayDate = @PlayDate;

            IF @@ROWCOUNT = 0
            BEGIN
                INSERT INTO dbo.PlayLog
                    (Platform, PlayerId, ExternalId, PlayDate, Minutes)
                VALUES
                    (@Platform, @PlayerId, @ExternalId, @PlayDate, @Minutes);
            END;
            """;

        foreach (PlayRecord record in records)
        {
            if (string.IsNullOrWhiteSpace(record.Platform) || record.Platform.Length > 20 ||
                string.IsNullOrWhiteSpace(record.PlayerId) || record.PlayerId.Length > 128 ||
                string.IsNullOrWhiteSpace(record.ExternalId) || record.ExternalId.Length > 128)
            {
                throw new InvalidOperationException("A record has an invalid identifier.");
            }
            if (string.IsNullOrWhiteSpace(record.Title))
            {
                throw new InvalidOperationException("A record has no game title.");
            }

            await using var command = new SqlCommand(query, connection, transaction);

            command.Parameters.Add("@Platform", SqlDbType.NVarChar, 20).Value = record.Platform;
            command.Parameters.Add("@PlayerId", SqlDbType.NVarChar, 128).Value = record.PlayerId;
            command.Parameters.Add("@ExternalId", SqlDbType.NVarChar, 128).Value = record.ExternalId;
            command.Parameters.Add("@PlayDate", SqlDbType.Date).Value = record.Date.ToDateTime(TimeOnly.MinValue);
            command.Parameters.Add("@Minutes", SqlDbType.Int).Value = record.Minutes;
            command.Parameters.Add("@Title", SqlDbType.NVarChar, -1).Value = record.Title;
            command.Parameters.Add("@ImageUrl", SqlDbType.NVarChar, -1).Value = string.IsNullOrWhiteSpace(record.ImageUrl) ? (object)DBNull.Value : record.ImageUrl;

            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }
}