using TripSplit.BusinessLogic.Interfaces.Repositories;
using TripSplit.BusinessLogic.Interfaces.Services;
using TripSplit.BusinessLogic.Models;
using TripSplit.BusinessLogic.Models.Exceptions;

namespace TripSplit.WebUI.Services;

public sealed class TripsClient(Remote remote) : ITripService, ITripLookup
{
    public record Creation(string Name, string Currency, Guid OrganizerId);
    public record Participant(Guid UserId);
    public static void Map(WebApplication app)
    {
        app.MapPost("/trips/", (Creation data, ITripService trips) =>
            trips.CreateAsync(data.Name, data.Currency, data.OrganizerId));
        app.MapGet("/trips/{id:guid}", (Guid id, ITripService trips) => trips.GetByIdAsync(id));
        app.MapGet("/trips/", (Guid userId, ITripService trips) => trips.GetByUserAsync(userId));
        app.MapPost("/trips/{id:guid}/participants", async (Guid id, Participant data, ITripService trips) =>
        {
            await trips.AddParticipantAsync(id, data.UserId);
            return Results.NoContent();
        });
        app.MapPost("/trips/{id:guid}/finish", async (Guid id, ITripService trips) =>
        {
            await trips.FinishAsync(id);
            return Results.NoContent();
        });
    }

    public Task<Trip> CreateAsync(string name, string currency, Guid organizerId) =>
        remote.Write<Trip>("trips/", new Creation(name, currency, organizerId));
    public Task<Trip> GetByIdAsync(Guid id) => remote.Read<Trip>($"trips/{id}");
    public Task<IReadOnlyList<Trip>> GetByUserAsync(Guid userId) =>
        remote.Read<IReadOnlyList<Trip>>($"trips/?userId={userId}");
    public Task AddParticipantAsync(Guid tripId, Guid userId) =>
        remote.Write<object>($"trips/{tripId}/participants", new Participant(userId));
    public Task FinishAsync(Guid tripId) => remote.Write<object>($"trips/{tripId}/finish", new {});
    async Task<Trip?> ITripLookup.GetByIdAsync(Guid id)
    {
        try { return await GetByIdAsync(id); }
        catch (TripNotFoundException) { return null; }
    }
}
