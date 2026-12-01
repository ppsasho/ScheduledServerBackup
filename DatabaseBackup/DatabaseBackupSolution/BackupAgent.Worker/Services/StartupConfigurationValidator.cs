namespace BackupAgent.Worker.Services
{
    public static class StartupConfigurationValidator
    {
        public static void ValidateAndLog(IConfiguration config, ILogger logger)
        {
            string? hangfireConn = config.GetConnectionString("HangfireConnection");
            if (string.IsNullOrWhiteSpace(hangfireConn))
            {
                throw new InvalidOperationException("Missing required connection string: 'ConnectionStrings:HangfireConnection'.");
            }

            string? sourceFilePath = config["BackupJob:SourceFilePath"];
            if (string.IsNullOrWhiteSpace(sourceFilePath))
            {
                throw new InvalidOperationException("Missing required configuration: 'BackupJob:SourceFilePath'.");
            }

            string? localBackupRoot = config["BackupJob:LocalBackupRoot"];
            if (string.IsNullOrWhiteSpace(localBackupRoot))
            {
                throw new InvalidOperationException("Missing required configuration: 'BackupJob:LocalBackupRoot'.");
            }

            string? uploadUrl = config["BackupJob:UploadUrl"];
            if (string.IsNullOrWhiteSpace(uploadUrl) ||
                !Uri.TryCreate(uploadUrl, UriKind.Absolute, out var parsedUri) ||
                parsedUri.Scheme != Uri.UriSchemeHttp && parsedUri.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidOperationException($"Invalid or missing 'BackupJob:UploadUrl': '{uploadUrl}'.");
            }

            int fridayHour = config.GetValue<int?>("BackupJob:FridayHour") ?? 18;
            int fridayMinute = config.GetValue<int?>("BackupJob:FridayMinute") ?? 0;
            if (fridayHour is < 0 or > 23 || fridayMinute is < 0 or > 59)
            {
                throw new InvalidOperationException(
                    $"Invalid schedule time 'BackupJob:FridayHour' ({fridayHour}) or 'BackupJob:FridayMinute' ({fridayMinute}).");
            }

            string? workerApiKey = config["BackupJob:ApiKey"];
            string? serverApiKey = config["ApiKeyAuth:Key"];
            if (!string.IsNullOrWhiteSpace(workerApiKey) &&
                !string.IsNullOrWhiteSpace(serverApiKey) &&
                !string.Equals(workerApiKey, serverApiKey, StringComparison.Ordinal))
            {
                logger.LogWarning("Configuration warning: 'BackupJob:ApiKey' and 'ApiKeyAuth:Key' do not match.");
            }

            logger.LogInformation(
                "BackupAgent.Worker configured with SourceFilePath='{SourceFilePath}', LocalBackupRoot='{LocalBackupRoot}', UploadUrl='{UploadUrl}', Schedule=Friday {FridayHour:D2}:{FridayMinute:D2}.",
                sourceFilePath,
                localBackupRoot,
                uploadUrl,
                fridayHour,
                fridayMinute);
        }
    }
}