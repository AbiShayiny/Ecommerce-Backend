using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BuyerProfileConcurrencyIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task StaleAndMalformedPreconditionsDoNotOverwriteOwnedProfile()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var token = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        var other = await fixture.CreateUserAsync(UserRoles.Buyer);
        var otherToken = fixture.IssueToken(other.UserId, UserRoles.Buyer);
        using var first = await Send(HttpMethod.Get, token);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var tag = Assert.IsType<EntityTagHeaderValue>(first.Headers.ETag).ToString();
        using var missing = await Send(HttpMethod.Put, token, body: Input("Missing"));
        Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        using var malformed = await Send(HttpMethod.Put, token, "W/\"invalid\"", Input("Invalid"));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        using var updated = await Send(HttpMethod.Put, token, tag, Input("Newer"));
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(tag, updated.Headers.ETag?.ToString());
        using var stale = await Send(HttpMethod.Put, token, tag, Input("Stale"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        using var current = await Send(HttpMethod.Get, token);
        Assert.Contains("Newer", await current.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        using var foreign = await Send(HttpMethod.Put, otherToken, tag, Input("Foreign"));
        Assert.Equal(HttpStatusCode.PreconditionFailed, foreign.StatusCode);
        using var anonymous = await Send(HttpMethod.Put, null, tag, Input("Anonymous"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task ConcurrentWritersWithSameVersionCannotBothSucceedAndRevokedSessionCannotWrite()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var token = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        using var read = await Send(HttpMethod.Get, token);
        var tag = Assert.IsType<EntityTagHeaderValue>(read.Headers.ETag).ToString();
        var responses = await Task.WhenAll(Send(HttpMethod.Put, token, tag, Input("First")),
            Send(HttpMethod.Put, token, tag, Input("Second")));
        try
        {
            Assert.Single(responses, result => result.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, result => result.StatusCode == HttpStatusCode.PreconditionFailed);
        }
        finally { foreach (var response in responses) response.Dispose(); }
        using var current = await Send(HttpMethod.Get, token);
        var currentTag = Assert.IsType<EntityTagHeaderValue>(current.Headers.ETag).ToString();
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.AuthSessions.Where(session => session.UserId == buyer.UserId)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAtUtc, DateTime.UtcNow));
        using var revoked = await Send(HttpMethod.Put, token, currentTag, Input("Revoked"));
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    private static object Input(string name) => new { fullName = name, phone = "0112345678", address = "Synthetic address", district = "Colombo" };

    private async Task<HttpResponseMessage> Send(HttpMethod method, string? token, string? tag = null, object? body = null)
    {
        using var request = new HttpRequestMessage(method, "/api/buyer/profile");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (tag is not null) request.Headers.TryAddWithoutValidation("If-Match", tag);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
