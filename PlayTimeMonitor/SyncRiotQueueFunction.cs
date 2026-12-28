using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace PlayTimeMonitor.Functions;

public class SyncRiotQueueFunction
{
    private readonly SyncRiotService _riotService;
    private readonly ILogger<SyncRiotQueueFunction> _logger;

    public SyncRiotQueueFunction(
        SyncRiotService riotService,
        ILogger<SyncRiotQueueFunction> logger)
    {
        _riotService = riotService;
        _logger = logger;
    }

    [Function("SyncRiotQueue")]
    public async Task Run(
        [QueueTrigger("sync-riot", Connection = "AzureWebJobsStorage")]
        string message)
    {
        _logger.LogInformation("Riot synchronization started.");
        int count = await _riotService.SyncAsync();

        _logger.LogInformation("Riot synchronization completed. Records: {Count}.", count);
    }
}