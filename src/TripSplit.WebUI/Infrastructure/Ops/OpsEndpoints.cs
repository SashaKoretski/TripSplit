using Amazon.S3;
using Amazon.S3.Model;
using TripSplit.DataAccess.Infrastructure;
using TripSplit.DataAccess.Storage;

namespace TripSplit.WebUI.Infrastructure.Ops;

// Служебные эндпоинты для внешнего web-server'а (WebLab#4): liveness, readiness,
// человекочитаемый статус и навигация по служебным URL. Не часть контракта /api/v1.
public static class OpsEndpoints
{
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.UtcNow;

    public static void MapOpsEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));

        app.MapGet("/ready", async (IDbConnectionFactory db, S3StorageOptions storage) =>
        {
            var checks = await RunChecksAsync(db, storage);
            return checks.Values.All(ok => ok)
                ? Results.Ok(new { status = "ready", checks })
                : Results.Json(new { status = "not_ready", checks }, statusCode: StatusCodes.Status503ServiceUnavailable);
        });

        app.MapGet("/status", async (IDbConnectionFactory db, S3StorageOptions storage) =>
        {
            var checks = await RunChecksAsync(db, storage);
            return Results.Ok(new
            {
                status = checks.Values.All(ok => ok) ? "ok" : "degraded",
                uptimeSeconds = (long)(DateTimeOffset.UtcNow - StartedAt).TotalSeconds,
                startedAt = StartedAt,
                checks
            });
        });

        app.MapGet("/management", () => Results.Content(ManagementPageHtml, "text/html"));
    }

    // Readiness - только зависимости, напрямую нужные обработке запроса: Postgres и MinIO.
    private static async Task<Dictionary<string, bool>> RunChecksAsync(IDbConnectionFactory db, S3StorageOptions storage)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        return new Dictionary<string, bool>
        {
            ["postgres"] = await CheckPostgresAsync(db, cts.Token),
            ["minio"] = await CheckMinioAsync(storage, cts.Token)
        };
    }

    private static async Task<bool> CheckPostgresAsync(IDbConnectionFactory db, CancellationToken ct)
    {
        try
        {
            await using var conn = await db.OpenAsync(ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> CheckMinioAsync(S3StorageOptions storage, CancellationToken ct)
    {
        try
        {
            using var client = new AmazonS3Client(storage.AccessKey, storage.SecretKey, new AmazonS3Config
            {
                ServiceURL = storage.ServiceUrl,
                ForcePathStyle = true,
                UseHttp = storage.ServiceUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            });
            await client.HeadBucketAsync(new HeadBucketRequest { BucketName = storage.Bucket }, ct);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private const string ManagementPageHtml = """
        <!doctype html>
        <html lang="ru">
        <head><meta charset="utf-8"><title>TripSplit - служебные страницы</title></head>
        <body>
        <h1>Служебные страницы TripSplit</h1>
        <ul>
            <li><a href="/status">/status</a> - человекочитаемый статус</li>
            <li><a href="/health">/health</a> - liveness (процесс жив)</li>
            <li><a href="/ready">/ready</a> - readiness (Postgres, MinIO)</li>
            <li><a href="/admin">/admin</a> - DB admin UI (pgAdmin)</li>
            <li><a href="/api/v1/docs">/api/v1/docs</a> - Swagger UI</li>
            <li><a href="/documentation">/documentation</a> - документация WebLab#1</li>
        </ul>
        </body>
        </html>
        """;
}
