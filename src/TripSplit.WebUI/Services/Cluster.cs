using System.Diagnostics;
using System.Net;
using System.Text.Json;
using TripSplit.BusinessLogic.Interfaces.Repositories;
using TripSplit.BusinessLogic.Interfaces.Services;
using TripSplit.BusinessLogic.Models;
using TripSplit.BusinessLogic.Models.Exceptions;

namespace TripSplit.WebUI.Services;

public static class Cluster
{
    public static void Register(IServiceCollection services, string role)
    {
        if (role == "gateway")
        {
            services.AddSingleton<IUserService, UsersClient>();
            services.AddSingleton<ITripService, TripsClient>();
            services.AddSingleton<IExpenseService, ExpensesClient>();
            services.AddSingleton<IDebtSettlementService, ExpensesClient>();
            services.AddSingleton<IReceiptService, ReceiptsClient>();
            services.AddSingleton<IReceiptImageService, ReceiptsClient>();
        }
        if (role is "gateway" or "expenses") services.AddSingleton<ITripLookup, TripsClient>();
        if (role is "gateway" or "trips") services.AddSingleton<IUserLookup, UsersClient>();
    }

    public static void Map(WebApplication app, string role)
    {
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.Value is not ("/health" or "/ready") &&
                (string.IsNullOrEmpty(app.Configuration["INTERNAL_KEY"]) ||
                 ctx.Request.Headers["X-Internal-Key"] != app.Configuration["INTERNAL_KEY"]))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            await next(ctx);
        });
        if (role == "users") UsersClient.Map(app);
        if (role == "trips") TripsClient.Map(app);
        if (role == "expenses")
        {
            ExpensesClient.Map(app);
            ReceiptsClient.Map(app);
        }
    }

    public static async Task Errors(HttpContext ctx, RequestDelegate next)
    {
        try { await next(ctx); }
        catch (CallFailure ex)
        {
            ctx.Response.StatusCode = ex.Status;
            await ctx.Response.WriteAsJsonAsync(new { status = ex.Status, code = ex.Message });
        }
        catch (Exception ex) when (ctx.Request.Path.StartsWithSegments("/users") ||
            ctx.Request.Path.StartsWithSegments("/trips") || ctx.Request.Path.StartsWithSegments("/expenses"))
        {
            if (ctx.RequestServices.GetRequiredService<IConfiguration>()["SERVICE"] == "gateway") throw;
            var code = ex switch
            {
                InvalidExpenseException or InvalidReceiptImageException => 422,
                TripAlreadyFinishedException => 409,
                ArgumentException => 400,
                UserNotFoundException or TripNotFoundException or ReceiptImageNotFoundException
                    or ReceiptNotFoundException or ExpenseNotFoundException => 404,
                _ => 500
            };
            if (code == 500) throw;
            ctx.Response.StatusCode = code;
            await ctx.Response.WriteAsJsonAsync(new Fault(ex.GetType().Name, ex.Message));
        }
    }
}

public sealed record Fault(string Code, string Message);
public sealed class CallFailure(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
}

public sealed class Remote(IHttpClientFactory factory, IHttpContextAccessor accessor)
{
    public Task<T> Read<T>(string path) => Send<T>(HttpMethod.Get, path, null);
    public Task<T> Write<T>(string path, object body) => Send<T>(HttpMethod.Post, path, body);

    public async Task<T> Send<T>(HttpMethod method, string path, object? body)
    {
        var ctx = accessor.HttpContext!;
        using var client = factory.CreateClient("cluster");
        var read = method == HttpMethod.Get;
        var attempts = read ? 3 : 1;
        var status = 503;
        for (int i = 1; i <= attempts; ++i)
        {
            if (i > 1) await Task.Delay(100 * (i-1), ctx.RequestAborted);
            using var req = new HttpRequestMessage(method, path);
            if (body != null) req.Content = JsonContent.Create(body);
            if (ctx.Request.Method != "GET" || ctx.Request.Cookies["ts_recent"] == "1"
                || ctx.Request.Headers["X-Primary"] == "1")
                req.Headers.Add("X-Primary", "1");
            req.Headers.Add("X-Attempt", i.ToString());
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(path.EndsWith("/image") ? 15 : 2));
            try
            {
                using var res = await client.SendAsync(req, timeout.Token);
                status = (int)res.StatusCode;
                if (res.IsSuccessStatusCode)
                {
                    if (status == 204) return default!;
                    return (await res.Content.ReadFromJsonAsync<T>(timeout.Token))!;
                }
                if (status is 502 or 503 or 504) continue;
                if (status >= 500) throw new CallFailure(502, "upstream_error");
                var fault = await res.Content.ReadFromJsonAsync<Fault>(timeout.Token);
                var id = Guid.TryParse(fault?.Message?.Split((char)39).ElementAtOrDefault(1), out var guid) ? guid : Guid.Empty;
                throw fault?.Code switch
                {
                    nameof(ExpenseNotFoundException) => new ExpenseNotFoundException(id),
                    nameof(TripNotFoundException) => new TripNotFoundException(id),
                    nameof(UserNotFoundException) => new UserNotFoundException(id),
                    nameof(ReceiptNotFoundException) => new ReceiptNotFoundException(id),
                    nameof(ReceiptImageNotFoundException) => new ReceiptImageNotFoundException(id),
                    nameof(TripAlreadyFinishedException) => new TripAlreadyFinishedException(id),
                    nameof(InvalidExpenseException) => new InvalidExpenseException(fault.Message),
                    nameof(InvalidReceiptImageException) => new InvalidReceiptImageException(fault.Message),
                    nameof(ArgumentException) => new ArgumentException(fault.Message),
                    _ => new CallFailure(status, "request_rejected")
                };
            }
            catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested) { status = 504; }
            catch (HttpRequestException) { status = 503; }
        }
        throw new CallFailure(status == 504 ? 504 : 503, status == 504 ? "dependency_timeout" : "dependency_unavailable");
    }
}
