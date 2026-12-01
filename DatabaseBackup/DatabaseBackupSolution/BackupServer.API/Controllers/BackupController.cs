using Backup.Shared.DTOs.BackupDTO;
using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;
using System.Text;

namespace BackupServer.API.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class BackupController : ControllerBase
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<BackupController> _logger;

        public BackupController(IConfiguration configuration, ILogger<BackupController> logger)
        {
            _configuration = configuration;
            _logger = logger;
        }

        [HttpPost("upload")]
        public async Task<IActionResult> Upload(
            [FromForm] UploadBackupDto uploadBackupDto,
            [FromForm(Name = "ApiKey")] string? apiKey,
            CancellationToken cancellationToken)
        {
            if (!IsApiKeyValid(apiKey))
            {
                _logger.LogWarning(
                    "Rejected backup upload due to missing or invalid API key from {RemoteIp}.",
                    HttpContext.Connection.RemoteIpAddress?.ToString() ?? "Unknown");
                return Unauthorized("Invalid or missing API key.");
            }

            if (uploadBackupDto?.BackupFile == null || uploadBackupDto.BackupFile.Length == 0)
            {
                return BadRequest("No backup file was provided.");
            }

            long maxUploadSizeMb = _configuration.GetValue<long?>("BackupStorage:MaxUploadSizeMB") ?? 1024;
            long maxUploadBytes = maxUploadSizeMb * 1024L * 1024L;

            if (uploadBackupDto.BackupFile.Length > maxUploadBytes)
            {
                return StatusCode(
                    StatusCodes.Status413PayloadTooLarge,
                    $"Backup file exceeds the maximum allowed size of {maxUploadSizeMb} MB.");
            }

            if (!Path.GetExtension(uploadBackupDto.BackupFile.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest("Only .zip files are supported.");
            }

            var rootPath = _configuration["BackupStorage:RootPath"] ?? @"C:\Backups\Uploaded";
            var safeFileName = Path.GetFileName(uploadBackupDto.BackupFile.FileName);

            var targetFolder = rootPath;
            if (!string.IsNullOrWhiteSpace(uploadBackupDto.ClientName))
            {
                var safeClient = string.Concat(uploadBackupDto.ClientName.Split(Path.GetInvalidFileNameChars())).Trim();
                if (!string.IsNullOrWhiteSpace(safeClient))
                {
                    targetFolder = Path.Combine(targetFolder, safeClient);
                }
            }

            if (!string.IsNullOrWhiteSpace(uploadBackupDto.BackupDateFolder))
            {
                var safeDate = string.Concat(uploadBackupDto.BackupDateFolder.Split(Path.GetInvalidFileNameChars())).Trim();
                if (!string.IsNullOrWhiteSpace(safeDate))
                {
                    targetFolder = Path.Combine(targetFolder, safeDate);
                }
            }

            Directory.CreateDirectory(targetFolder);
            var destinationPath = Path.Combine(targetFolder, safeFileName);

            await using var targetStream = new FileStream(
                destinationPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            await uploadBackupDto.BackupFile.CopyToAsync(targetStream, cancellationToken);

            _logger.LogInformation(
                "Saved backup '{FileName}' ({SizeBytes} bytes) to '{DestinationPath}'",
                safeFileName,
                uploadBackupDto.BackupFile.Length,
                destinationPath);

            return Ok(new
            {
                Message = "Backup uploaded successfully.",
                FileName = safeFileName,
                SizeBytes = uploadBackupDto.BackupFile.Length,
                SavedPath = destinationPath,
                UploadedAtUtc = DateTime.UtcNow
            });
        }

        private bool IsApiKeyValid(string? providedKey)
        {
            var expectedKey = _configuration["ApiKeyAuth:Key"];

            if (string.IsNullOrWhiteSpace(expectedKey))
            {
                _logger.LogError("ApiKeyAuth:Key is not configured on the server.");
                return false;
            }

            if (string.IsNullOrEmpty(providedKey))
            {
                _logger.LogWarning("No API key provided in form data.");
                return false;
            }

            var expectedBytes = Encoding.UTF8.GetBytes(expectedKey);
            var providedBytes = Encoding.UTF8.GetBytes(providedKey);

            return expectedBytes.Length == providedBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
        }
    }
}