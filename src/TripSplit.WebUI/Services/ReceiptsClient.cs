using TripSplit.BusinessLogic.Interfaces.Services;
using TripSplit.BusinessLogic.Models;

namespace TripSplit.WebUI.Services;

public sealed class ReceiptsClient(Remote remote) : IReceiptService, IReceiptImageService
{
    public record Creation(Guid TripId, string Name, DateOnly Date);
    public record Image(byte[] Bytes, string FileName, string ContentType);
    public record Picture(ReceiptImage? Value);
    public record Download(string Url);
    const string Root = "expenses/receipts";

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/"+Root);
        group.MapPost("/", (Creation c, IReceiptService s) => s.CreateAsync(c.TripId, c.Name, c.Date));
        group.MapGet("/", (Guid tripId, IReceiptService s) => s.GetByTripAsync(tripId));
        group.MapGet("/{id:guid}", (Guid id, IReceiptService s) => s.GetByIdAsync(id));
        group.MapDelete("/{id:guid}", async (Guid id, IReceiptService s) =>
        {
            await s.DeleteAsync(id);
            return Results.NoContent();
        });
        group.MapGet("/{id:guid}/image", async (Guid id, IReceiptImageService s) =>
            new Picture(await s.GetByReceiptAsync(id)));
        group.MapGet("/{id:guid}/url", async (Guid id, IReceiptImageService s) =>
            new Download(await s.GetDownloadUrlAsync(id)));
        group.MapPut("/{id:guid}/image", async (Guid id, Image data, IReceiptImageService s) =>
        {
            using var stream = new MemoryStream(data.Bytes);
            return await s.UploadAsync(id, stream, data.FileName, data.ContentType, data.Bytes.Length);
        });
        group.MapDelete("/{id:guid}/image", async (Guid id, IReceiptImageService s) =>
        {
            await s.DeleteByReceiptAsync(id);
            return Results.NoContent();
        });
    }

    public Task<Receipt> CreateAsync(Guid tripId, string name, DateOnly date) =>
        remote.Write<Receipt>(Root+"/",new Creation(tripId,name,date));
    public Task<Receipt> GetByIdAsync(Guid id) => remote.Read<Receipt>($"{Root}/{id}");
    public Task<IReadOnlyList<Receipt>> GetByTripAsync(Guid tripId) =>
        remote.Read<IReadOnlyList<Receipt>>($"{Root}/?tripId={tripId}");
    public Task DeleteAsync(Guid id) => remote.Send<object>(HttpMethod.Delete,$"{Root}/{id}",null);
    public TimeSpan DownloadUrlLifetime => TimeSpan.FromMinutes(15);
    public async Task<ReceiptImage> UploadAsync(Guid receiptId, Stream content, string originalFileName,
        string contentType, long fileSizeBytes)
    {
        if (fileSizeBytes > 10*1024*1024)
            throw new TripSplit.BusinessLogic.Models.Exceptions.InvalidReceiptImageException("File too large");
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer);
        return await remote.Send<ReceiptImage>(HttpMethod.Put,$"{Root}/{receiptId}/image",
            new Image(buffer.ToArray(),originalFileName,contentType));
    }
    public async Task<ReceiptImage?> GetByReceiptAsync(Guid receiptId) =>
        (await remote.Read<Picture>($"{Root}/{receiptId}/image")).Value;
    public async Task<string> GetDownloadUrlAsync(Guid receiptId) =>
        (await remote.Read<Download>($"{Root}/{receiptId}/url")).Url;
    public Task DeleteByReceiptAsync(Guid receiptId) =>
        remote.Send<object>(HttpMethod.Delete,$"{Root}/{receiptId}/image",null);
}
