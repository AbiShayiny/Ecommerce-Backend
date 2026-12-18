using System.Reflection;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Controllers.Admin;
using Ecommerce_Backend.Controllers.Buyer;
using Ecommerce_Backend.Controllers.Supplier;
using Ecommerce_Backend.Domain.Constants;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class BiddingControllerRegistrationTests
{
    private static readonly Type[] Controllers =
    [typeof(AdminBiddingSettingsController), typeof(BuyerBiddingAwardsController),
     typeof(BuyerBiddingOffersController), typeof(BuyerBiddingOrderConversionController),
     typeof(BuyerBiddingRequestsController), typeof(BuyerBiddingSettingsController),
     typeof(SupplierBiddingOfferManagementController), typeof(SupplierBiddingOffersController),
     typeof(SupplierBiddingOpportunitiesController)];

    [Fact]
    public async Task CurrentStartupResolvesBiddingDependenciesWithoutStartingOrConnecting()
    {
        var build = typeof(Ecommerce_Backend.Program).GetMethod("BuildApplication", BindingFlags.NonPublic | BindingFlags.Static)!;
        string[] args = ["--ConnectionStrings:EcommerceDatabase=Server=localhost;Database=NotAccessed;Integrated Security=true",
            "--Jwt:Issuer=test", "--Jwt:Audience=test", "--Jwt:SigningKey=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA="];
        await using var app = (WebApplication)build.Invoke(null, [args, false, false])!;
        using var scope = app.Services.CreateScope();
        Type[] registrations = [typeof(IBiddingSettingsRepository), typeof(IBiddingRequestRepository),
            typeof(ISupplierBiddingOpportunityRepository), typeof(IBiddingOfferRepository),
            typeof(IBuyerBiddingOfferReadRepository), typeof(IBiddingAwardRepository), typeof(IBiddingOrderConversionRepository),
            typeof(IBiddingSettingsService), typeof(IBiddingRequestService), typeof(ISupplierBiddingOpportunityService),
            typeof(IBiddingOfferService), typeof(IBuyerBiddingOfferReadService), typeof(IBiddingAwardService),
            typeof(IBiddingOrderConversionService), typeof(IValidator<UpdateBiddingSettingsRequest>)];
        foreach (var type in registrations) Assert.Single(scope.ServiceProvider.GetServices(type));
        foreach (var type in Controllers) Assert.NotNull(ActivatorUtilities.CreateInstance(scope.ServiceProvider, type));
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<Ecommerce_Backend.Infrastructure.Data.ApplicationDbContext>());
    }

    [Fact]
    public void MvcDiscoversBiddingRoutesWithRolesAndNoDuplicateMethodAndTemplate()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(BuyerBiddingRequestsController).Assembly);
        using var provider = services.BuildServiceProvider();
        var actions = provider.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>().Where(a => Controllers.Contains(a.ControllerTypeInfo.AsType())).ToArray();
        Assert.Equal(28, actions.Length);
        foreach (var controller in Controllers)
        {
            var role = controller == typeof(AdminBiddingSettingsController) ? UserRoles.Admin :
                controller.Namespace!.EndsWith(".Buyer") ? UserRoles.Buyer : UserRoles.Supplier;
            Assert.Equal(role, controller.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
            Assert.Contains(actions, a => a.ControllerTypeInfo.AsType() == controller);
        }
        var endpoints = actions.SelectMany(a => a.ActionConstraints!.OfType<Microsoft.AspNetCore.Mvc.ActionConstraints.HttpMethodActionConstraint>()
            .SelectMany(c => c.HttpMethods.Select(m => (Method: m, Route: a.AttributeRouteInfo!.Template!)))).ToArray();
        Assert.Equal(28, endpoints.Length);
        Assert.Equal(endpoints.Length, endpoints.Distinct().Count());
        Assert.Contains(("POST", "api/buyer/bidding/requests/{id:long}/award/order"), endpoints);
        Assert.Contains(("GET", "api/buyer/bidding/operations/{key:guid}"), endpoints);
        Assert.Contains(("GET", "api/buyer/bidding/operations/requests/{key:guid}"), endpoints);
        Assert.Contains(("GET", "api/buyer/bidding/operations/awards/{key:guid}"), endpoints);
        Assert.Contains(("POST", "api/supplier/bidding/opportunities/{id:long}/offers"), endpoints);
        Assert.Contains(("GET", "api/supplier/bidding/operations/offers/{key:guid}"), endpoints);
        Assert.Contains(("PUT", "api/admin/bidding/settings"), endpoints);
    }

    [Fact]
    public async Task BuyerAwardControllerRejectsMissingAccountAndPassesAuthenticatedIdentityToService()
    {
        var service = DispatchProxy.Create<IBiddingAwardService, AwardProxy>();
        var proxy = (AwardProxy)service;
        var controller = new BuyerBiddingAwardsController(service) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var absent = await controller.Get(7, default);
        Assert.IsType<ChallengeResult>(absent.Result);
        var user = Guid.NewGuid();
        controller.HttpContext.Features.Set(new AuthenticatedJwtAccount(user, 1));
        var result = await controller.Get(7, default);
        Assert.IsType<NotFoundResult>(result.Result);
        Assert.Equal(user, proxy.UserId);
        Assert.Equal(7, proxy.RequestId);
    }

    [Fact]
    public async Task BuyerAwardCreateRequiresKeyAndPassesItWithAuthenticatedIdentity()
    {
        var service = DispatchProxy.Create<IBiddingAwardService, AwardProxy>();
        var proxy = (AwardProxy)service;
        var context = new DefaultHttpContext();
        context.Features.Set(new AuthenticatedJwtAccount(Guid.NewGuid(), 1));
        var controller = new BuyerBiddingAwardsController(service) { ControllerContext = new ControllerContext { HttpContext = context } };
        var input = new CreateBiddingAwardRequest { RequestRowVersion = new byte[8], Items = [new BiddingAwardSelection { BiddingRequestItemId = 1, OfferId = 2 }] };
        var missing = await controller.Create(7, input, null, default);
        Assert.IsType<ObjectResult>(missing.Result);
        Assert.Equal(400, ((ObjectResult)missing.Result!).StatusCode);

        var key = Guid.NewGuid();
        context.Request.Headers["Idempotency-Key"] = key.ToString("D");
        var result = await controller.Create(7, input, key.ToString("D"), default);
        Assert.IsType<CreatedAtActionResult>(result.Result);
        Assert.Equal(key, proxy.IdempotencyKey);
        Assert.Equal(7, proxy.RequestId);
        Assert.Equal(context.Features.Get<AuthenticatedJwtAccount>()!.UserId, proxy.UserId);
    }

    [Fact]
    public async Task BuyerAwardOperationStatusUsesAuthenticatedBuyerAndReturnsUnknownWhenAbsent()
    {
        var service = DispatchProxy.Create<IBiddingAwardService, AwardProxy>();
        var proxy = (AwardProxy)service;
        var userId = Guid.NewGuid(); var key = Guid.NewGuid();
        var controller = new BuyerBiddingAwardsController(service) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        controller.HttpContext.Features.Set(new AuthenticatedJwtAccount(userId, 1));
        var result = await controller.GetOperation(key, default);
        var response = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal("unknown", Assert.IsType<BiddingAwardOperationStatus>(response.Value).State);
        Assert.Equal(userId, proxy.UserId);
        Assert.Equal(key, proxy.IdempotencyKey);
    }

    public class AwardProxy : DispatchProxy
    {
        public Guid UserId { get; private set; }
        public long RequestId { get; private set; }
        public Guid IdempotencyKey { get; private set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            UserId = (Guid)args![0]!;
            if (method!.Name == nameof(IBiddingAwardService.CreateAsync))
            {
                RequestId = (long)args[1]!; IdempotencyKey = (Guid)args[4]!;
                return Task.FromResult(new BiddingAwardResult(BiddingAwardOutcome.Success,
                    new BiddingAwardResponse(9, RequestId, BiddingAwardStatus.Finalized, DateTimeOffset.UtcNow,
                        "LKR", 10, [], new byte[8])));
            }
            if (method.Name == nameof(IBiddingAwardService.GetOperationAsync))
            {
                IdempotencyKey = (Guid)args[1]!;
                return Task.FromResult(new BiddingAwardOperationStatus("unknown", "unknown", null, null, null, null));
            }
            RequestId = (long)args[1]!;
            return Task.FromResult(new BiddingAwardReadResult(BiddingAwardOutcome.NotFound, null));
        }
    }
}
