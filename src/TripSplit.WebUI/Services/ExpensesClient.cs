using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Transactions;
using Npgsql;
using TripSplit.BusinessLogic.Interfaces.Services;
using TripSplit.BusinessLogic.Models;
using TripSplit.DataAccess.Infrastructure;

namespace TripSplit.WebUI.Services;

public sealed class ExpensesClient(Remote remote, IHttpContextAccessor accessor) : IExpenseService, IDebtSettlementService
{
    public record Creation(Guid TripId, Guid PayerId, string Name, ExpenseType Type, decimal Value,
        decimal Discount, Guid[] ConsumerIds, Guid? ReceiptId, string Key);
    public record Item(Guid Id, Guid TripId, Guid PayerId, string Name, ExpenseType Type, decimal Value,
        decimal Discount, Guid[] ConsumerIds, Guid? ReceiptId, DateTime CreatedAt, DateTime UpdatedAt)
    {
        public static Item From(Expense e) => new(e.Id, e.TripId, e.PayerId, e.Name, e.Type, e.Value,
            e.Discount, e.ConsumerIds.ToArray(), e.ReceiptId, e.CreatedAt, e.UpdatedAt);
        public Expense Model() => new(Id, TripId, PayerId, Name, Type, Value, Discount, ConsumerIds, ReceiptId)
            { CreatedAt = CreatedAt, UpdatedAt = UpdatedAt };
    }

    public static void Map(WebApplication app)
    {
        app.MapPost("/expenses/", CreateOnce);
        app.MapGet("/expenses/{id:guid}", async (Guid id, IExpenseService s) => Item.From(await s.GetByIdAsync(id)));
        app.MapGet("/expenses/", async (Guid tripId, IExpenseService s) =>
            (await s.GetByTripAsync(tripId)).Select(Item.From));
        app.MapPut("/expenses/{id:guid}", async (Guid id, Item data, IExpenseService s) =>
        {
            if (data.Id != id) throw new ArgumentException("Expense mismatch");
            await s.UpdateAsync(data.Model());
            return Results.NoContent();
        });
        app.MapDelete("/expenses/{id:guid}", async (Guid id, IExpenseService s) =>
        {
            await s.DeleteAsync(id);
            return Results.NoContent();
        });
        app.MapPut("/expenses/{id:guid}/receipt/{receiptId:guid}", async (Guid id, Guid receiptId, IExpenseService s) =>
        {
            await s.AttachToReceiptAsync(id,receiptId);
            return Results.NoContent();
        });
        app.MapDelete("/expenses/{id:guid}/receipt", async (Guid id, IExpenseService s) =>
        {
            await s.DetachFromReceiptAsync(id);
            return Results.NoContent();
        });
        app.MapGet("/expenses/settlement/{id:guid}", (Guid id, IDebtSettlementService s) =>
            s.CalculateSettlementAsync(id));
    }

    static string Hash(object value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    static async Task<Item> CreateOnce(Creation request, IDbConnectionFactory db, IExpenseService service)
    {
        var fingerprint = Hash(request);
        using var scope = new TransactionScope(TransactionScopeOption.Required,
            new TransactionOptions { IsolationLevel = IsolationLevel.ReadCommitted, Timeout = TimeSpan.FromSeconds(10) },
            TransactionScopeAsyncFlowOption.Enabled);

        // Close each logical connection before the next open. Npgsql reuses the enlisted connection.
        async Task<string?> Query(string sql, string json = "null")
        {
            await using var connection = await db.OpenAsync();
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.Add(new NpgsqlParameter("key", request.Key));
            cmd.Parameters.Add(new NpgsqlParameter("fp", fingerprint));
            cmd.Parameters.Add(new NpgsqlParameter("json", json));
            return await cmd.ExecuteScalarAsync() as string;
        }

        var inserted = await Query("INSERT INTO operations VALUES (@key,@fp,'null') ON CONFLICT DO NOTHING RETURNING key");
        if (inserted == null)
        {
            var prior = await Query("SELECT result::text FROM operations WHERE key=@key AND fingerprint=@fp");
            if (prior == null) throw new CallFailure(409, "idempotency_conflict");
            scope.Complete();
            return JsonSerializer.Deserialize<Item>(prior)!;
        }
        var item = Item.From(await service.AddAsync(request.TripId, request.PayerId, request.Name,
            request.Type, request.Value, request.Discount, request.ConsumerIds, request.ReceiptId));
        await Query("UPDATE operations SET result=CAST(@json AS jsonb) WHERE key=@key", JsonSerializer.Serialize(item));
        scope.Complete();
        return item;
    }

    public async Task<Expense> AddAsync(Guid tripId, Guid payerId, string name, ExpenseType type, decimal value,
        decimal discount, IEnumerable<Guid> consumerIds, Guid? receiptId = null)
    {
        var ctx = accessor.HttpContext!;
        var actor = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var key = ctx.Request.Headers["Idempotency-Key"].ToString();
        if (actor == null || string.IsNullOrWhiteSpace(key)) key = Guid.NewGuid().ToString();
        var data = new Creation(tripId, payerId, name, type, value, discount, consumerIds.ToArray(),
            receiptId, Hash(new { actor, key, tripId }));
        return (await remote.Write<Item>("expenses/", data)).Model();
    }

    public async Task<Expense> GetByIdAsync(Guid id) => (await remote.Read<Item>($"expenses/{id}")).Model();
    public async Task<IReadOnlyList<Expense>> GetByTripAsync(Guid tripId) =>
        (await remote.Read<Item[]>($"expenses/?tripId={tripId}")).Select(x => x.Model()).ToList();
    public Task UpdateAsync(Expense e) => remote.Send<object>(HttpMethod.Put,$"expenses/{e.Id}",Item.From(e));
    public Task DeleteAsync(Guid id) => remote.Send<object>(HttpMethod.Delete,$"expenses/{id}",null);
    public Task AttachToReceiptAsync(Guid expenseId, Guid receiptId) =>
        remote.Send<object>(HttpMethod.Put,$"expenses/{expenseId}/receipt/{receiptId}",null);
    public Task DetachFromReceiptAsync(Guid expenseId) =>
        remote.Send<object>(HttpMethod.Delete,$"expenses/{expenseId}/receipt",null);
    public Task<TripStatistics> CalculateSettlementAsync(Guid tripId) =>
        remote.Read<TripStatistics>($"expenses/settlement/{tripId}");
    public Task<TripStatistics> CalculateForTripAsync(Trip trip) => CalculateSettlementAsync(trip.Id);
}
