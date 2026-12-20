using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace PlayTimeMonitor.Functions
{
    public record PlayRecord(
    string Platform,
    string PlayerId,
    string PlayerName,
    string ExternalId,
    string Title,
    string? ImageUrl,
    DateOnly Date,
    int Minutes);

    public record SwitchFetchResult(
        string SessionToken,
        List<PlayRecord> Records);

    public class SwitchSyncService
    {
        private readonly IConfiguration _configuration;

        public SwitchSyncService(IConfiguration configuration)
        {
            _configuration = configuration;
        }

        public async Task<string> GetTokenAsync()
        {
            string connectionString = _configuration["SqlConnectionString"]
                ?? throw new InvalidOperationException("SQL connection string is missing.");

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();

            const string query = """
            SELECT Token
            FROM dbo.AuthToken
            WHERE Platform = @Platform
            """;

            await using var command = new SqlCommand(query, connection);
            command.Parameters.Add("@Platform", SqlDbType.NVarChar, 20).Value = "switch";

            object? result = await command.ExecuteScalarAsync();

            if (result is not string token || string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("Nintendo session token was not found or is empty.");
            }

            return token;
        }

        public async Task<SwitchFetchResult> RunPythonAsync(string token)
        {
            string pythonPath = _configuration["PythonExePath"]
                ?? throw new InvalidOperationException("Python executable path is missing.");

            string scriptPath = _configuration["PythonScriptPath"]
                ?? throw new InvalidOperationException("Python script path is missing.");

            var startInfo = new ProcessStartInfo(pythonPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            startInfo.ArgumentList.Add(scriptPath);
            startInfo.Environment["NINTENDO_SESSION_TOKEN"] = token;

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Could not start Python.");

            Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
            Task<string> errorTask = process.StandardError.ReadToEndAsync();

            await process.WaitForExitAsync();

            string output = await outputTask;
            string error = await errorTask;

            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"Python failed with exit code {process.ExitCode}. " +
                    "Inspect its error output locally.");
            }

            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

            return JsonSerializer.Deserialize<SwitchFetchResult>(output, options)
                ?? throw new InvalidOperationException("Python returned an empty result.");
        }

        public async Task SaveTokenAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new InvalidOperationException("Returned token is empty.");
            }

            string connectionString = _configuration["SqlConnectionString"]
                ?? throw new InvalidOperationException("SQL connection string is missing.");

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync();

            const string query = """
            UPDATE dbo.AuthToken
            SET Token = @Token, UpdatedAt = SYSUTCDATETIME()
            WHERE Platform = @Platform
            """;

            await using var command = new SqlCommand(query, connection);
            command.Parameters.Add("@Token", SqlDbType.NVarChar, -1).Value = token;
            command.Parameters.Add("@Platform", SqlDbType.NVarChar, 20).Value = "switch";

            int rowsUpdated = await command.ExecuteNonQueryAsync();

            if (rowsUpdated != 1)
            {
                throw new InvalidOperationException("Nintendo token row was not found.");
            }
        }

        public async Task SavePlayLogsAsync(List<PlayRecord> records)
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

        public async Task<int> SyncAsync()
        {
            string token = await GetTokenAsync();
            SwitchFetchResult result = await RunPythonAsync(token);

            await SaveTokenAsync(result.SessionToken);
            await SavePlayLogsAsync(result.Records);

            return result.Records.Count;
        }
    }
}
