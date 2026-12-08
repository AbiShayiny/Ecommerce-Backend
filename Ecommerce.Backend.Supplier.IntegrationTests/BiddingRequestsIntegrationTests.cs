using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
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
    public async Task MigrationRollsBackAndReappliesWithSettingsPreserved()
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Assert.EndsWith("_AddBiddingOffersExtensionsAwardsAndOrders", migrations[^1]);
        Assert.EndsWith("_AddBuyerBiddingRequests", migrations[^2]);
        Assert.EndsWith("_AddReverseBiddingSettings", migrations[^3]);
        Assert.False(db.Database.HasPendingModelChanges());
        var migrator = db.GetService<IMigrator>();
        try
        {
            await migrator.MigrateAsync(migrations[^3]);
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
            (HttpMethod.Post, path + "/publish", new { draft.RowVersion }),
            (HttpMethod.Post, path + "/cancel", new { draft.RowVersion, reason = "Cancelled" }),
            (HttpMethod.Post, path + "/extend", new ExtendBiddingRequest { RowVersion = draft.RowVersion, ExtensionMinutes = 30 }),
            (HttpMethod.Get, path + "/award", null)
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
            await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Route}/{draft.Id}/publish", buyer, new { draft.RowVersion });
            var unchanged = await Get(buyer, draft.Id);
            Assert.Equal(BiddingRequestStatus.Draft, unchanged.Status);
            Assert.Equal(draft.RowVersion, unchanged.RowVersion);
            Assert.Null(unchanged.SettingsVersionId);
            Assert.Null(unchanged.PublishedAtUtc);
            Assert.Equal(draft.Items.ToArray(), unchanged.Items.ToArray());
        }

        var immediate = await Create(buyer, Draft());
        var before = DateTimeOffset.UtcNow;
        var race = await Task.WhenAll(
            Send(HttpMethod.Post, $"{Route}/{immediate.Id}/publish", buyer, new { immediate.RowVersion }),
            Send(HttpMethod.Post, $"{Route}/{immediate.Id}/publish", buyer, new { immediate.RowVersion }));
        using var first = race[0];
        using var second = race[1];
        var winner = Assert.Single(race, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(race, response => response.StatusCode == HttpStatusCode.Conflict);
        var published = (await winner.Content.ReadFromJsonAsync<BiddingRequestResponse>())!;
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
            AllowScheduledBidding = false, DefaultDurationMinutes = 90
        });
        var blocked = await Create(buyer, Draft() with { RequestedStartAtUtc = future });
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, $"{Route}/{blocked.Id}/publish", buyer, new { blocked.RowVersion });
        Assert.Equal(blocked.RowVersion, (await Get(buyer, blocked.Id)).RowVersion);
        var stillPinned = await Get(buyer, published.Id);
        Assert.Equal(policy.Id, stillPinned.SettingsVersionId);
        Assert.Equal(published.StartAtUtc, stillPinned.StartAtUtc);
        Assert.Equal(published.EndAtUtc, stillPinned.EndAtUtc);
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
            new { open.RowVersion, reason = "  " });
        var attempts = await Task.WhenAll(
            Send(HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer, new { open.RowVersion, reason = " Change of plans " }),
            Send(HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer, new { open.RowVersion, reason = " Another reason " }));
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
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post, $"{Route}/{open.Id}/cancel", buyer,
            new { persisted.RowVersion, reason = "Again" });

        var scheduled = await Publish(buyer, await Create(buyer, Draft() with { RequestedStartAtUtc = DateTimeOffset.UtcNow.AddDays(2) }));
        var cancelledSchedule = await Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post,
            $"{Route}/{scheduled.Id}/cancel", buyer, new { scheduled.RowVersion, reason = "No longer needed" });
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
            new { closed.RowVersion, reason = "Too late" });
    }

    [Fact]
    public async Task ConcurrentPublishAndDeleteLeaveExactlyOneValidOutcome()
    {
        var buyer = await NewBuyer();
        var draft = await Create(buyer, Draft());
        var publish = Send(HttpMethod.Post, $"{Route}/{draft.Id}/publish", buyer, new { draft.RowVersion });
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

    [Fact]
    public async Task ExtendsOpenRequestWithinPinnedSettingsAndProtectsHistoryAndConcurrency()
    {
        var buyer = await NewBuyer();
        var published = await Publish(buyer, await Create(buyer, Draft()));
        var start = DateTimeOffset.UtcNow.AddMinutes(-2);
        var end = DateTimeOffset.UtcNow.AddHours(1);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.BiddingRequests
                SET PublishedAtUtc = {start}, StartAtUtc = {start}, EndAtUtc = {end}
                WHERE Id = {published.Id}
                """);
        }

        var opened = await Get(buyer, published.Id);
        var request = new ExtendBiddingRequest { RowVersion = opened.RowVersion, ExtensionMinutes = 30 };
        var extension = await Read<BiddingRequestExtensionResponse>(HttpStatusCode.OK,
            HttpMethod.Post, $"{Route}/{published.Id}/extend", buyer, request);
        Assert.Equal(published.Id, extension.BiddingRequestId);
        Assert.Equal(1, extension.ExtensionNumber);
        Assert.Equal(1, extension.ExtensionCount);
        Assert.Equal(30, extension.TotalExtensionMinutes);
        Assert.Equal(end, extension.PreviousEndAtUtc);
        Assert.Equal(end.AddMinutes(30), extension.NewEndAtUtc);
        Assert.Equal(8, extension.RequestRowVersion.Length);

        await Expect(HttpStatusCode.Conflict, HttpMethod.Post,
            $"{Route}/{published.Id}/extend", buyer, request);
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post,
            $"{Route}/{published.Id}/extend", buyer,
            new ExtendBiddingRequest { RowVersion = extension.RequestRowVersion, ExtensionMinutes = 30 });

        byte[] closedRowVersion;
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await db.BiddingRequestExtensions.CountAsync(row => row.BiddingRequestId == published.Id));
            var current = await db.BiddingRequests.AsNoTracking().SingleAsync(row => row.Id == published.Id);
            Assert.Equal(1, current.ExtensionCount);
            Assert.Equal(30, current.TotalExtensionMinutes);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.BiddingRequests SET EndAtUtc = {DateTimeOffset.UtcNow.AddMinutes(-1)}
                WHERE Id = {published.Id}
                """);
            closedRowVersion = await db.BiddingRequests.AsNoTracking()
                .Where(row => row.Id == published.Id).Select(row => row.RowVersion).SingleAsync();
        }
        await Expect(HttpStatusCode.Conflict, HttpMethod.Post,
            $"{Route}/{published.Id}/extend", buyer,
            new ExtendBiddingRequest { RowVersion = closedRowVersion, ExtensionMinutes = 30 });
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
        Read<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post, $"{Route}/{draft.Id}/publish", buyer, new { draft.RowVersion });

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
