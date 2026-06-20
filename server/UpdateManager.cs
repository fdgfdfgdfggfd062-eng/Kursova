using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

public static class UpdateManager
{
    public static void MapUpdateEndpoints(this WebApplication app)
    {
        var updatesPath = Path.Combine(app.Environment.ContentRootPath, "Updates");
        Directory.CreateDirectory(updatesPath);

        app.MapGet("/api/version", (IConfiguration config) =>
        {
            var installerName = config["UPDATER_FILE_NAME"] ?? "Clueless-Installer.exe";
            var latestVersion = config["APP_LATEST_VERSION"] ?? "1.0.1";
            var baseUrl = config["PUBLIC_BASE_URL"] ?? "";

            var updateUrl = string.IsNullOrWhiteSpace(baseUrl)
                ? "/api/update/download"
                : $"{baseUrl.TrimEnd('/')}/api/update/download";

            var installerPath = Path.Combine(updatesPath, installerName);
            var sha256 = File.Exists(installerPath) ? ComputeSha256(installerPath) : "";

            return Results.Ok(new AppVersionInfo(
                LatestVersion: latestVersion,
                UpdateUrl: updateUrl,
                IsMandatory: false,
                Sha256: sha256));
        });

        app.MapGet("/api/update/download", (IConfiguration config) =>
        {
            var installerName = config["UPDATER_FILE_NAME"] ?? "Clueless-Installer.exe";
            var filePath = Path.Combine(updatesPath, installerName);

            if (!File.Exists(filePath))
            {
                return Results.NotFound(new ApiError("Файл оновлення не знайдено."));
            }

            return Results.File(filePath, "application/octet-stream", installerName);
        });
    }

    private static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream));
    }
}
