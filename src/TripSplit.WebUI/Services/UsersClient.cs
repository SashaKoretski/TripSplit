using TripSplit.BusinessLogic.Interfaces.Repositories;
using TripSplit.BusinessLogic.Interfaces.Services;
using TripSplit.BusinessLogic.Models;
using TripSplit.BusinessLogic.Models.Exceptions;

namespace TripSplit.WebUI.Services;

public sealed class UsersClient(Remote remote) : IUserService, IUserLookup
{
    public record Registration(string Name, string Email, string GoogleId);
    public static void Map(WebApplication app)
    {
        app.MapPost("/users/", (Registration data, IUserService users) =>
            users.RegisterAsync(data.Name, data.Email, data.GoogleId));
        app.MapGet("/users/{id:guid}", (Guid id, IUserService users) => users.GetByIdAsync(id));
        app.MapGet("/users/email", async (string value, IUserService users) =>
            new Match(await users.FindByEmailAsync(value)));
        app.MapGet("/users/google", async (string value, IUserService users) =>
            new Match(await users.FindByGoogleIdAsync(value)));
    }
    public record Match(User? Value);
    public Task<User> RegisterAsync(string name, string email, string googleId) =>
        remote.Write<User>("users/", new Registration(name,email,googleId));
    public Task<User> GetByIdAsync(Guid id) => remote.Read<User>($"users/{id}");
    public async Task<User?> FindByEmailAsync(string email) =>
        (await remote.Read<Match>("users/email?value="+Uri.EscapeDataString(email))).Value;
    public async Task<User?> FindByGoogleIdAsync(string googleId) =>
        (await remote.Read<Match>("users/google?value="+Uri.EscapeDataString(googleId))).Value;
    async Task<User?> IUserLookup.GetByIdAsync(Guid id)
    {
        try { return await GetByIdAsync(id); }
        catch (UserNotFoundException) { return null; }
    }
}
