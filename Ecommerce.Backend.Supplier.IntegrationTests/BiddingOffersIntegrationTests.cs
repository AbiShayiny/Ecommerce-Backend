using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class BiddingOffersIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    private const string OpportunityRoute = "/api/supplier/bidding/opportunities/";

    [Fact]
    public async Task SubmitsEligibleItemSubsetAtFullQuantitiesWithServerCalculatedTotalsAndPrivateResponse()
    {
        var eligibleCategoryId = await CreateSiblingCategoryAsync("OfferEligible");
        var otherCategoryId = await CreateSiblingCategoryAsync("OfferOther");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [eligibleCategoryId]);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(
            [Item(eligibleCategoryId, 3), Item(otherCategoryId, 8), Item(eligibleCategoryId, 2)],
            DateTimeOffset.UtcNow.AddHours(1)));
        await SetOpenWindowAsync(request.Id);
        var input = new SubmitBiddingOfferRequest
        {
            Items = [Line(request.Items[0].Id, 125.50m), Line(request.Items[2].Id, 40m)]
        };

        using var response = await PostAsync(request.Id, token, input);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var offer = Assert.IsType<BiddingOfferResponse>(
            await response.Content.ReadFromJsonAsync<BiddingOfferResponse>());
        Assert.Equal(request.Id, offer.BiddingRequestId);
        Assert.Equal(BiddingOfferStatus.Submitted, offer.Status);
        Assert.Equal(456.50m, offer.TotalAmount);
        Assert.Equal(fixture.Services.GetRequiredService<IConfiguration>()["Checkout:Currency"], offer.Currency);
        Assert.Equal(8, offer.RowVersion.Length);
        Assert.Equal(new[] { request.Items[0].Id, request.Items[2].Id },
            offer.Items.Select(item => item.BiddingRequestItemId).ToArray());
        Assert.Equal(new[] { 3, 2 }, offer.Items.Select(item => item.Quantity).ToArray());
        Assert.Equal(new[] { 376.50m, 80m }, offer.Items.Select(item => item.LineTotal).ToArray());

        var json = await response.Content.ReadAsStringAsync();
        foreach (var forbidden in new[]
        {
            "supplierId", "buyerId", "buyerUserId", "email", "phone", "targetBudget",
            "deliveryLocation", "title", "productName", "specifications", "referenceProductId"
        })
            Assert.DoesNotContain($"\"{forbidden}\"", json, StringComparison.OrdinalIgnoreCase);

        var secondSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [eligibleCategoryId]);
        using var secondResponse = await PostAsync(request.Id,
            fixture.IssueToken(secondSupplier.UserId, UserRoles.Supplier),
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 987.65m)] });
        Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);
        Assert.DoesNotContain("987.65", json, StringComparison.Ordinal);

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.BiddingOffers.CountAsync(row => row.BiddingRequestId == request.Id));
        Assert.Equal(1, await db.BiddingOffers.CountAsync(row =>
            row.BiddingRequestId == request.Id && row.SupplierId == supplier.SupplierId));
        Assert.Equal(3, await db.BiddingOfferItems.CountAsync(row => row.BiddingRequestId == request.Id));
    }

    [Fact]
    public async Task RejectsCrossRequestIneligibleDuplicateAndPartialQuantityInputs()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferValidation");
        var otherCategoryId = await CreateSiblingCategoryAsync("OfferIneligible");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 4), Item(otherCategoryId, 2)));
        var otherRequest = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        await SetOpenWindowAsync(request.Id);
        await SetOpenWindowAsync(otherRequest.Id);

        await ExpectAsync(HttpStatusCode.BadRequest, request.Id, token,
            new SubmitBiddingOfferRequest { Items = [Line(otherRequest.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.BadRequest, request.Id, token,
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[1].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.BadRequest, request.Id, token,
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m), Line(request.Items[0].Id, 11m)] });
        await ExpectRawAsync(HttpStatusCode.BadRequest, request.Id, token,
            $$"""{"items":[{"biddingRequestItemId":{{request.Items[0].Id}},"unitPrice":10,"quantity":2}]}""");
        await ExpectRawAsync(HttpStatusCode.BadRequest, request.Id, token,
            $$"""{"items":[{"biddingRequestItemId":{{request.Items[0].Id}},"unitPrice":0}]}""");
        await ExpectRawAsync(HttpStatusCode.BadRequest, request.Id, token,
            $$"""{"items":[{"biddingRequestItemId":{{request.Items[0].Id}},"unitPrice":1.001}]}""");

        var draft = await CreateDraftAsync(buyerToken, Draft(Item(categoryId, 1)));
        var future = await PublishAsync(buyerToken, Draft(Item(categoryId, 1), DateTimeOffset.UtcNow.AddHours(1)));
        await SetWindowAsync(future.Id, DateTimeOffset.UtcNow.AddHours(1), DateTimeOffset.UtcNow.AddHours(2));
        await ExpectAsync(HttpStatusCode.Conflict, draft.Id, token,
            new SubmitBiddingOfferRequest { Items = [Line(draft.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Conflict, future.Id, token,
            new SubmitBiddingOfferRequest { Items = [Line(future.Items[0].Id, 10m)] });
    }

    [Fact]
    public async Task RejectsClosedAndCancelledRequestsAndExactDeadline()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferLifecycle");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var closed = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var atDeadline = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var cancelled = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var awarded = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var expired = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        var now = DateTimeOffset.UtcNow;
        await SetWindowAsync(closed.Id, now.AddHours(-2), now.AddMinutes(-1));
        await SetWindowAsync(atDeadline.Id, now.AddMinutes(-1), now);
        await SetWindowAsync(cancelled.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(awarded.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetWindowAsync(expired.Id, now.AddMinutes(-1), now.AddHours(1));
        await SetStatusAsync(cancelled.Id, BiddingRequestStatus.Cancelled);
        await SetStatusAsync(awarded.Id, BiddingRequestStatus.Awarded);
        await SetStatusAsync(expired.Id, BiddingRequestStatus.Expired);

        foreach (var request in new[] { closed, atDeadline, cancelled, awarded, expired })
        {
            await ExpectAsync(HttpStatusCode.Conflict, request.Id, token,
                new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        }
    }

    [Fact]
    public async Task EnforcesSupplierRoleApprovalActivityAndRevokedSession()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferAuth");
        var approved = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        await SetOpenWindowAsync(request.Id);
        var pending = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Pending);
        var rejected = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Rejected,
            rejectionReason: "Synthetic rejection");
        var inactive = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved, isActive: false);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        var adminToken = fixture.IssueToken(fixture.AdminUserId, UserRoles.Admin);

        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, null,
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, "malformed-token",
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Forbidden, request.Id,
            fixture.IssueToken(buyer.UserId, UserRoles.Buyer),
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Forbidden, request.Id, adminToken,
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id,
            fixture.IssueToken(pending.UserId, UserRoles.Supplier),
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id,
            fixture.IssueToken(rejected.UserId, UserRoles.Supplier),
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id,
            fixture.IssueToken(inactive.UserId, UserRoles.Supplier),
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });

        var revokedToken = fixture.IssueToken(approved.UserId, UserRoles.Supplier);
        await UpdateSessionAsync(ReadSessionId(revokedToken), session => session.RevokedAtUtc = DateTime.UtcNow);
        await ExpectAsync(HttpStatusCode.Unauthorized, request.Id, revokedToken,
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
    }

    [Fact]
    public async Task RollsBackOfferHeaderWhenOfferItemInsertFails()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferRollback");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        await SetOpenWindowAsync(request.Id);
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            // DDL requires a literal here. The request ID is a database-generated long.
            var addConstraintSql = FormattableString.Invariant($"""
                ALTER TABLE [dbo].[BiddingOfferItems]
                ADD CONSTRAINT [CK_BiddingOfferItems_RollbackTest]
                CHECK ([BiddingRequestId] <> {request.Id});
                """);
            await db.Database.ExecuteSqlRawAsync(addConstraintSql);
        }

        try
        {
            using var response = await PostAsync(request.Id, supplierToken,
                new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 10m)] });
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await db.BiddingOffers.CountAsync(row => row.BiddingRequestId == request.Id));
            Assert.Equal(0, await db.BiddingOfferItems.CountAsync(row => row.BiddingRequestId == request.Id));
        }
        finally
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE [dbo].[BiddingOfferItems] DROP CONSTRAINT [CK_BiddingOfferItems_RollbackTest];");
        }
    }

    [Fact]
    public async Task ConcurrentSubmissionsCreateOneOfferAndReturnConflictForTheLoser()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferConcurrent");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        await SetOpenWindowAsync(request.Id);
        var body = new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 19.95m)] };

        var submissions = await Task.WhenAll(
            PostAsync(request.Id, token, body), PostAsync(request.Id, token, body));
        var statuses = submissions.Select(response => response.StatusCode).Order().ToArray();
        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }.Order().ToArray(), statuses);
        foreach (var response in submissions)
            response.Dispose();

        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.BiddingOffers.CountAsync(row =>
            row.BiddingRequestId == request.Id && row.SupplierId == supplier.SupplierId));
    }

    [Fact]
    public async Task ListsAndReadsOnlyTheAuthenticatedSuppliersOwnOffersIncludingHistory()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferRead");
        var firstSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var otherSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 4)));
        await SetOpenWindowAsync(request.Id);
        var firstOffer = await CreateOfferAsync(request.Id, request.Items[0].Id,
            firstSupplier.UserId, 9.25m);
        _ = await CreateOfferAsync(request.Id, request.Items[0].Id,
            otherSupplier.UserId, 99m);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get,
            "/api/supplier/bidding/offers?page=1&pageSize=1");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            fixture.IssueToken(firstSupplier.UserId, UserRoles.Supplier));
        using var listResponse = await fixture.Client.SendAsync(listRequest);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var page = Assert.IsType<SupplierBiddingOffersPage>(
            await listResponse.Content.ReadFromJsonAsync<SupplierBiddingOffersPage>());
        Assert.Equal(1, page.TotalCount);
        Assert.Single(page.Items);
        Assert.Equal(firstOffer.Id, page.Items[0].Id);
        Assert.Equal(request.Id, page.Items[0].BiddingRequestId);
        Assert.Equal(BiddingRequestStatus.Open, page.Items[0].RequestStatus);

        using var anonymousList = await fixture.Client.GetAsync("/api/supplier/bidding/offers");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousList.StatusCode);
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        using var buyerList = await SendAsync(HttpMethod.Get, "/api/supplier/bidding/offers",
            fixture.IssueToken(buyer.UserId, UserRoles.Buyer));
        Assert.Equal(HttpStatusCode.Forbidden, buyerList.StatusCode);

        using var detailResponse = await SendAsync(HttpMethod.Get,
            $"/api/supplier/bidding/offers/{firstOffer.Id}",
            fixture.IssueToken(firstSupplier.UserId, UserRoles.Supplier));
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detailJson = await detailResponse.Content.ReadAsStringAsync();
        var detail = Assert.IsType<SupplierBiddingOfferDetail>(System.Text.Json.JsonSerializer.Deserialize<SupplierBiddingOfferDetail>(
            detailJson, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.Equal(37m, detail.TotalAmount);
        Assert.Equal(4, Assert.Single(detail.Items).Quantity);
        foreach (var forbidden in new[] { "buyerId", "buyerUserId", "targetBudget", "deliveryLocation", "competitor", "supplierId" })
            Assert.DoesNotContain($"\"{forbidden}\"", detailJson, StringComparison.OrdinalIgnoreCase);

        using var forbiddenOwnerResponse = await SendAsync(HttpMethod.Get,
            $"/api/supplier/bidding/offers/{firstOffer.Id}",
            fixture.IssueToken(otherSupplier.UserId, UserRoles.Supplier));
        Assert.Equal(HttpStatusCode.NotFound, forbiddenOwnerResponse.StatusCode);
        using var forbiddenUpdate = await SendAsync(HttpMethod.Put,
            $"/api/supplier/bidding/offers/{firstOffer.Id}",
            fixture.IssueToken(otherSupplier.UserId, UserRoles.Supplier),
            new UpdateBiddingOfferRequest
            {
                RowVersion = firstOffer.RowVersion,
                Items = [Line(request.Items[0].Id, 1m)]
            });
        Assert.Equal(HttpStatusCode.NotFound, forbiddenUpdate.StatusCode);
        using var forbiddenWithdrawal = await SendAsync(HttpMethod.Post,
            $"/api/supplier/bidding/offers/{firstOffer.Id}/withdraw",
            fixture.IssueToken(otherSupplier.UserId, UserRoles.Supplier),
            new WithdrawBiddingOfferRequest { RowVersion = firstOffer.RowVersion });
        Assert.Equal(HttpStatusCode.NotFound, forbiddenWithdrawal.StatusCode);
    }

    [Fact]
    public async Task RevisesOwnOfferWithFullQuantitiesPreservedCurrencyAndRowVersion()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferRevision");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var otherCategory = await CreateSiblingCategoryAsync("OfferRevisionIneligible");
        var request = await PublishAsync(buyerToken, Draft(
            Item(categoryId, 5), Item(categoryId, 2), Item(otherCategory, 1)));
        await SetOpenWindowAsync(request.Id);
        var initial = await CreateOfferAsync(request.Id, request.Items[0].Id, supplier.UserId, 10m);
        var originalCurrency = initial.Currency;

        using var updateResponse = await SendAsync(HttpMethod.Put,
            $"/api/supplier/bidding/offers/{initial.Id}", token,
            new UpdateBiddingOfferRequest
            {
                RowVersion = initial.RowVersion,
                Items = [Line(request.Items[0].Id, 12.50m), Line(request.Items[1].Id, 3m)]
            });
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);
        var revised = Assert.IsType<SupplierBiddingOfferDetail>(
            await updateResponse.Content.ReadFromJsonAsync<SupplierBiddingOfferDetail>());
        Assert.Equal(68.50m, revised.TotalAmount);
        Assert.Equal(originalCurrency, revised.Currency);
        Assert.Equal(new[] { 5, 2 }, revised.Items.Select(item => item.Quantity).ToArray());
        Assert.NotEqual(Convert.ToBase64String(initial.RowVersion), Convert.ToBase64String(revised.RowVersion));

        using var ineligibleResponse = await SendAsync(HttpMethod.Put,
            $"/api/supplier/bidding/offers/{initial.Id}", token,
            new UpdateBiddingOfferRequest
            {
                RowVersion = revised.RowVersion,
                Items = [Line(request.Items[2].Id, 2m)]
            });
        Assert.Equal(HttpStatusCode.BadRequest, ineligibleResponse.StatusCode);

        var crossRequest = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        await SetOpenWindowAsync(crossRequest.Id);
        using var crossRequestResponse = await SendAsync(HttpMethod.Put,
            $"/api/supplier/bidding/offers/{initial.Id}", token,
            new UpdateBiddingOfferRequest
            {
                RowVersion = revised.RowVersion,
                Items = [Line(crossRequest.Items[0].Id, 2m)]
            });
        Assert.Equal(HttpStatusCode.BadRequest, crossRequestResponse.StatusCode);

        using var staleResponse = await SendAsync(HttpMethod.Put,
            $"/api/supplier/bidding/offers/{initial.Id}", token,
            new UpdateBiddingOfferRequest { RowVersion = initial.RowVersion, Items = [Line(request.Items[0].Id, 11m)] });
        Assert.Equal(HttpStatusCode.Conflict, staleResponse.StatusCode);

        await SetWindowAsync(request.Id, DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddMinutes(-1));
        using var closedResponse = await SendAsync(HttpMethod.Put,
            $"/api/supplier/bidding/offers/{initial.Id}", token,
            new UpdateBiddingOfferRequest { RowVersion = revised.RowVersion, Items = [Line(request.Items[0].Id, 13m)] });
        Assert.Equal(HttpStatusCode.Conflict, closedResponse.StatusCode);
    }

    [Fact]
    public async Task WithdrawsWithoutDeletingHistoryAndRejectsRepeatWithdrawal()
    {
        var categoryId = await CreateSiblingCategoryAsync("OfferWithdrawal");
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved,
            categoryIds: [categoryId]);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        var buyerToken = await NewBuyerTokenAsync();
        var request = await PublishAsync(buyerToken, Draft(Item(categoryId, 2)));
        await SetOpenWindowAsync(request.Id);
        var offer = await CreateOfferAsync(request.Id, request.Items[0].Id, supplier.UserId, 14m);

        using var withdrawResponse = await SendAsync(HttpMethod.Post,
            $"/api/supplier/bidding/offers/{offer.Id}/withdraw", token,
            new WithdrawBiddingOfferRequest { RowVersion = offer.RowVersion });
        Assert.Equal(HttpStatusCode.OK, withdrawResponse.StatusCode);
        var withdrawn = Assert.IsType<SupplierBiddingOfferDetail>(
            await withdrawResponse.Content.ReadFromJsonAsync<SupplierBiddingOfferDetail>());
        Assert.Equal(BiddingOfferStatus.Withdrawn, withdrawn.Status);
        Assert.Single(withdrawn.Items);

        using var detailResponse = await SendAsync(HttpMethod.Get,
            $"/api/supplier/bidding/offers/{offer.Id}", token);
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var historical = Assert.IsType<SupplierBiddingOfferDetail>(
            await detailResponse.Content.ReadFromJsonAsync<SupplierBiddingOfferDetail>());
        Assert.Equal(BiddingOfferStatus.Withdrawn, historical.Status);

        using var repeatResponse = await SendAsync(HttpMethod.Post,
            $"/api/supplier/bidding/offers/{offer.Id}/withdraw", token,
            new WithdrawBiddingOfferRequest { RowVersion = withdrawn.RowVersion });
        Assert.Equal(HttpStatusCode.Conflict, repeatResponse.StatusCode);
        using var resubmission = await PostAsync(request.Id, token,
            new SubmitBiddingOfferRequest { Items = [Line(request.Items[0].Id, 20m)] });
        Assert.Equal(HttpStatusCode.Conflict, resubmission.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.BiddingOffers.CountAsync(row => row.Id == offer.Id));

        var closedRequest = await PublishAsync(buyerToken, Draft(Item(categoryId, 1)));
        await SetOpenWindowAsync(closedRequest.Id);
        var closedOffer = await CreateOfferAsync(closedRequest.Id, closedRequest.Items[0].Id,
            supplier.UserId, 4m);
        await SetWindowAsync(closedRequest.Id, DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddMinutes(-1));
        using var lateWithdrawal = await SendAsync(HttpMethod.Post,
            $"/api/supplier/bidding/offers/{closedOffer.Id}/withdraw", token,
            new WithdrawBiddingOfferRequest { RowVersion = closedOffer.RowVersion });
        Assert.Equal(HttpStatusCode.Conflict, lateWithdrawal.StatusCode);
    }

    private async Task<SupplierBiddingOfferDetail> CreateOfferAsync(
        long requestId, long itemId, Guid supplierUserId, decimal unitPrice)
    {
        using var response = await PostAsync(requestId,
            fixture.IssueToken(supplierUserId, UserRoles.Supplier),
            new SubmitBiddingOfferRequest { Items = [Line(itemId, unitPrice)] });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var submitted = Assert.IsType<BiddingOfferResponse>(
            await response.Content.ReadFromJsonAsync<BiddingOfferResponse>());
        return new SupplierBiddingOfferDetail(
            submitted.Id, submitted.BiddingRequestId, submitted.Status, submitted.TotalAmount,
            submitted.Currency, submitted.CreatedAtUtc, submitted.CreatedAtUtc,
            submitted.RowVersion, BiddingRequestStatus.Open, null, null, submitted.Items);
    }

    private async Task<int> CreateSiblingCategoryAsync(string label)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var registrationCategory = await db.Set<CategoryEntity>()
            .SingleAsync(category => category.Id == fixture.RegistrationCategoryId);
        var category = new CategoryEntity
        {
            Name = $"{label} {Guid.NewGuid():N}",
            Code = $"{label.ToLowerInvariant()}-{Guid.NewGuid():N}",
            ParentId = registrationCategory.ParentId,
            IsActive = true
        };
        db.Set<CategoryEntity>().Add(category);
        await db.SaveChangesAsync();
        return category.Id;
    }

    private async Task SetOpenWindowAsync(long requestId) =>
        await SetWindowAsync(requestId, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));

    private async Task SetWindowAsync(long requestId, DateTimeOffset start, DateTimeOffset end)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests
            SET PublishedAtUtc = CASE WHEN PublishedAtUtc > {start.ToUniversalTime()} THEN {start.ToUniversalTime()} ELSE PublishedAtUtc END,
                StartAtUtc = {start.ToUniversalTime()}, EndAtUtc = {end.ToUniversalTime()}
            WHERE Id = {requestId}
            """);
    }

    private async Task SetStatusAsync(long requestId, BiddingRequestStatus status)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (status == BiddingRequestStatus.Cancelled)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.BiddingRequests
                SET Status = {(int)status}, CancelledAtUtc = {DateTimeOffset.UtcNow}, CancellationReason = 'Synthetic cancellation'
                WHERE Id = {requestId}
                """);
        }
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.BiddingRequests SET Status = {(int)status} WHERE Id = {requestId}");
        }
    }

    private async Task UpdateSessionAsync(Guid sessionId, Action<AuthSession> update)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var session = await db.AuthSessions.SingleAsync(value => value.Id == sessionId);
        update(session);
        await db.SaveChangesAsync();
    }

    private async Task<BiddingRequestResponse> CreateDraftAsync(string buyerToken, SaveBiddingDraft draft) =>
        await ReadAsync<BiddingRequestResponse>(HttpStatusCode.Created, HttpMethod.Post,
            "/api/buyer/bidding/requests", buyerToken, draft);

    private async Task<BiddingRequestResponse> PublishAsync(
        string buyerToken, SaveBiddingDraft draft, BiddingRequestResponse? created = null)
    {
        var request = created ?? await CreateDraftAsync(buyerToken, draft);
        return await ReadAsync<BiddingRequestResponse>(HttpStatusCode.OK, HttpMethod.Post,
            $"/api/buyer/bidding/requests/{request.Id}/publish", buyerToken, new { request.RowVersion });
    }

    private SaveBiddingDraft Draft(params BiddingRequestItemInput[] items) => Draft(items, null);

    private SaveBiddingDraft Draft(BiddingRequestItemInput item, DateTimeOffset? requestedStart = null) =>
        Draft([item], requestedStart);

    private SaveBiddingDraft Draft(BiddingRequestItemInput[] items, DateTimeOffset? requestedStart) => new()
    {
        Title = "Private API 13 buyer title",
        DeliveryLocation = "Private synthetic delivery address",
        TargetBudget = 50000,
        RequestedStartAtUtc = requestedStart,
        Items = items
    };

    private static BiddingRequestItemInput Item(int categoryId, int quantity) => new()
    {
        CategoryId = categoryId,
        ProductName = "Private synthetic item",
        Quantity = quantity,
        Specifications = "Private synthetic specifications",
        TargetBudget = 300
    };

    private static SubmitBiddingOfferItemRequest Line(long itemId, decimal unitPrice) => new()
    {
        BiddingRequestItemId = itemId,
        UnitPrice = unitPrice
    };

    private async Task<string> NewBuyerTokenAsync()
    {
        var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
        return fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
    }

    private async Task<T> ReadAsync<T>(
        HttpStatusCode expected, HttpMethod method, string path, string token, object? body = null)
    {
        using var response = await SendAsync(method, path, token, body);
        Assert.Equal(expected, response.StatusCode);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private async Task ExpectAsync(HttpStatusCode expected, long requestId, string? token, object body)
    {
        using var response = await PostAsync(requestId, token, body);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task ExpectRawAsync(HttpStatusCode expected, long requestId, string? token, string json)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, OfferRoute(requestId));
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await fixture.Client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }

    private Task<HttpResponseMessage> PostAsync(long requestId, string? token, object body) =>
        SendAsync(HttpMethod.Post, OfferRoute(requestId), token, body);

    private string OfferRoute(long requestId) => $"{OpportunityRoute}{requestId}/offers";

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }

    private static Guid ReadSessionId(string token) => Guid.Parse(
        new JwtSecurityTokenHandler().ReadJwtToken(token).Claims
            .Single(claim => claim.Type == JwtOptions.SessionClaimType).Value);
}
