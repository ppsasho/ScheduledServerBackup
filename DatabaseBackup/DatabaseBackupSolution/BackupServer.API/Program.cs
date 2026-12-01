using Microsoft.AspNetCore.Http.Features;

namespace BackupServer.API
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            string externalConfigPath = Backup.Shared.Helper.ConfigHelper.ResolveExternalConfigPath("backup-config.json");

            builder.Configuration.AddJsonFile(
                path: externalConfigPath,
                optional: true,
                reloadOnChange: true);

            long maxUploadSizeMb = builder.Configuration.GetValue<long?>("BackupStorage:MaxUploadSizeMB") ?? 1024;
            if (maxUploadSizeMb <= 0)
            {
                throw new InvalidOperationException(
                    $"Invalid 'BackupStorage:MaxUploadSizeMB' ({maxUploadSizeMb}). Must be greater than 0.");
            }

            long maxUploadBytes = maxUploadSizeMb * 1024L * 1024L;
            long requestOverheadBuffer = 10L * 1024L * 1024L;

            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.MaxRequestBodySize = maxUploadBytes + requestOverheadBuffer;
            });

            builder.Services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = maxUploadBytes + requestOverheadBuffer;
            });

            // Add services to the container.
            builder.Services.AddControllers();
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();

            var app = builder.Build();

            var logger = app.Services.GetRequiredService<ILogger<Program>>();
            string? apiKey = builder.Configuration["ApiKeyAuth:Key"];
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Missing required configuration: 'ApiKeyAuth:Key'.");
            }

            string storageRoot = builder.Configuration["BackupStorage:RootPath"] ?? @"C:\Backups\Uploaded";
            logger.LogInformation(
                "BackupServer.API started with ExternalConfig='{ExternalConfigPath}', RootPath='{RootPath}', MaxUploadSizeMB={MaxUploadSizeMB}.",
                externalConfigPath,
                storageRoot,
                maxUploadSizeMb);

            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            app.UseHttpsRedirection();

            app.UseAuthorization();

            app.MapControllers();

            app.Run();
        }
    }
}