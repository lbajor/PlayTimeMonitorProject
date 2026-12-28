# PlayTimeMonitor

PlayTimeMonitor synchronizes Nintendo Switch and League of Legends play activity into a SQL Server database.

The solution consists of an Azure Functions .NET host and a Python companion process that communicates with Nintendo's parental-control API. Riot activity is fetched directly through the Riot API.

## Projects

- `PlayTimeMonitor/` - Azure Functions .NET worker:
  - exposes an HTTP supervisor function that queues synchronization;
  - consumes messages from the `sync-switch` and `sync-riot` Azure Storage Queues;
  - reads and updates the SQL Server database;
  - starts the Python process for Nintendo data;
  - fetches League of Legends match data from Riot APIs.
- `PlayTimeMonitor.Python/` - Python process that authenticates with Nintendo and returns play records as JSON.

## Requirements

- Windows
- .NET SDK 11.0
- Azure Functions Core Tools
- Python 3.13
- SQL Server
- Access to an Azure Storage account
- A Nintendo session token

## Configuration

Create `PlayTimeMonitor/local.settings.json` for local development. It is ignored by Git and must not be committed.

```json
{
  "IsEncrypted": false,
  "Values": {
    "AzureWebJobsStorage": "<Azure Storage connection string>",
    "FUNCTIONS_WORKER_RUNTIME": "dotnet-isolated",
    "SqlConnectionString": "<SQL Server connection string>",
    "PythonExePath": "<path to Python executable>",
    "PythonScriptPath": "<absolute path to PlayTimeSwitch.py>",
    "RIOT_API_KEY": "<Riot API key>",
    "RIOT_ID_NAME": "<Riot game name>",
    "RIOT_ID_TAG": "<Riot tag without #>",
    "RIOT_REGION": "<europe|americas|asia|sea>",
    "APPLICATIONINSIGHTS_CONNECTION_STRING": "<optional Application Insights connection string>"
  }
}
```

Required settings:

| Setting | Purpose |
| --- | --- |
| `AzureWebJobsStorage` | Azure Storage Queue used for synchronization |
| `FUNCTIONS_WORKER_RUNTIME` | Must be `dotnet-isolated` |
| `SqlConnectionString` | SQL Server connection |
| `PythonExePath` | Python executable used by the .NET process |
| `PythonScriptPath` | Absolute path to `PlayTimeSwitch.py` |
| `RIOT_API_KEY` | Riot API key used to call Account and Match APIs |
| `RIOT_ID_NAME` | Riot game name used to resolve the PUUID |
| `RIOT_ID_TAG` | Riot tag (the leading `#` is optional) |
| `RIOT_REGION` | Account/Match regional routing: `europe`, `americas`, `asia`, or `sea` |

The SQL Server database must provide these tables:

- `dbo.AuthToken`
- `dbo.PlatformGame`
- `dbo.PlayLog`

`dbo.AuthToken` must contain a row where `Platform = 'switch'`. Riot synchronization does not use `dbo.AuthToken`; it uses the Riot settings listed above.

## Python setup

From the repository root:

```powershell
python -m venv .\PlayTimeMonitor.Python\.venv
.\PlayTimeMonitor.Python\.venv\Scripts\Activate.ps1
python -m pip install --upgrade pip
python -m pip install aiohttp pynintendoparental
```

Generate and save a Nintendo session token interactively:

```powershell
.\PlayTimeMonitor.Python\.venv\Scripts\python.exe .\PlayTimeMonitor.Python\PlayTimeSwitch.py --login
```

The command prints a session token. Store it in the `dbo.AuthToken` row for the `switch` platform; do not commit or print it in source control.

## Build

```powershell
dotnet restore .\PlayTimeMonitor\PlayTimeMonitor.slnx
dotnet build .\PlayTimeMonitor\PlayTimeMonitor.slnx
```

Compile-check the Python script:

```powershell
.\PlayTimeMonitor.Python\.venv\Scripts\python.exe -m py_compile .\PlayTimeMonitor.Python\PlayTimeSwitch.py
```

## Run locally

Start the Azure Functions host:

```powershell
cd .\PlayTimeMonitor
dotnet run --project .\PlayTimeMonitor.Functions.csproj
```

The host starts:

- `Supervisor` as `POST http://localhost:7071/api/Supervisor`;
- `SyncSwitchQueue` as a trigger for the `sync-switch` queue;
- `SyncRiotQueue` as a trigger for the `sync-riot` queue.

Queue a synchronization with a function key or while running locally:

```powershell
Invoke-WebRequest -Method Post -Uri 'http://localhost:7071/api/Supervisor'
```

## Synchronization flow

1. `Supervisor` receives an HTTP POST and sends `sync` to both `sync-switch` and `sync-riot` queues.
2. `SyncSwitchQueue` starts `SyncSwitchService`:
   - reads the Nintendo token from SQL Server;
   - passes it to the Python process through `NINTENDO_SESSION_TOKEN`;
   - reads Nintendo records from JSON on standard output;
   - saves the refreshed Nintendo token and play records.
3. `SyncRiotQueue` starts `SyncRiotService`:
   - resolves the configured Riot ID to a PUUID;
   - retrieves League of Legends match IDs for the previous 30 days;
   - sums match durations into daily Europe/Warsaw play minutes;
   - writes play records with platform `riot` and game ID `league-of-legends`.
4. Game and play-log records are stored transactionally through the shared `SyncService` implementation.

The Python process should not receive the session token through command-line arguments.

Riot synchronization deduplicates match IDs and rounds daily totals to whole minutes. The current day is excluded when calculating the Riot date range.

## Security

- Never commit `local.settings.json`, `.env` files, private keys, certificates, SQL passwords, Azure Storage keys, or Nintendo session tokens.
- Never commit the Riot API key.
- Keep `.venv/`, build output, and generated Visual Studio files out of Git.
- Rotate credentials immediately if they have been committed or exposed.
- Use Azure App Settings or Key Vault-backed secrets in deployed environments.
- Avoid logging connection strings or session tokens.

## Docker

The project includes a Dockerfile based on the Azure Functions .NET isolated 11.0 image. Docker is not sufficient on its own for the Python and SQL Server integration: the container must contain a compatible Python runtime and the required Python packages and script.
