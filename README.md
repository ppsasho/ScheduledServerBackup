* # Automated Database Backup System

  A .NET 8 automated backup solution with external configuration (`backup-config.json`), dynamic path resolution, and startup validation:

  * **BackupAgent.Worker**: Uses Hangfire (SQL Server) to schedule weekly Friday backups (`weekly-friday-db-backup`), zips target files, retries transient upload failures with exponential backoff + jitter, and sends email alerts via MailKit.

  * **BackupServer.API**: Receives uploaded `.zip` archives, validates requests with `CryptographicOperations.FixedTimeEquals`, stores files under `BackupStorage:RootPath`, and dynamically sizes Kestrel/form upload limits (`MaxUploadSizeMB` + 10 MB buffer).

  * **Config Resolution & Precedence**: `ConfigHelper.ResolveExternalConfigPath` steps out from `AppContext.BaseDirectory` to `DatabaseBackup\BackupConfig\backup-config.json` (`optional: true, reloadOnChange: true`), overriding internal `appsettings.json` fallbacks.

## Prerequisites

* .NET 8 SDK

* SQL Server (for Hangfire job storage)

* Mailpit (for local email testing/demos) or an SMTP server

## Quick Setup

### 1. Database & Connection String

Create an empty SQL Server database (e.g., `BackupAgentHangfire`)—Hangfire creates its tables automatically on startup. Set the connection string in `backup-config.json` or `BackupAgent.Worker/appsettings.json` (and `appsettings.Development.json`):

```
{
  "ConnectionStrings": {
    "HangfireConnection": "Server=.;Database=BackupAgentHangfire;Trusted_Connection=True;TrustServerCertificate=True;"
  }
}

```

### 2. Configure BackupServer.API (`backup-config.json` / `appsettings.json`)

```
{
  "ApiKeyAuth": {
    "Key": "your-strong-secret-api-key"
  },
  "BackupStorage": {
    "RootPath": "C:\\Backups\\Uploaded",
    "MaxUploadSizeMB": 1024
  }
}

```

| Section | Key | Purpose | 
| ----- | ----- | ----- | 
| `ApiKeyAuth` | `Key` | Shared secret key expected from the worker agent. | 
| `BackupStorage` | `RootPath` | Directory where incoming `.zip` backups are stored. | 
| `BackupStorage` | `MaxUploadSizeMB` | Max backup size in MB (defaults to 1024 MB; Kestrel/form limits add a 10 MB buffer; returns `413` if exceeded). | 

### 3. Configure BackupAgent.Worker (`backup-config.json` / `appsettings.json`)

```
{
  "BackupJob": {
    "ClientName": "DefaultClient",
    "SourceFilePath": "C:\\ClientApp\\Data\\database.db",
    "LocalBackupRoot": "C:\\Backups\\Local",
    "UploadUrl": "https://localhost:7230/api/backup/upload",
    "ApiKey": "your-strong-secret-api-key",
    "FridayHour": 18,
    "FridayMinute": 0
  },
  "EmailSettings": {
    "Host": "localhost",
    "Port": 1025,
    "Username": "alerts@localhost.local",
    "Password": "",
    "To": "admin@localhost.local"
  }
}

```

| Section | Key | Purpose | 
| ----- | ----- | ----- | 
| `BackupJob` | `ClientName` | Label used in upload metadata and alert subjects. | 
| `BackupJob` | `SourceFilePath` | File to back up. | 
| `BackupJob` | `LocalBackupRoot` | Output folder (`{Root}/{yyyy}/{yyMMdd}/{Name}_{yyMMdd}.zip`). | 
| `BackupJob` | `UploadUrl` | `BackupServer.API` upload endpoint (`http`/`https`). | 
| `BackupJob` | `ApiKey` | Shared secret key (should match `ApiKeyAuth:Key` in `BackupServer.API`). | 
| `BackupJob` | `FridayHour` / `FridayMinute` | Weekly Friday schedule time in 24-hour format (defaults to `18:00`). | 
| `EmailSettings` | `Host` / `Port` | SMTP host and port (`localhost` / `1025` for Mailpit; `587` or `465` for live SMTP). | 
| `EmailSettings` | `Username` / `Password` | Sender address and SMTP credentials (leave `Password` empty for Mailpit). | 
| `EmailSettings` | `To` | Recipient address for `[Backup Succeeded]` and `[Backup Failed]` alerts. | 

*(For live SMTP or production secrets, use `dotnet user-secrets`, environment variables, or protected external config instead of committing secrets.)*

## Startup Validation

* **Worker (`StartupConfigurationValidator.ValidateAndLog`)**: Validates `HangfireConnection`, `SourceFilePath`, `LocalBackupRoot`, `UploadUrl`, and `FridayHour`/`FridayMinute` ranges after host build, warns on API key mismatch, and logs active settings.

* **API**: Loads `backup-config.json` before reading `MaxUploadSizeMB`, validates `MaxUploadSizeMB > 0` and `ApiKeyAuth:Key` on startup, and applies Kestrel/form size limits.

## Running the Solution

The solution uses Multiple Startup Projects to launch both projects together:

1. Start Mailpit (`mailpit` in terminal — SMTP on `localhost:1025`, web inbox at `http://localhost:8025/`).

2. Place `backup-config.json` in `DatabaseBackup\BackupConfig\backup-config.json` (or rely on internal `appsettings.json` defaults).

3. Press **F5** (or click **Start**) in Visual Studio to launch `BackupServer.API` and `BackupAgent.Worker`.

4. View captured `[Backup Succeeded]` / `[Backup Failed]` alerts at `http://localhost:8025/`.

## Troubleshooting

* **Startup configuration exception**: Verify required settings (`HangfireConnection`, `SourceFilePath`, `LocalBackupRoot`, `UploadUrl`, `ApiKeyAuth:Key`, and `MaxUploadSizeMB > 0`) are valid.

* **External config not overriding `MaxUploadSizeMB`**: Ensure `backup-config.json` is added before reading `MaxUploadSizeMB` in `BackupServer.API/Program.cs` and restart the API.

* **Email skipped (email settings are incomplete)**: Ensure `EmailSettings` is configured in `backup-config.json` or `appsettings.json` / `appsettings.Development.json`.

* **401 Unauthorized**: Verify `BackupJob:ApiKey` matches `ApiKeyAuth:Key`.

* **413 Payload Too Large**: Increase `BackupStorage:MaxUploadSizeMB` and restart `BackupServer.API`.

* **Connection refused**: Check that `BackupJob:UploadUrl` matches `BackupServer.API/Properties/launchSettings.json`.
