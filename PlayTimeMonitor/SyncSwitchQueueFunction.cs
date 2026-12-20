using System;
using Azure.Storage.Queues.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace PlayTimeMonitor.Functions;

public class SyncSwitchQueueFunction
{
    private readonly SwitchSyncService _service;
    private readonly ILogger<SyncSwitchQueueFunction> _logger;

    public SyncSwitchQueueFunction(
        SwitchSyncService service,
        ILogger<SyncSwitchQueueFunction> logger)
    {
        _service = service;
        _logger = logger;
    }

    [Function("SyncSwitchQueue")]
    public async Task Run(
        [QueueTrigger("sync-switch", Connection = "AzureWebJobsStorage")]
        string message)
    {
        _logger.LogInformation("Switch synchronization started.");

        int count = await _service.SyncAsync();

        _logger.LogInformation(
            "Switch synchronization completed successfully. Records: {Count}.",
            count);
    }
}