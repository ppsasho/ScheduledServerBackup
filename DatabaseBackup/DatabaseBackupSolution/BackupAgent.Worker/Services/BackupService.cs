using System.IO.Compression;
using System.Net.Http.Headers;
using BackupAgent.Worker.Options;
using Microsoft.Extensions.Options;

namespace BackupAgent.Worker.Services
{
    public interface IBackupService
    {
        Task ExecuteBackupAsync(CancellationToken cancellationToken = default);
    }

    public class BackupService : IBackupService
    {
        private const int MaxUploadAttempts = 3;

        private readonly BackupJobOptions _options;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IBackupAlertService _alertService;
        private readonly IHostEnvironment _environment;
        private readonly ILogger<BackupService> _logger;

        public BackupService(
            IOptions<BackupJobOptions> options,
            IHttpClientFactory httpClientFactory,
            IBackupAlertService alertService,
            IHostEnvironment environment,
            ILogger<BackupService> logger)
        {
            _options = options.Value;
            _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
            _alertService = alertService ?? throw new ArgumentNullException(nameof(alertService));
            _environment = environment ?? throw new ArgumentNullException(nameof(environment));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task ExecuteBackupAsync(CancellationToken cancellationToken = default)
        {
            string clientLabel = string.IsNullOrWhiteSpace(_options.ClientName)
                ? "DefaultClient"
                : _options.ClientName;

            string? zipFilePath = null;
            string? zipFileName = null;

            try
            {
                if (string.IsNullOrWhiteSpace(_options.SourceFilePath))
                {
                    throw new InvalidOperationException("SourceFilePath is not configured.");
                }

                if (!File.Exists(_options.SourceFilePath))
                {
                    if (_environment.IsDevelopment())
                    {
                        var sourceDir = Path.GetDirectoryName(_options.SourceFilePath);

                        if (!string.IsNullOrWhiteSpace(sourceDir))
                        {
                            Directory.CreateDirectory(sourceDir);
                        }

                        await File.WriteAllTextAsync(
                            _options.SourceFilePath,
                            "Sample backup test data",
                            cancellationToken);

                        _logger.LogWarning(
                            "Created development placeholder source file at '{SourceFilePath}'",
                            _options.SourceFilePath);
                    }
                    else
                    {
                        throw new FileNotFoundException(
                            "Source database file not found.",
                            _options.SourceFilePath);
                    }
                }

                if (string.IsNullOrWhiteSpace(_options.LocalBackupRoot))
                {
                    throw new InvalidOperationException("LocalBackupRoot is not configured.");
                }

                if (string.IsNullOrWhiteSpace(_options.UploadUrl))
                {
                    throw new InvalidOperationException("UploadUrl is not configured.");
                }

                DateTime now = DateTime.Now;
                string yearFolder = now.ToString("yyyy");
                string dateFolder = now.ToString("yyMMdd");

                string targetDirectory = Path.Combine(_options.LocalBackupRoot, yearFolder, dateFolder);
                Directory.CreateDirectory(targetDirectory);

                string fileName = Path.GetFileName(_options.SourceFilePath);
                string baseNameWithoutExt = Path.GetFileNameWithoutExtension(fileName);

                string copiedFilePath = Path.Combine(targetDirectory, fileName);
                zipFilePath = Path.Combine(targetDirectory, $"{baseNameWithoutExt}_{dateFolder}.zip");
                zipFileName = Path.GetFileName(zipFilePath);

                await CopyFileSharedAsync(_options.SourceFilePath, copiedFilePath, cancellationToken);
                _logger.LogInformation("Copied source file to '{CopiedFilePath}'", copiedFilePath);

                if (File.Exists(zipFilePath))
                {
                    File.Delete(zipFilePath);
                }

                using (ZipArchive archive = ZipFile.Open(zipFilePath, ZipArchiveMode.Create))
                {
                    archive.CreateEntryFromFile(copiedFilePath, fileName);
                }

                _logger.LogInformation("Created backup archive '{ZipFilePath}'", zipFilePath);

                int statusCode = await UploadArchiveWithRetryAsync(
                    zipFilePath,
                    zipFileName,
                    dateFolder,
                    cancellationToken);

                _logger.LogInformation(
                    "Uploaded '{ZipFileName}' to '{UploadUrl}' (Status: {StatusCode})",
                    zipFileName,
                    _options.UploadUrl,
                    statusCode);

                try
                {
                    string subject = $"[Backup Succeeded] {clientLabel} - {zipFileName}";
                    string body = $"""
                        Scheduled backup completed and uploaded successfully.

                        Client: {clientLabel}
                        Archive: {zipFilePath}
                        Upload URL: {_options.UploadUrl}
                        Status Code: {statusCode}
                        Completed At: {DateTime.Now:yyyy-MM-dd HH:mm:ss}
                        """;

                    await _alertService.SendNotificationAsync(subject, body, cancellationToken);
                }
                catch (Exception mailEx)
                {
                    _logger.LogError(mailEx, "Backup succeeded, but sending the confirmation email failed.");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("Backup job for client '{ClientLabel}' was cancelled.", clientLabel);
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Backup job failed for client '{ClientLabel}'.", clientLabel);

                try
                {
                    string subject = $"[Backup Failed] {clientLabel}";
                    string body = $"""
                        Scheduled backup encountered an error.

                        Client: {clientLabel}
                        Archive: {zipFilePath ?? "(not created)"}
                        Upload URL: {_options.UploadUrl ?? "(not configured)"}
                        Error: {ex.Message}
                        Failed At: {DateTime.Now:yyyy-MM-dd HH:mm:ss}
                        """;

                    await _alertService.SendNotificationAsync(subject, body, CancellationToken.None);
                }
                catch (Exception mailEx)
                {
                    _logger.LogError(mailEx, "Backup failed, and sending the failure alert email also failed.");
                }

                throw;
            }
        }

        private async Task<int> UploadArchiveWithRetryAsync(
            string zipFilePath,
            string zipFileName,
            string dateFolder,
            CancellationToken cancellationToken)
        {
            for (int attempt = 1; attempt <= MaxUploadAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using HttpClient httpClient = _httpClientFactory.CreateClient();
                    using var request = new HttpRequestMessage(HttpMethod.Post, _options.UploadUrl);
                    using var multipartContent = new MultipartFormDataContent();

                    await using var zipStream = new FileStream(
                        zipFilePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        bufferSize: 81920,
                        useAsync: true);

                    using var fileContent = new StreamContent(zipStream);
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");

                    multipartContent.Add(fileContent, name: "BackupFile", fileName: zipFileName);
                    multipartContent.Add(new StringContent(dateFolder), name: "BackupDateFolder");

                    if (!string.IsNullOrWhiteSpace(_options.ClientName))
                    {
                        multipartContent.Add(new StringContent(_options.ClientName), name: "ClientName");
                    }

                    if (!string.IsNullOrWhiteSpace(_options.ApiKey))
                    {
                        _logger.LogInformation("Adding ApiKey to form data: {ApiKey}",
                            _options.ApiKey.Substring(0, Math.Min(10, _options.ApiKey.Length)) + "...");
                        multipartContent.Add(new StringContent(_options.ApiKey), name: "ApiKey");
                    }
                    else
                    {
                        _logger.LogWarning("ApiKey is null or empty!");
                    }

                    request.Content = multipartContent;

                    using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);

                    if (response.IsSuccessStatusCode)
                    {
                        return (int)response.StatusCode;
                    }

                    bool isTransientStatus = (int)response.StatusCode >= 500 || (int)response.StatusCode == 429;
                    if (!isTransientStatus || attempt == MaxUploadAttempts)
                    {
                        response.EnsureSuccessStatusCode();
                    }

                    _logger.LogWarning(
                        "Upload attempt {Attempt}/{MaxAttempts} returned {StatusCode}; retrying.",
                        attempt,
                        MaxUploadAttempts,
                        (int)response.StatusCode);
                }
                catch (HttpRequestException ex) when (attempt < MaxUploadAttempts)
                {
                    _logger.LogWarning(
                        ex,
                        "Upload attempt {Attempt}/{MaxAttempts} failed with network error; retrying.",
                        attempt,
                        MaxUploadAttempts);
                }
                catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested && attempt < MaxUploadAttempts)
                {
                    _logger.LogWarning(
                        ex,
                        "Upload attempt {Attempt}/{MaxAttempts} timed out; retrying.",
                        attempt,
                        MaxUploadAttempts);
                }

                TimeSpan delay = TimeSpan.FromSeconds(Math.Pow(2, attempt))
                    + TimeSpan.FromMilliseconds(Random.Shared.Next(100, 500));

                await Task.Delay(delay, cancellationToken);
            }

            throw new InvalidOperationException("Upload retry loop exited unexpectedly.");
        }

        private static async Task CopyFileSharedAsync(
            string sourcePath,
            string destinationPath,
            CancellationToken cancellationToken)
        {
            await using var sourceStream = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 81920,
                useAsync: true);

            await using var destinationStream = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            await sourceStream.CopyToAsync(destinationStream, cancellationToken);
        }
    }
}