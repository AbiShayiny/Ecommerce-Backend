using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BiddingSettingsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string AdminRoute = "/api/admin/bidding/settings";
    private const string BuyerRoute = "/api/buyer/bidding/settings";

    [Fact]
    public async Task MigrationSeedsDefaultsAndOnlyOneConcurrentUpdateSucceeds()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrations = await fixture.GetAppliedMigrationsAsync();
        var settingsIndex = Array.FindIndex(migrations.ToArray(),
            migration => migration.EndsWith("_AddReverseBiddingSettings", StringComparison.Ordinal));
        Assert.True(settingsIndex > 0);
        Assert.Equal("20261206102442_AddAssistantMessages", migrations[settingsIndex - 1]);
        Assert.False(db.Database.HasPendingModelChanges());

        var migrator = db.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(migrations[settingsIndex - 1]);
            Assert.True(await db.Users.AsNoTracking().AnyAsync(user => user.Id == fixture.AdminUserId));
            Assert.Null(await db.Database.SqlQueryRaw<int?>(
                "SELECT OBJECT_ID(N'dbo.ReverseBiddingSettingsVersions') AS [Value]").SingleAsync());
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        var adminToken = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        using var initial = await SendAsync(HttpMethod.Get, AdminRoute, adminToken);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var seed = Assert.IsType<AdminBiddingSettingsResponse>(
            await initial.Content.ReadFromJsonAsync<AdminBiddingSettingsResponse>());
        Assert.Equal(1, seed.Id);
        Assert.Null(seed.ChangedByAdminUserId);
        Assert.Equal("Initial system configuration", seed.ChangeReason);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero), seed.EffectiveAtUtc);
        Assert.Equal(new BiddingSettingsResponse
        {
            MinimumDurationMinutes = 60,
            MaximumDurationMinutes = 10_080,
            DefaultDurationMinutes = 1_440,
            AwardWindowMinutes = 2_880,
            AllowScheduledBidding = true,
            AllowExtensions = true,
            MaximumExtensions = 1,
            MaximumExtensionMinutes = 1_440,
            EnableDeadlineReminders = true,
            ReminderBeforeMinutes = 30
        }, seed.Settings);

        var update = new UpdateBiddingSettingsRequest
        {
            ExpectedCurrentVersionId = seed.Id,
            ChangeReason = "  Adjust the default duration  ",
            Settings = seed.Settings with { DefaultDurationMinutes = 720 }
        };
        using var invalid = await SendAsync(HttpMethod.Put, AdminRoute, adminToken,
            update with { Settings = update.Settings with { DefaultDurationMinutes = 1 } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var results = await Task.WhenAll(
            SendAsync(HttpMethod.Put, AdminRoute, adminToken, update),
            SendAsync(HttpMethod.Put, AdminRoute, adminToken, update));
        using var first = results[0];
        using var second = results[1];
        var winner = Assert.Single(results, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        var updated = Assert.IsType<AdminBiddingSettingsResponse>(
            await winner.Content.ReadFromJsonAsync<AdminBiddingSettingsResponse>());
        Assert.Equal(fixture.AdminUserId, updated.ChangedByAdminUserId);
        Assert.Equal("Adjust the default duration", updated.ChangeReason);
        Assert.Equal(update.Settings, updated.Settings);

        using var current = await SendAsync(HttpMethod.Get, AdminRoute, adminToken);
        Assert.Equal(updated, await current.Content.ReadFromJsonAsync<AdminBiddingSettingsResponse>());
        using var stale = await SendAsync(HttpMethod.Put, AdminRoute, adminToken, update);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        var history = await db.ReverseBiddingSettingsVersions.AsNoTracking().OrderBy(version => version.Id).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.Equal(seed.Id, history[0].Id);
        Assert.Equal(seed.ChangeReason, history[0].ChangeReason);
        Assert.Equal(seed.Settings.DefaultDurationMinutes, history[0].DefaultDurationMinutes);
        Assert.Equal(seed.Id, history[1].PreviousVersionId);
        var updateError = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "UPDATE [dbo].[ReverseBiddingSettingsVersions] SET [ChangeReason] = 'Overwritten' WHERE [Id] = 1"));
        Assert.Equal(51000, updateError.Number);
        var deleteError = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM [dbo].[ReverseBiddingSettingsVersions] WHERE [Id] = {updated.Id}"));
        Assert.Equal(51000, deleteError.Number);
    }

    [Fact]
    public async Task EndpointsRequireTheirOwnRolesAndBuyerReceivesOnlyConfiguration()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var buyerToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
        var adminToken = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);

        using var anonymousAdmin = await SendAsync(HttpMethod.Get, AdminRoute);
        using var anonymousUpdate = await SendAsync(HttpMethod.Put, AdminRoute);
        using var anonymousBuyer = await SendAsync(HttpMethod.Get, BuyerRoute);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousBuyer.StatusCode);

        using var buyerAdmin = await SendAsync(HttpMethod.Get, AdminRoute, buyerToken);
        using var buyerUpdate = await SendAsync(HttpMethod.Put, AdminRoute, buyerToken);
        using var adminBuyer = await SendAsync(HttpMethod.Get, BuyerRoute, adminToken);
        Assert.Equal(HttpStatusCode.Forbidden, buyerAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, buyerUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, adminBuyer.StatusCode);

        using var response = await SendAsync(HttpMethod.Get, BuyerRoute, buyerToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[]
        {
            "allowExtensions", "allowScheduledBidding", "awardWindowMinutes", "defaultDurationMinutes",
            "enableDeadlineReminders", "maximumDurationMinutes", "maximumExtensionMinutes",
            "maximumExtensions", "minimumDurationMinutes", "reminderBeforeMinutes"
        }, json.RootElement.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string route, string? token = null, UpdateBiddingSettingsRequest? body = null)
    {
        using var request = new HttpRequestMessage(method, route);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await fixture.Client.SendAsync(request);
    }
}
