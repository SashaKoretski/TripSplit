using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;

namespace TripSplit.WebUI.Infrastructure.Ops;

public sealed class Telemetry(IConfiguration config) : BackgroundService
{
    readonly string service = config["SERVICE"]!;
    readonly string instance = config["INSTANCE"]!;
    readonly bool reader = config.GetValue<bool>("READ_ONLY");
    readonly Channel<string[]> queue = Channel.CreateBounded<string[]>(4096);
    long count, errors, elapsed, lost;

    public async Task Invoke(HttpContext ctx, RequestDelegate next)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers["X-Correlation-ID"] = Activity.Current?.TraceId.ToString();
        Activity.Current?.SetTag("tripsplit.instance", instance);
        res.Headers["X-Instance"] = instance;
        if (req.Path == "/metrics")
        {
            res.ContentType = "text/plain; version=0.0.4";
            await res.WriteAsync($"ts_requests_total {count}\nts_errors_total {errors}\nts_duration_us_total {elapsed}\nts_lost_logs_total {lost}\n");
            return;
        }
        var start = Stopwatch.GetTimestamp();
        try
        {
            if (reader && req.Method is not ("GET" or "HEAD" or "OPTIONS"))
            {
                res.StatusCode = 403;
                await res.WriteAsJsonAsync(new { code = "read_only" });
                return;
            }
            await next(ctx);
        }
        catch
        {
            if (!res.HasStarted) res.StatusCode = 500;
            throw;
        }
        finally
        {
            var us = (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            Interlocked.Increment(ref count);
            Interlocked.Add(ref elapsed, us);
            if (res.StatusCode >= 400) Interlocked.Increment(ref errors);
            var line = JsonSerializer.Serialize(new { instance, service, attempt = req.Headers["X-Attempt"].ToString(), method = req.Method,
                path = req.Path.Value, status = res.StatusCode, us, trace = Activity.Current?.TraceId.ToString() });
            if (!queue.Writer.TryWrite([DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + "000000", line]))
                Interlocked.Increment(ref lost);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        while (await queue.Reader.WaitToReadAsync(token))
        {
            await Task.Delay(500, token);
            var values = new List<string[]>();
            while (values.Count < 500 && queue.Reader.TryRead(out var item)) values.Add(item);
            try
            {
                var data = new { streams = new[] { new { stream = new { instance, service, app = "tripsplit" }, values } } };
                using var response = await client.PostAsJsonAsync("http://loki:3100/loki/api/v1/push", data, token);
                response.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            { Interlocked.Add(ref lost, values.Count); }
        }
    }
}
