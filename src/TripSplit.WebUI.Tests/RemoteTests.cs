using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Json;
using TripSplit.WebUI.Services;

namespace TripSplit.WebUI.Tests;

public sealed class RemoteTests
{
    sealed class Stub(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> action)
        : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls { get; private set; }
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("http://fake/") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
            => action(++Calls, req, ct);
        public Remote Client() => new(this, new HttpContextAccessor { HttpContext = new DefaultHttpContext() });
    }

    [Fact]
    public async Task SafeRead_RecoversOnThirdAttempt_AndBindsTripContract()
    {
        var id = Guid.NewGuid();
        using var handler = new Stub((attempt, req, _) =>
        {
            Assert.Equal("/trips/"+id, req.RequestUri!.AbsolutePath);
            Assert.Equal(attempt.ToString(), req.Headers.GetValues("X-Attempt").Single());
            return Task.FromResult(attempt < 3 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(
                    new { id, name = "Test", currency = "RUB", createdAt = DateTime.UtcNow, participantIds = new[]{id} }) });
        });
        var trip = await new TripsClient(handler.Client()).GetByIdAsync(id);
        Assert.Contains(id, trip.ParticipantIds);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task Write_DoesNotRetry()
    {
        using var handler = new Stub((_, req, _) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });
        var ex = await Assert.ThrowsAsync<CallFailure>(() =>
            new UsersClient(handler.Client()).RegisterAsync("Demo","demo@example.test","demo"));
        Assert.Equal(503, ex.Status);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task SlowRead_TimesOutAndStops()
    {
        using var handler = new Stub(async (_, _, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage();
        });
        var ex = await Assert.ThrowsAsync<CallFailure>(() => handler.Client().Read<object>("users/"));
        Assert.Equal(504, ex.Status);
        Assert.Equal(3, handler.Calls);
    }

    [Fact]
    public async Task DomainError_IsNotRetried()
    {
        using var handler = new Stub((_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
            { Content = JsonContent.Create(new Fault("InvalidExpenseException", "Bad amount")) }));
        await Assert.ThrowsAsync<TripSplit.BusinessLogic.Models.Exceptions.InvalidExpenseException>(
            () => handler.Client().Read<object>("expenses/"));
        Assert.Equal(1, handler.Calls);
    }
}
