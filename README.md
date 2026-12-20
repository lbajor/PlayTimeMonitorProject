# PlayTimeMonitor

PlayTimeMonitor synchronizes Nintendo Switch play activity into a SQL Server database.

The solution consists of an Azure Functions .NET host and a Python companion process that communicates with Nintendo's parental-control API.

## Projects

- `PlayTimeMonitor/` - Azure Functions .NET worker:
  - exposes an HTTP supervisor function that queues synchronization;
  - consumes messages from the `sync-switch` Azure Storage Queue;
  - reads and updates the SQL Server database;
  - starts the Python data-fetch process.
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

The SQL Server database must provide these tables:

- `dbo.AuthToken`
- `dbo.PlatformGame`
- `dbo.PlayLog`

`dbo.AuthToken` must contain a row where `Platform = 'switch'`.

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
- `SyncSwitchQueue` as a trigger for the `sync-switch` queue.

Queue a synchronization with a function key or while running locally:

```powershell
Invoke-WebRequest -Method Post -Uri 'http://localhost:7071/api/Supervisor'
```

## Synchronization flow

1. `Supervisor` receives an HTTP POST and sends `sync` to the `sync-switch` queue.
2. `SyncSwitchQueue` starts `SwitchSyncService`.
3. The service reads the Nintendo token from SQL Server.
4. The Python process receives the token through the `NINTENDO_SESSION_TOKEN` environment variable.
5. Nintendo play records are returned through JSON on standard output.
6. The service updates the current session token and writes game and play-log records to SQL Server.

The Python process should not receive the session token through command-line arguments.

## Security

- Never commit `local.settings.json`, `.env` files, private keys, certificates, SQL passwords, Azure Storage keys, or Nintendo session tokens.
- Keep `.venv/`, build output, and generated Visual Studio files out of Git.
- Rotate credentials immediately if they have been committed or exposed.
- Use Azure App Settings or Key Vault-backed secrets in deployed environments.
- Avoid logging connection strings or session tokens.

## Docker

The project includes a Dockerfile based on the Azure Functions .NET isolated 11.0 image. Docker is not sufficient on its own for the Python and SQL Server integration: the container must contain a compatible Python runtime and the required Python packages and script.
