using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BiddingRequestsIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string Route = "/api/buyer/bidding/requests";
    private const string Settings = "/api/admin/bidding/settings";

    [Fact]
    public async Task VersionTwoListingUsesStringIdsAndKeepsBuyerIsolation()
    {
        var buyer=await NewBuyer(); var other=await NewBuyer();
        var draft=await Create(buyer,Draft());
        var mine=await Read<BiddingRequestPageV2>(HttpStatusCode.OK,HttpMethod.Get,Route+"/v2",buyer);
        Assert.Contains(mine.Items,item=>item.Id==draft.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var detail=await Read<BiddingRequestDetailV2>(HttpStatusCode.OK,HttpMethod.Get,Route+"/v2/"+draft.Id,buyer);
        Assert.Equal(draft.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),detail.Id);
        Assert.All(detail.Items,item=>Assert.True(long.TryParse(item.Id,out _)));
        await Expect(HttpStatusCode.NotFound,HttpMethod.Get,Route+"/v2/"+draft.Id,other);
        var lifecycle=await Read<AdminBiddingLifecycleV2>(HttpStatusCode.OK,HttpMethod.Get,Route+"/v2/"+draft.Id+"/lifecycle",buyer);
        Assert.Equal(detail.Id,lifecycle.BiddingRequestId);
        var timeline=await Read<BiddingTimelineResponseV2>(HttpStatusCode.OK,HttpMethod.Get,Route+"/v2/"+draft.Id+"/timeline?page=1&pageSize=1",buyer);
        Assert.Equal(detail.Id,timeline.BiddingRequestId);
        Assert.Equal(1,timeline.Page);
        await Expect(HttpStatusCode.NotFound,HttpMethod.Get,Route+"/v2/"+draft.Id+"/lifecycle",other);
        await Expect(HttpStatusCode.NotFound,HttpMethod.Get,Route+"/v2/"+draft.Id+"/timeline",other);
        await Expect(HttpStatusCode.Unauthorized,HttpMethod.Get,Route+"/v2/"+draft.Id+"/timeline",null);
        var theirs=await Read<BiddingRequestPageV2>(HttpStatusCode.OK,HttpMethod.Get,Route+"/v2",other);
        Assert.DoesNotContain(theirs.Items,item=>item.Id==draft.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Expect(HttpStatusCode.Unauthorized,HttpMethod.Get,Route+"/v2",null);
    }

    [Fact]
    public async Task VersionTwoDraftMutationsPreserveInt64IdsAsDecimalStrings()
    {
        var buyer = await NewBuyer();
        var input = DraftV2();
        var created = await Read<BiddingRequestDetailV2>(HttpStatusCode.Created, HttpMethod.Post, Route + "/v2", buyer, input);
        Assert.True(long.TryParse(created.Id, out var requestId));
        Assert.Equal(requestId.ToString(System.Globalization.CultureInfo.InvariantCulture), created.Id);
        var edit = input with
        {
            Title = "Updated synthetic request",
            RowVersion = created.RowVersion,
            Items = created.Items.Select(item => new BiddingRequestItemInputV2
            {
                Id = item.Id, CategoryId = item.CategoryId, ReferenceProductId = item.ReferenceProductId,
                ProductName = item.ProductName, Quantity = item.Quantity + 1,
                Specifications = item.Specifications, TargetBudget = item.TargetBudget
            }).ToArray()
        };
        var updated = await Read<BiddingRequestDetailV2>(HttpStatusCode.OK, HttpMethod.Put,
            $"{Route}/v2/{created.Id}", buyer, edit);
        Assert.Equal(created.Id, updated.Id);
        Assert.Equal(created.Items[0].Id, updated.Items[0].Id);
        Assert.Equal("Updated synthetic request", updated.Title);

        var tooLarge = edit with
        {
            Items = [edit.Items[0] with { Id = "9223372036854775808" }]
        };
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Put, $"{Route}/v2/{created.Id}", buyer, tooLarge);

        var deletePath = $"{Route}/v2/{created.Id}?rowVersion={Uri.EscapeDataString(Convert.ToBase64String(updated.RowVersion))}";
        await Expect(HttpStatusCode.NoContent, HttpMethod.Delete, deletePath, buyer);
    }

    [Fact]
    public async Task VersionTwoLifecycleMutationsUseExactIdsOwnershipAndCurrentRowVersions()
    {
        var buyer = await NewBuyer();
        var other = await NewBuyer();
        var draft = await Read<BiddingRequestDetailV2>(HttpStatusCode.Created, HttpMethod.Post, Route + "/v2", buyer, DraftV2());
        Assert.True(long.TryParse(draft.Id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id));
        var publishPath = $"{Route}/v2/{draft.Id}/publish";
        var operationId = Guid.NewGuid();
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, publishPath, other, new { operationId, rowVersion = draft.RowVersion });
        var published = await Read<BiddingRequestDetailV2>(HttpStatusCode.OK, HttpMethod.Post, publishPath, buyer,
            new { operationId, rowVersion = draft.RowVersion });
        var recoveredPublish = await Read<BiddingRequestDetailV2>(HttpStatusCode.OK, HttpMethod.Post, publishPath, buyer,
            new { operationId, rowVersion = draft.RowVersion });
        Assert.Equal(published.Id, recoveredPublish.Id);
        var duplicates = await Task.WhenAll(
            Send(HttpMethod.Post, publishPath, buyer, new { operationId, rowVersion = draft.RowVersion }),
            Send(HttpMethod.Post, publishPath, buyer, new { operationId, rowVersion = draft.RowVersion }));
        using var duplicateA = duplicates[0];
        using var duplicateB = duplicates[1];
        Assert.All(duplicates, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var duplicateBodies = await Task.WhenAll(duplicates.Select(response => response.Content.ReadFromJsonAsync<BiddingRequestDetailV2>()));
        Assert.All(duplicateBodies, body => Assert.Equal(published.Id, body!.Id));
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, publishPath, buyer,
            new { operationId, rowVersion = new byte[8] });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, publishPath, buyer,
            new { operationId, rowVersion = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 } });
        await using (var receiptScope = fixture.Services.CreateAsyncScope())
        {
            var db = receiptScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var receipt = await db.BiddingOperationReceipts.SingleAsync(row => row.OperationId == operationId);
            Assert.Equal(id, receipt.BiddingRequestId);
            Assert.Equal("publish", receipt.Action);
            Assert.Null(receipt.AwardId);
            Assert.NotNull(receipt.ResponseJson);
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { action = "publish", id, rowVersion = draft.RowVersion }));
            using var lookup = new HttpRequestMessage(HttpMethod.Get, $"/api/bidding/operations/{operationId:D}?requestId={id}&action=publish");
            lookup.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", buyer);
            lookup.Headers.Add("Bidding-Intent-Hash", Convert.ToHexString(hash));
            using var found = await fixture.Client.SendAsync(lookup);
            Assert.Equal(HttpStatusCode.OK, found.StatusCode);
            var body = await found.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            Assert.Equal(draft.Id, body.GetProperty("result").GetProperty("id").GetString());
        }
        Assert.Equal(id.ToString(System.Globalization.CultureInfo.InvariantCulture), published.Id);

        var extendPath = $"{Route}/v2/{published.Id}/extend";
        var extendOperationId = Guid.NewGuid();
        var extension = await Read<BiddingExtensionResponseV2>(HttpStatusCode.OK, HttpMethod.Post, extendPath, buyer,
            new { operationId = extendOperationId, rowVersion = published.RowVersion, extensionMinutes = 10, reason = "Synthetic extension" });
        Assert.Equal(published.Id, extension.BiddingRequestId);
        var recoveredExtension = await Read<BiddingExtensionResponseV2>(HttpStatusCode.OK, HttpMethod.Post, extendPath, buyer,
            new { operationId = extendOperationId, rowVersion = published.RowVersion, extensionMinutes = 10, reason = "Synthetic extension" });
        await BiddingReceiptAssertions.Verify(fixture, extendOperationId, id, "extend", buyer);
        Assert.Equal(extension.NewEndAtUtc, recoveredExtension.NewEndAtUtc);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, extendPath, buyer,
            new { operationId = extendOperationId, rowVersion = published.RowVersion, extensionMinutes = 11, reason = "Synthetic extension" });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Route}/v2/{published.Id}/cancel", buyer,
            new { operationId = Guid.NewGuid(), rowVersion = published.RowVersion, reason = "Synthetic cancellation" });
        var cancelOperationId = Guid.NewGuid();
        var cancelled = await Read<BiddingRequestDetailV2>(HttpStatusCode.OK, HttpMethod.Post,
            $"{Route}/v2/{published.Id}/cancel", buyer,
            new { operationId = cancelOperationId, rowVersion = extension.RowVersion, reason = "Synthetic cancellation" });
        Assert.Equal(published.Id, cancelled.Id);
        Assert.Equal("Cancelled", cancelled.Status.ToString());
        await BiddingReceiptAssertions.Verify(fixture, cancelOperationId, id, "cancel", buyer);
        var replay = await Read<BiddingRequestDetailV2>(HttpStatusCode.OK, HttpMethod.Post,
            $"{Route}/v2/{published.Id}/cancel", buyer,
            new { operationId = cancelOperationId, rowVersion = extension.RowVersion, reason = "Synthetic cancellation" });
        Assert.Equal(cancelled.CancelledAtUtc, replay.CancelledAtUtc);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Route}/v2/{published.Id}/cancel", buyer,
            new { operationId = cancelOperationId, rowVersion = extension.RowVersion, reason = "Changed cancellation" });
        await using (var receiptScope = fixture.Services.CreateAsyncScope())
        {
            var db = receiptScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal("cancel", (await db.BiddingOperationReceipts.SingleAsync(row => row.OperationId == cancelOperationId)).Action);
            Assert.Equal("extend", (await db.BiddingOperationReceipts.SingleAsync(row => row.OperationId == extendOperationId)).Action);
        }
    }

    [Fact]
    public async Task MigrationRollsBackAndReappliesWithSettingsPreserved()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var index = Array.FindIndex(migrations, migration => migration.EndsWith("_AddBuyerBiddingRequests", StringComparison.Ordinal));
        Assert.True(index > 0);
        Assert.EndsWith("_AddReverseBiddingSettings", migrations[index - 1]);
        Assert.False(db.Database.HasPendingModelChanges());
        var migrator = db.GetService<IMigrator>();
        try
        {
            // This legacy rollback scenario exercises the old schema with the new inbox empty.
            await db.Notifications.Where(row => row.NotificationType == Ecommerce_Backend.Domain.Entities.Notification.NotificationType.BiddingUpdate)
                .ExecuteDeleteAsync();
            await migrator.MigrateAsync(migrations[index - 1]);
            Assert.True(await db.ReverseBiddingSettingsVersions.AnyAsync());
            Assert.Null(await db.Database.SqlQueryRaw<int?>(
                "SELECT OBJECT_ID(N'dbo.BiddingRequests') AS [Value]").SingleAsync());
        }
        finally
        {
            await migrator.MigrateAsync();
        }

        Assert.Equal(migrations, (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task OwnershipAndRolesApplyToEveryRoute()
    {
        var buyer = await NewBuyer();
        var other = await NewBuyer();
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var adminToken = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var draft = await Create(buyer, Draft());
        var path = $"{Route}/{draft.Id}";
        var versioned = Draft() with { RowVersion = draft.RowVersion };
        (HttpMethod Method, string Path, object? Body)[] ownedRoutes =
        [
            (HttpMethod.Get, path, null),
            (HttpMethod.Put, path, versioned),
            (HttpMethod.Delete, DeletePath(draft), null),
            (HttpMethod.Post, path + "/publish", new { operationId = Guid.NewGuid(), draft.RowVersion }),
            (HttpMethod.Post, path + "/cancel", new { operationId = Guid.NewGuid(), draft.RowVersion, reason = "Cancelled" })
        ];

        foreach (var endpoint in ownedRoutes)
            await Expect(HttpStatusCode.NotFound, endpoint.Method, endpoint.Path, other, endpoint.Body);

        foreach (var endpoint in ownedRoutes.Concat([
            (HttpMethod.Get, Route, null), (HttpMethod.Post, Route, Draft())]))
        {
            await Expect(HttpStatusCode.Unauthorized, endpoint.Method, endpoint.Path, null, endpoint.Body);
            await Expect(HttpStatusCode.Forbidden, endpoint.Method, endpoint.Path, adminToken, endpoint.Body);
            await Expect(HttpStatusCode.Forbidden, endpoint.Method, endpoint.Path, supplierToken, endpoint.Body);
        }

        var forged = new { title = "Forged", deliveryLocation = "Colombo", items = Draft().Items, buyerId = int.MaxValue };
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, Route, buyer, forged);
        var others = await Read<BiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get, Route, other);
        Assert.Empty(others.Items);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Route}/{long.MaxValue}", buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Route}/0", buyer);
    }

    [Fact]
    public async Task LifecycleUsesOwnershipAndReturnsOnlyBuyerDashboardFields()
    {
        var buyer = await NewBuyer();
        var other = await NewBuyer();
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var draft = await Create(buyer, Draft());
        var path = $"{Route}/{draft.Id}/lifecycle";

        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, supplierToken);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, admin);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path + "?buyerId=1", other);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Route}/{long.MaxValue}/lifecycle", buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Route}/0/lifecycle", buyer);

        using var raw = await Send(HttpMethod.Get, path, buyer, null);
        Assert.Equal(HttpStatusCode.OK, raw.StatusCode);
        Assert.True(raw.Headers.CacheControl?.NoStore);
        var json = await raw.Content.ReadFromJsonAsync<JsonElement>();
        var response = json.Deserialize<BiddingLifecycleResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(draft.Id, response.BiddingRequestId);
        Assert.Equal(BiddingRequestStatus.Draft, response.Status);
        Assert.Equal(draft.CreatedAtUtc, response.Timestamps.CreatedAtUtc);
        Assert.Equal(draft.RowVersion, response.RowVersion);
        Assert.Equal(TimeSpan.Zero, response.ServerTimeUtc.Offset);
        Assert.Null(response.PinnedSettings);
        Assert.Null(response.Timestamps.PublishedAtUtc);
        Assert.Null(response.Timestamps.AwardDeadlineUtc);
        Assert.Equal(new BiddingLifecycleCountdowns(null, null, null), response.Countdowns);
        Assert.True(response.Actions.CanEditDraft && response.Actions.CanDeleteDraft && response.Actions.CanPublish);
        Assert.False(response.Actions.CanCancel || response.Actions.CanCompare || response.Actions.CanViewRanking);
        Assert.Equal(0, response.Quotations.TotalQuotationCount);
        Assert.Equal(new[]
        {
            "actions", "biddingRequestId", "countdowns", "durationMinutes", "extensions", "futureActions", "pinnedSettings",
            "quotations", "rowVersion", "serverTimeUtc", "status", "timestamps", "totalEffectiveDurationMinutes"
        }.Order(), json.EnumerateObject().Select(property => property.Name).Order());

        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths[Route + "/{id}/lifecycle"].Operations![HttpMethod.Get];
        Assert.Equal(new[] { "200", "400", "401", "403", "404" }, operation.Responses!.Keys.Order());
        Assert.Equal("id", Assert.Single(operation.Parameters!).Name);
    }

    [Fact]
    public async Task LifecycleRespectsExactBoundariesAndPreservesStoredTerminalStates()
    {
        var buyer = await NewBuyer();
        var request = await Publish(buyer, await Create(buyer,
            Draft() with { RequestedStartAtUtc = DateTimeOffset.UtcNow.AddDays(2) }));
        var path = $"{Route}/{request.Id}/lifecycle";
        var scheduled = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(BiddingRequestStatus.Scheduled, scheduled.Status);
        Assert.True(scheduled.Countdowns.SecondsUntilStart > 0);
        Assert.True(scheduled.Actions.CanCancel);
        Assert.False(scheduled.Actions.CanPublish || scheduled.Actions.CanCompare || scheduled.Actions.CanViewRanking);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, $"{Route}/{request.Id}/comparison", buyer);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Get, $"{Route}/{request.Id}/ranking", buyer);

        await using var scope = fixture.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var buyerId = await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.BuyerId).SingleAsync();

        var opened = await At(request.StartAtUtc!.Value);
        Assert.Equal(BiddingRequestStatus.Open, opened.Status);
        Assert.Equal(request.StartAtUtc, opened.ServerTimeUtc);
        Assert.Equal(0L, opened.Countdowns.SecondsUntilStart);
        Assert.Equal(request.DurationMinutes!.Value * 60L, opened.Countdowns.SecondsUntilClose);
        Assert.True(opened.Actions.CanCompare && opened.Actions.CanViewRanking);
        var closed = await At(request.EndAtUtc!.Value);
        Assert.Equal(BiddingRequestStatus.Closed, closed.Status);
        Assert.Equal(request.EndAtUtc, closed.ServerTimeUtc);
        Assert.Equal(0L, closed.Countdowns.SecondsUntilClose);
        Assert.False(closed.Actions.CanCancel);
        Assert.True(closed.Actions.CanCompare && closed.Actions.CanViewRanking);
        Assert.Equal(request.RowVersion, closed.RowVersion);
        Assert.Equal(BiddingRequestStatus.Scheduled,
            await db.BiddingRequests.Where(row => row.Id == request.Id).Select(row => row.Status).SingleAsync());

        foreach (var status in new[] { BiddingRequestStatus.Awarded, BiddingRequestStatus.Expired })
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.BiddingRequests SET Status = {(int)status} WHERE Id = {request.Id}");
            var terminal = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
            Assert.Equal(status, terminal.Status);
            Assert.Equal(new BiddingLifecycleCountdowns(null, null, null), terminal.Countdowns);
            Assert.False(terminal.Actions.CanCancel || terminal.Actions.CanCompare || terminal.Actions.CanViewRanking);
        }

        async Task<BiddingLifecycleResponse> At(DateTimeOffset now)
        {
            var service = ActivatorUtilities.CreateInstance<BiddingRequestService>(services, new LifecycleClock(now));
            return (await service.GetLifecycleAsync(buyerId, request.Id, default))!;
        }
    }

    private sealed class LifecycleClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task TimelineUsesBuyerOwnershipAndShowsOnlyPersistedDraftCreation()
    {
        var buyer = await NewBuyer();
        var other = await NewBuyer();
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var draft = await Create(buyer, Draft());
        var path = $"{Route}/{draft.Id}/timeline";

        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Get, path, null);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, supplierToken);
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, path, admin);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path + "?buyerId=1", other);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Route}/{long.MaxValue}/timeline", buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, $"{Route}/0/timeline", buyer);
        foreach (var query in new[] { "page=0", "pageSize=0", "pageSize=101", "page=2147483647", "page=invalid" })
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, path + "?" + query, buyer);

        var timeline = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        var created = Assert.Single(timeline.HistoricalEvents);
        Assert.Equal(draft.Id, timeline.BiddingRequestId);
        Assert.Equal(BiddingRequestStatus.Draft, timeline.EffectiveStatus);
        Assert.Equal(BiddingTimelineEventType.RequestCreated, created.EventType);
        Assert.Equal(BiddingTimelineEventSource.Persisted, created.EventSource);
        Assert.Equal(draft.CreatedAtUtc, created.OccurredAtUtc);
        Assert.Equal(UserRoles.Buyer, created.ActorRole);
        Assert.Empty(timeline.UpcomingMilestones);
        Assert.Equal(1, timeline.Page);
        Assert.Equal(25, timeline.PageSize);
        Assert.Equal(1, timeline.TotalEventCount);

        using var scope = fixture.Services.CreateScope();
        var document = scope.ServiceProvider.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var operation = document.Paths[Route + "/{id}/timeline"].Operations![HttpMethod.Get];
        Assert.Equal(new[] { "200", "400", "401", "403", "404" }, operation.Responses!.Keys.Order());
        Assert.Equal(new[] { "id", "page", "pagesize" },
            operation.Parameters!.Select(parameter => parameter.Name!.ToLowerInvariant()).Order());
    }

    [Fact]
    public async Task TimelineSeparatesScheduledMilestonesFromCancellationHistory()
    {
        var buyer = await NewBuyer();
        var scheduled = await Publish(buyer, await Create(buyer, Draft() with
        {
            RequestedStartAtUtc = DateTimeOffset.UtcNow.AddDays(2)
        }));
        var path = $"{Route}/{scheduled.Id}/timeline";
        var upcoming = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(BiddingRequestStatus.Scheduled, upcoming.EffectiveStatus);
        Assert.Equal(new[] { BiddingTimelineEventType.RequestCreated, BiddingTimelineEventType.RequestPublished },
            upcoming.HistoricalEvents.Select(row => row.EventType));
        Assert.Equal(scheduled.PublishedAtUtc, upcoming.HistoricalEvents[1].OccurredAtUtc);
        Assert.Equal(new BiddingTimelineMilestone(BiddingTimelineMilestoneType.ScheduledOpening, scheduled.StartAtUtc!.Value),
            upcoming.UpcomingMilestones[0]);
        Assert.All(upcoming.UpcomingMilestones, milestone => Assert.True(milestone.ExpectedAtUtc > upcoming.ServerTimeUtc));

        var cancelled = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post,
            $"{Route}/{scheduled.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), scheduled.RowVersion, reason = "Change of plans" });
        var timeline = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get, path, buyer);
        Assert.Equal(BiddingRequestStatus.Cancelled, timeline.EffectiveStatus);
        Assert.Empty(timeline.UpcomingMilestones);
        Assert.Equal(3, timeline.TotalEventCount);
        var cancellation = timeline.HistoricalEvents[^1];
        Assert.Equal(BiddingTimelineEventType.RequestCancelled, cancellation.EventType);
        Assert.Equal(BiddingTimelineEventSource.Persisted, cancellation.EventSource);
        Assert.Equal(cancelled.CancelledAtUtc, cancellation.OccurredAtUtc);
        Assert.Equal(cancelled.CancellationReason, cancellation.Reason);

        var closed = await Publish(buyer, await Create(buyer, Draft()));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.BiddingRequests SET Status = {(int)BiddingRequestStatus.Closed} WHERE Id = {closed.Id}");
        var closedTimeline = await Read<BiddingTimelineResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Route}/{closed.Id}/timeline", buyer);
        Assert.Equal(BiddingRequestStatus.Closed, closedTimeline.EffectiveStatus);
        Assert.Equal(BiddingTimelineMilestoneType.CalculatedAwardDeadline,
            Assert.Single(closedTimeline.UpcomingMilestones).MilestoneType);
        Assert.DoesNotContain(closedTimeline.HistoricalEvents, row => row.EventType == BiddingTimelineEventType.BiddingClosed);
    }

    [Fact]
    public async Task CreatesSingleAndMultipleItemsAndListsStably()
    {
        var buyer = await NewBuyer();
        var first = await Create(buyer, Draft());
        var second = await Create(buyer, Draft() with
        {
            Items = [Draft().Items[0], Draft().Items[0] with { ProductName = "Monitor", Quantity = 3 }]
        });
        Assert.Single(first.Items);
        Assert.Equal(2, second.Items.Count);
        Assert.Equal(2, second.Items.Select(item => item.Id).Distinct().Count());
        Assert.Equal(new[] { 0, 1 }, second.Items.Select(item => item.DisplayOrder));
        var retrieved = await Get(buyer, second.Id);
        Assert.Equal(second.Items.ToArray(), retrieved.Items.ToArray());
        Assert.Null(retrieved.SettingsVersionId);
        var page1 = await Read<BiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get, Route + "?pageSize=1&status=Draft", buyer);
        var page2 = await Read<BiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get, Route + "?pageSize=1&page=2&status=Draft", buyer);
        Assert.Equal(2, page1.TotalCount);
        Assert.Equal(second.Id, Assert.Single(page1.Items).Id);
        Assert.Equal(2, page1.Items[0].ItemCount);
        Assert.Equal(first.Id, Assert.Single(page2.Items).Id);
        var empty = await Read<BiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get, Route + "?status=Open", buyer);
        Assert.Empty(empty.Items);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, Route + "?pageSize=101", buyer);
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, Route + "?status=99", buyer);
    }

    [Fact]
    public async Task ValidatesRequirementsAndReferenceCatalogueVisibility()
    {
        var buyer = await NewBuyer();
        var draft = Draft();
        var item = draft.Items[0];
        foreach (var invalid in new[]
        {
            draft with { Title = " ", Items = [] },
            draft with { DeliveryLocation = "" },
            draft with { Items = [] },
            draft with { Items = [null!] },
            draft with { Items = [item with { Specifications = " " }] },
            draft with { Items = [item with { ProductName = " " }] },
            draft with { Items = [item with { Quantity = 0 }] },
            draft with { TargetBudget = -1 },
            draft with { Items = [item with { TargetBudget = 1.001m }] },
            draft with { Items = [item with { CategoryId = int.MaxValue }] },
            draft with { Items = [item with { ReferenceProductId = int.MaxValue }] },
            draft with { Items = [item with { Id = 1 }] }
        })
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, Route, buyer, invalid);

        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [fixture.RegistrationCategoryId]);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var category = await db.Set<CategoryEntity>().SingleAsync(node => node.Id == fixture.RegistrationCategoryId);
        var alternate = new CategoryEntity { Name = "Alternative", Code = $"alternate-{Guid.NewGuid():N}", ParentId = category.ParentId };
        var product = new ProductEntity
        {
            SupplierId = supplier.SupplierId, CategoryId = category.Id, Name = "Reference",
            Description = "Reference only", Price = 500, StockQuantity = 0, CreatedAt = DateTime.UtcNow
        };
        db.AddRange(alternate, product);
        await db.SaveChangesAsync();
        var reference = item with { ReferenceProductId = product.Id };
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, Route, buyer, draft with { Items = [reference] });
        db.Entry(product).Property(nameof(ProductEntity.Status)).CurrentValue =
            Ecommerce_Backend.Domain.Enums.Product.ProductStatus.Published;
        var secondProduct = new ProductEntity
        {
            SupplierId = supplier.SupplierId, CategoryId = alternate.Id, Name = "Second reference",
            Description = "Reference only", Price = 700, StockQuantity = 0, CreatedAt = DateTime.UtcNow
        };
        db.Add(secondProduct);
        db.Entry(secondProduct).Property(nameof(ProductEntity.Status)).CurrentValue =
            Ecommerce_Backend.Domain.Enums.Product.ProductStatus.Published;
        await db.SaveChangesAsync();
        var secondReference = item with { CategoryId = alternate.Id, ReferenceProductId = secondProduct.Id };
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, Route, buyer,
            draft with { Items = [reference, secondReference, reference with { CategoryId = alternate.Id }] });
        var repository = scope.ServiceProvider.GetRequiredService<IProductRepository>();
        fixture.CommandInterceptor.ResetQueryCount();
        var categories = await repository.GetPublishedReferenceCategoriesAsync(
            [product.Id, secondProduct.Id], [category.Id, alternate.Id], default);
        Assert.Equal(1, fixture.CommandInterceptor.QueryCount);
        Assert.Equal(category.Id, categories[product.Id]);
        Assert.Equal(alternate.Id, categories[secondProduct.Id]);
        var accepted = await Create(buyer, draft with { Items = [reference, secondReference] });
        Assert.Equal(new int?[] { product.Id, secondProduct.Id },
            accepted.Items.Select(requirement => requirement.ReferenceProductId));
    }

    [Fact]
    public async Task EditsItemsAtomicallyRejectsForeignIdsAndDeletesOnlyDrafts()
    {
        var buyer = await NewBuyer();
        var original = await Create(buyer, Draft() with { Items = [Draft().Items[0], Draft().Items[0]] });
        var other = await Create(buyer, Draft());
        var path = $"{Route}/{original.Id}";
        var retained = Draft().Items[0] with { Id = original.Items[1].Id, Quantity = 9 };
        var edit = Draft() with { RowVersion = original.RowVersion, Items = [retained, Draft().Items[0]] };
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Put, path, buyer, edit with { Items = [retained, retained] });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Put, path, buyer,
            edit with { Items = [retained with { Id = other.Items[0].Id }] });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Put, path, buyer,
            edit with { Title = "Must not persist", Items = [retained, Draft().Items[0] with { CategoryId = int.MaxValue }] });
        var unchanged = await Get(buyer, original.Id);
        Assert.Equal(original.Title, unchanged.Title);
        Assert.Equal(original.RowVersion, unchanged.RowVersion);
        Assert.Equal(original.Items.ToArray(), unchanged.Items.ToArray());

        var edits = await Task.WhenAll(Send(HttpMethod.Put, path, buyer, edit),
            Send(HttpMethod.Put, path, buyer, edit with { Title = "Concurrent edit" }));
        using var first = edits[0];
        using var second = edits[1];
        var winner = Assert.Single(edits, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(edits, response => response.StatusCode == HttpStatusCode.Conflict);
        var updated = (await winner.Content.ReadFromJsonAsync<BiddingRequestResponse>())!;
        Assert.Equal(retained.Id, updated.Items[0].Id);
        Assert.Equal(9, updated.Items[0].Quantity);
        Assert.DoesNotContain(updated.Items, item => item.Id == original.Items[0].Id);
        Assert.NotEqual(original.RowVersion, updated.RowVersion);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Delete, DeletePath(original), buyer);
        await Expect(HttpStatusCode.NoContent, HttpMethod.Delete, DeletePath(updated), buyer);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Get, path, buyer);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.BiddingRequestItems.AnyAsync(item => item.BiddingRequestId == original.Id));
    }

    [Fact]
    public async Task PublishesAgainstCurrentSettingsAndPreservesThePinnedVersion()
    {
        var buyer = await NewBuyer();
        var admin = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);
        var original = await Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Get, Settings, admin);
        var policy = await UpdateSettings(admin, original, original.Settings with
        {
            MinimumDurationMinutes = 60, MaximumDurationMinutes = 240, DefaultDurationMinutes = 120,
            MaximumExtensionMinutes = 60, AllowScheduledBidding = true
        });

        foreach (var invalid in new[]
        {
            Draft() with { DurationMinutes = 59 }, Draft() with { DurationMinutes = 241 },
            Draft() with { RequestedStartAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5) },
            Draft() with { RequestedStartAtUtc = DateTimeOffset.MaxValue }
        })
        {
            var draft = await Create(buyer, invalid);
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Route}/{draft.Id}/publish", buyer, new { operationId = Guid.NewGuid(), draft.RowVersion });
            var unchanged = await Get(buyer, draft.Id);
            Assert.Equal(BiddingRequestStatus.Draft, unchanged.Status);
            Assert.Equal(draft.RowVersion, unchanged.RowVersion);
            Assert.Null(unchanged.SettingsVersionId);
            Assert.Null(unchanged.PublishedAtUtc);
            Assert.Equal(draft.Items.ToArray(), unchanged.Items.ToArray());
        }

        var immediate = await Create(buyer, Draft());
        var before = DateTimeOffset.UtcNow;
        var publishOperationId = Guid.NewGuid();
        var publishIntent = new { operationId = publishOperationId, immediate.RowVersion };
        var race = await Task.WhenAll(
            Send(HttpMethod.Post, $"{Route}/{immediate.Id}/publish", buyer, publishIntent),
            Send(HttpMethod.Post, $"{Route}/{immediate.Id}/publish", buyer, publishIntent));
        using var first = race[0];
        using var second = race[1];
        Assert.All(race, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var publishResults = await Task.WhenAll(race.Select(response => response.Content.ReadFromJsonAsync<BiddingRequestResponse>()));
        Assert.Equal(publishResults[0]!.Id, publishResults[1]!.Id);
        var published = publishResults[0]!;
        Assert.Equal(BiddingRequestStatus.Open, published.Status);
        Assert.Equal(120, published.DurationMinutes);
        Assert.Equal(policy.Id, published.SettingsVersionId);
        Assert.InRange(published.StartAtUtc!.Value, before, DateTimeOffset.UtcNow);
        Assert.Equal(published.PublishedAtUtc, published.StartAtUtc);
        Assert.Equal(published.StartAtUtc!.Value.AddMinutes(120), published.EndAtUtc);
        Assert.Equal(TimeSpan.Zero, published.StartAtUtc.Value.Offset);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Put, $"{Route}/{published.Id}", buyer,
            Draft() with { RowVersion = published.RowVersion });
        await Expect(HttpStatusCode.Conflict, HttpMethod.Delete, DeletePath(published), buyer);

        var future = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(5.5));
        var scheduledDraft = await Create(buyer, Draft() with { RequestedStartAtUtc = future, DurationMinutes = 240 });
        var scheduled = await Publish(buyer, scheduledDraft);
        Assert.Equal(BiddingRequestStatus.Scheduled, scheduled.Status);
        Assert.Equal(future.ToUniversalTime(), scheduled.StartAtUtc);
        Assert.Equal(TimeSpan.Zero, scheduled.StartAtUtc!.Value.Offset);
        Assert.Equal(future.AddMinutes(240).ToUniversalTime(), scheduled.EndAtUtc);
        Assert.Equal(policy.Id, scheduled.SettingsVersionId);

        var nextPolicy = await UpdateSettings(admin, policy, policy.Settings with
        {
            AllowScheduledBidding = false, DefaultDurationMinutes = 90, AwardWindowMinutes = 60,
            AllowExtensions = false, EnableDeadlineReminders = false
        });
        var blocked = await Create(buyer, Draft() with { RequestedStartAtUtc = future });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Route}/{blocked.Id}/publish", buyer, new { blocked.RowVersion });
        Assert.Equal(blocked.RowVersion, (await Get(buyer, blocked.Id)).RowVersion);
        var stillPinned = await Get(buyer, published.Id);
        Assert.Equal(policy.Id, stillPinned.SettingsVersionId);
        Assert.Equal(published.StartAtUtc, stillPinned.StartAtUtc);
        Assert.Equal(published.EndAtUtc, stillPinned.EndAtUtc);
        var lifecycle = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Route}/{published.Id}/lifecycle", buyer);
        var pinned = lifecycle.PinnedSettings!;
        Assert.Equal(policy.Id, pinned.SettingsVersionId);
        Assert.Equal(policy.Settings.AwardWindowMinutes, pinned.AwardWindowMinutes);
        Assert.Equal(policy.Settings.MaximumExtensionMinutes, pinned.MaximumExtensionMinutes);
        Assert.Equal(policy.Settings.MaximumExtensions, pinned.MaximumExtensions);
        Assert.Equal(policy.Settings.ReminderBeforeMinutes, pinned.ReminderBeforeMinutes);
        Assert.True(pinned.AllowScheduledBidding && pinned.AllowExtensions && pinned.EnableDeadlineReminders);
        Assert.Equal(published.EndAtUtc!.Value.AddMinutes(pinned.AwardWindowMinutes), lifecycle.Timestamps.AwardDeadlineUtc);
        Assert.True(lifecycle.FutureActions.ExtensionSubmissionAvailable);
        Assert.False(lifecycle.FutureActions.AwardSubmissionAvailable);
        var newRequest = await Publish(buyer, await Create(buyer, Draft()));
        Assert.Equal(nextPolicy.Id, newRequest.SettingsVersionId);
        Assert.Equal(90, newRequest.DurationMinutes);

        var racingDraft = await Create(buyer, Draft());
        var settingsChange = UpdateSettings(admin, nextPolicy, original.Settings);
        var publication = Publish(buyer, racingDraft);
        await Task.WhenAll(settingsChange, publication);
        var current = await settingsChange;
        var raced = await publication;
        Assert.Contains(raced.SettingsVersionId, new long?[] { nextPolicy.Id, current.Id });
        Assert.Equal(raced.SettingsVersionId == nextPolicy.Id
            ? nextPolicy.Settings.DefaultDurationMinutes : current.Settings.DefaultDurationMinutes, raced.DurationMinutes);
    }

    [Fact]
    public async Task CancelsScheduledAndLiveOpenRequestsButRejectsElapsedAndTerminalRequests()
    {
        var buyer = await NewBuyer();
        var open = await Publish(buyer, await Create(buyer, Draft()));
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer,
            new { operationId = Guid.NewGuid(), open.RowVersion, reason = "  " });
        var attempts = await Task.WhenAll(
            Send(HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), open.RowVersion, reason = " Change of plans " }),
            Send(HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), open.RowVersion, reason = " Another reason " }));
        using var first = attempts[0];
        using var second = attempts[1];
        var winner = Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(attempts, response => response.StatusCode == HttpStatusCode.Conflict);
        var cancelled = (await winner.Content.ReadFromJsonAsync<BiddingRequestResponse>())!;
        Assert.Equal(BiddingRequestStatus.Cancelled, cancelled.Status);
        Assert.NotNull(cancelled.CancelledAtUtc);
        Assert.Equal(cancelled.CancellationReason!.Trim(), cancelled.CancellationReason);
        var persisted = await Get(buyer, open.Id);
        Assert.Equal(cancelled.CancelledAtUtc, persisted.CancelledAtUtc);
        Assert.Equal(cancelled.CancellationReason, persisted.CancellationReason);
        Assert.Equal(open.SettingsVersionId, persisted.SettingsVersionId);
        var lifecycle = await Read<BiddingLifecycleResponse>(HttpStatusCode.OK, HttpMethod.Get,
            $"{Route}/{open.Id}/lifecycle", buyer);
        Assert.Equal(BiddingRequestStatus.Cancelled, lifecycle.Status);
        Assert.Equal(persisted.CancelledAtUtc, lifecycle.Timestamps.CancelledAtUtc);
        Assert.Equal(new BiddingLifecycleCountdowns(null, null, null), lifecycle.Countdowns);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer,
            new { operationId = Guid.NewGuid(), persisted.RowVersion, reason = "Again" });

        var scheduled = await Publish(buyer, await Create(buyer, Draft() with { RequestedStartAtUtc = DateTimeOffset.UtcNow.AddDays(2) }));
        var cancelledSchedule = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post,
            $"{Route}/{scheduled.Id}/cancel", buyer, new { operationId = Guid.NewGuid(), scheduled.RowVersion, reason = "No longer needed" });
        Assert.Equal(BiddingRequestStatus.Cancelled, cancelledSchedule.Status);
        Assert.Equal(scheduled.StartAtUtc, cancelledSchedule.StartAtUtc);

        var elapsed = await Publish(buyer, await Create(buyer, Draft()));
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests SET PublishedAtUtc = DATEADD(day,-10,PublishedAtUtc),
                StartAtUtc = DATEADD(day,-10,StartAtUtc), EndAtUtc = DATEADD(day,-10,EndAtUtc)
            WHERE Id = {elapsed.Id}
            """);
        var closed = await Get(buyer, elapsed.Id);
        Assert.Equal(BiddingRequestStatus.Closed, closed.Status);
        Assert.Equal(BiddingRequestStatus.Open,
            (await db.BiddingRequests.AsNoTracking().SingleAsync(request => request.Id == elapsed.Id)).Status);
        var list = await Read<BiddingRequestPage>(HttpStatusCode.OK, HttpMethod.Get, Route + "?status=Closed", buyer);
        Assert.Equal(elapsed.Id, Assert.Single(list.Items).Id);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Route}/{closed.Id}/cancel", buyer,
            new { operationId = Guid.NewGuid(), closed.RowVersion, reason = "Too late" });
    }

    [Fact]
    public async Task ConcurrentPublishAndDeleteLeaveExactlyOneValidOutcome()
    {
        var buyer = await NewBuyer();
        var draft = await Create(buyer, Draft());
        var publish = Send(HttpMethod.Post, $"{Route}/{draft.Id}/publish", buyer, new { operationId = Guid.NewGuid(), draft.RowVersion });
        var delete = Send(HttpMethod.Delete, DeletePath(draft), buyer);
        await Task.WhenAll(publish, delete);
        using var published = await publish;
        using var deleted = await delete;

        if (published.StatusCode == HttpStatusCode.OK)
        {
            Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
            Assert.Equal(BiddingRequestStatus.Open, (await Get(buyer, draft.Id)).Status);
        }
        else
        {
            Assert.Equal(HttpStatusCode.NotFound, published.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            await Expect(HttpStatusCode.NotFound, HttpMethod.Get, $"{Route}/{draft.Id}", buyer);
        }
    }

    private SaveBiddingDraft Draft() => new()
    {
        Title = "Office equipment", DeliveryLocation = "Colombo", TargetBudget = 2000,
        Items = [new BiddingRequestItemInput
        {
            ProductName = "Keyboard", CategoryId = fixture.RegistrationCategoryId, Quantity = 2,
            Specifications = "USB, full size", TargetBudget = 500
        }]
    };

    private SaveBiddingDraftV2 DraftV2() => new()
    {
        Title = "Synthetic v2 request", DeliveryLocation = "Synthetic location", TargetBudget = 100m,
        Items = [new BiddingRequestItemInputV2
        {
            CategoryId = fixture.RegistrationCategoryId, ProductName = "Synthetic keyboard", Quantity = 2,
            Specifications = "Synthetic specifications", TargetBudget = 50m
        }]
    };

    private async Task<string> NewBuyer()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private Task<BiddingRequestResponse> Create(string buyer, SaveBiddingDraft input) =>
        Read<BiddingRequestResponse>(HttpStatusCode.Created, HttpMethod.Post, Route, buyer, input);

    private Task<BiddingRequestResponse> Get(string buyer, long id) =>
        Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Get, $"{Route}/{id}", buyer);

    private Task<BiddingRequestResponse> Publish(string buyer, BiddingRequestResponse draft) =>
        Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{Route}/{draft.Id}/publish", buyer,
            new { operationId = Guid.NewGuid(), draft.RowVersion });

    private Task<AdminBiddingSettingsResponse> UpdateSettings(string admin, AdminBiddingSettingsResponse current, BiddingSettingsResponse settings) =>
        Read<AdminBiddingSettingsResponse>(HttpStatusCode.OK, HttpMethod.Put, Settings, admin,
            new UpdateBiddingSettingsRequest { ExpectedCurrentVersionId = current.Id, ChangeReason = "Test request policy", Settings = settings });

    private static string DeletePath(BiddingRequestResponse request) =>
        $"{Route}/{request.Id}?rowVersion={Uri.EscapeDataString(Convert.ToBase64String(request.RowVersion))}";

    private async Task<T> Read<T>(HttpStatusCode expected, HttpMethod method, string path, string token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private async Task Expect(HttpStatusCode expected, HttpMethod method, string path, string? token, object? body = null)
    {
        using var response = await Send(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
