using System.Net;
using Azure.Storage.Queues;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Configuration;

public class SupervisorFunction
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<SupervisorFunction> _logger;

    public SupervisorFunction(IConfiguration configuration, ILogger<SupervisorFunction> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    [Function("Supervisor")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post")] HttpRequestData request)
    {
        _logger.LogInformation("Starting Supervisor function.");

        string connectionString = _configuration["AzureWebJobsStorage"]
            ?? throw new InvalidOperationException("Storage connection string is missing.");

        var options = new QueueClientOptions
        {
            MessageEncoding = QueueMessageEncoding.Base64
        };

        _logger.LogInformation("Creating queue client.");

        foreach (string queueName in new[] { "sync-switch", "sync-riot" })
        {
            var queue = new QueueClient(connectionString, queueName, options);

            await queue.CreateIfNotExistsAsync();
            await queue.SendMessageAsync("sync");

            _logger.LogInformation("Synchronization queued: {QueueName}.", queueName);
        }

        var response = request.CreateResponse(HttpStatusCode.Accepted);
        await response.WriteStringAsync("Synchronization queued.");
        return response;
    }
}