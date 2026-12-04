using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Controllers.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class AdminSuppliersControllerTests
{
    [Fact]
    public void ControllerRequiresAdminRole()
    {
        var authorization = Assert.Single(typeof(AdminSuppliersController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false)
            .Cast<AuthorizeAttribute>());

        Assert.Equal(UserRoles.Admin, authorization.Roles);
    }

    [Fact]
    public void RoutesMatchAdminSupplierManagementApi()
    {
        Assert.Equal("api/admin/suppliers", typeof(AdminSuppliersController)
            .GetCustomAttributes(typeof(RouteAttribute), inherit: false)
            .Cast<RouteAttribute>().Single().Template);
        Assert.Equal("pending", typeof(AdminSuppliersController).GetMethod(nameof(AdminSuppliersController.GetPending))!
            .GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>().Single().Template);
        Assert.Null(typeof(AdminSuppliersController).GetMethod(nameof(AdminSuppliersController.GetAll))!
            .GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>().Single().Template);
        Assert.Equal("{id:int}", typeof(AdminSuppliersController).GetMethod(nameof(AdminSuppliersController.GetById))!
            .GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>().Single().Template);
        Assert.Equal("{id:int}/approve", typeof(AdminSuppliersController).GetMethod(nameof(AdminSuppliersController.Approve))!
            .GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>().Single().Template);
        Assert.Equal("{id:int}/reject", typeof(AdminSuppliersController).GetMethod(nameof(AdminSuppliersController.Reject))!
            .GetCustomAttributes(typeof(HttpPostAttribute), false).Cast<HttpPostAttribute>().Single().Template);
        Assert.Equal("{id:int}/documents/{documentType}", typeof(AdminSuppliersController)
            .GetMethod(nameof(AdminSuppliersController.GetIdentityDocument))!
            .GetCustomAttributes(typeof(HttpGetAttribute), false).Cast<HttpGetAttribute>().Single().Template);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RejectInvalidIdReturnsValidationProblemWithoutCallingService(int id)
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);

        var action = await controller.Reject(id, new RejectSupplierRequest
        {
            RejectionReason = "A valid reason."
        }, default);

        var response = Assert.IsAssignableFrom<ObjectResult>(action.Result);
        Assert.IsType<ValidationProblemDetails>(response.Value);
        Assert.Equal(0, service.RejectCalls);
    }

    [Fact]
    public async Task RejectInvalidReasonReturnsValidationProblemWithoutCallingService()
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);

        var action = await controller.Reject(1, new RejectSupplierRequest
        {
            RejectionReason = "   "
        }, default);

        var response = Assert.IsAssignableFrom<ObjectResult>(action.Result);
        Assert.IsType<ValidationProblemDetails>(response.Value);
        Assert.Equal(0, service.RejectCalls);
    }

    [Fact]
    public async Task ApproveMapsMissingSupplierAndInvalidStatusToHttpErrors()
    {
        var service = new StubSupplierManagementService
        {
            ApproveResult = new SupplierManagementResult { Outcome = SupplierManagementOutcome.NotFound }
        };
        var controller = CreateController(service);

        var missing = await controller.Approve(17, default);
        Assert.Equal(StatusCodes.Status404NotFound,
            Assert.IsAssignableFrom<ObjectResult>(missing.Result).StatusCode);

        service.ApproveResult = new SupplierManagementResult { Outcome = SupplierManagementOutcome.InvalidStatus };
        var conflict = await controller.Approve(18, default);
        Assert.Equal(StatusCodes.Status409Conflict,
            Assert.IsAssignableFrom<ObjectResult>(conflict.Result).StatusCode);

        service.ApproveResult = new SupplierManagementResult { Outcome = SupplierManagementOutcome.ConcurrencyConflict };
        var concurrentConflict = await controller.Approve(19, default);
        Assert.Equal(StatusCodes.Status409Conflict,
            Assert.IsAssignableFrom<ObjectResult>(concurrentConflict.Result).StatusCode);
    }

    [Fact]
    public async Task ApprovePassesReviewerIdFromAuthenticatedJwtSubject()
    {
        var reviewerId = Guid.NewGuid();
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);
        SetSubject(controller, reviewerId);

        await controller.Approve(1, default);

        Assert.Equal(reviewerId, service.ApproveReviewerId);
    }

    [Fact]
    public async Task RejectPassesReviewerIdFromAuthenticatedJwtSubject()
    {
        var reviewerId = Guid.NewGuid();
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);
        SetSubject(controller, reviewerId);

        await controller.Reject(1, new RejectSupplierRequest { RejectionReason = "Review reason." }, default);

        Assert.Equal(reviewerId, service.RejectReviewerId);
    }

    [Fact]
    public async Task ReviewWithoutJwtSubjectReturnsUnauthorizedWithoutCallingService()
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

        var response = await controller.Approve(1, default);

        Assert.IsType<UnauthorizedResult>(response.Result);
        Assert.Equal(0, service.ApproveCalls);
    }

    [Fact]
    public void RejectionRequestDoesNotAcceptReviewerIdentity()
    {
        Assert.DoesNotContain(typeof(RejectSupplierRequest).GetProperties(),
            property => property.Name.Contains("Reviewer", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("AdminId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PendingResponseDoesNotIncludeDocumentStorageData()
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);

        var action = await controller.GetPending(default);

        var response = Assert.IsType<OkObjectResult>(action.Result);
        Assert.IsAssignableFrom<IReadOnlyList<SupplierManagementResponse>>(response.Value);
        Assert.DoesNotContain(typeof(SupplierManagementResponse).GetProperties(),
            property => property.Name.Contains("Storage", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("Document", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ListTrimsSearchInputsAndReturnsServiceResponse()
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);
        var query = new AdminSupplierListQuery
        {
            Page = 2,
            PageSize = 40,
            BusinessName = "  Acme  ",
            AccountEmail = "  contact@example.test ",
            ApprovalStatus = SupplierApprovalStatus.Approved,
            IsActive = true
        };

        var action = await controller.GetAll(query, default);

        Assert.IsType<OkObjectResult>(action.Result);
        Assert.Equal(1, service.AdminListCalls);
        Assert.Same(query, service.AdminListQuery);
        Assert.Equal("Acme", query.BusinessName);
        Assert.Equal("contact@example.test", query.AccountEmail);
    }

    [Fact]
    public async Task ListRejectsUndefinedNumericStatusAndOverflowOffset()
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);

        var invalidStatus = await controller.GetAll(new AdminSupplierListQuery
        {
            ApprovalStatus = (SupplierApprovalStatus)999
        }, default);
        Assert.IsType<ValidationProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(invalidStatus.Result).Value);

        var overflow = await controller.GetAll(new AdminSupplierListQuery
        {
            Page = int.MaxValue,
            PageSize = AdminSupplierListQueryValidator.MaximumPageSize
        }, default);
        Assert.IsType<ValidationProblemDetails>(Assert.IsAssignableFrom<ObjectResult>(overflow.Result).Value);
        Assert.Equal(0, service.AdminListCalls);
    }

    [Fact]
    public async Task DetailsMapsMissingSupplierToNotFound()
    {
        var service = new StubSupplierManagementService();
        var controller = CreateController(service);

        var action = await controller.GetById(987654, default);

        Assert.Equal(StatusCodes.Status404NotFound,
            Assert.IsAssignableFrom<ObjectResult>(action.Result).StatusCode);
        Assert.Equal(987654, service.AdminDetailsId);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("NicSide")]
    [InlineData("nicfrontx")]
    public async Task DocumentEndpointRejectsUnsupportedTypesIncludingNumericEnumValues(string documentType)
    {
        var review = new StubDocumentReviewService();
        var controller = CreateController(new StubSupplierManagementService(), review);

        var response = await controller.GetIdentityDocument(10, documentType, default);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsType<ObjectResult>(response).StatusCode);
        Assert.Equal(0, review.Calls);
    }

    [Fact]
    public async Task DocumentEndpointPassesAuthenticatedAdminAndSetsSecureHeaders()
    {
        var adminId = Guid.NewGuid();
        var content = new byte[] { 1, 2, 3, 4 };
        var review = new StubDocumentReviewService
        {
            Result = new SupplierIdentityDocumentReviewResult(
                SupplierIdentityDocumentReviewOutcome.Success, content, "image/jpeg", "supplier-nic-front.jpg")
        };
        var controller = CreateController(new StubSupplierManagementService(), review);
        SetSubject(controller, adminId);

        var response = await controller.GetIdentityDocument(9, "NicFront", default);

        var file = Assert.IsType<FileStreamResult>(response);
        Assert.Equal(adminId, review.AdminId);
        Assert.Equal(9, review.SupplierId);
        Assert.Equal(SupplierIdentityDocumentType.NicFront, review.DocumentType);
        Assert.Equal("image/jpeg", file.ContentType);
        Assert.Equal("supplier-nic-front.jpg", file.FileDownloadName);
        Assert.Equal("no-store, no-cache, max-age=0", controller.Response.Headers.CacheControl);
        Assert.Equal("nosniff", controller.Response.Headers["X-Content-Type-Options"]);
        await file.FileStream.DisposeAsync();
        Assert.All(content, value => Assert.Equal(0, value));
    }

    private static AdminSuppliersController CreateController(
        StubSupplierManagementService service,
        StubDocumentReviewService? documentReviewService = null)
    {
        return new AdminSuppliersController(
            service, new RejectSupplierRequestValidator(), new AdminSupplierListQueryValidator(),
            documentReviewService ?? new StubDocumentReviewService())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new Claim(JwtOptions.SubjectClaimType, Guid.NewGuid().ToString("D"))], "test"))
                }
            }
        };
    }

    private sealed class StubDocumentReviewService : ISupplierIdentityDocumentReviewService
    {
        internal int Calls { get; private set; }
        internal int SupplierId { get; private set; }
        internal SupplierIdentityDocumentType DocumentType { get; private set; }
        internal Guid AdminId { get; private set; }
        internal SupplierIdentityDocumentReviewResult Result { get; set; } =
            new(SupplierIdentityDocumentReviewOutcome.NotFound);

        public Task<SupplierIdentityDocumentReviewResult> RetrieveAsync(
            int supplierId,
            SupplierIdentityDocumentType documentType,
            Guid authenticatedAdminId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            SupplierId = supplierId;
            DocumentType = documentType;
            AdminId = authenticatedAdminId;
            return Task.FromResult(Result);
        }
    }

    private static void SetSubject(AdminSuppliersController controller, Guid reviewerId)
    {
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtOptions.SubjectClaimType, reviewerId.ToString("D"))], "test"));
    }

    private sealed class StubSupplierManagementService : ISupplierManagementService
    {
        internal int RejectCalls { get; private set; }
        internal int ApproveCalls { get; private set; }
        internal int AdminListCalls { get; private set; }
        internal int? AdminDetailsId { get; private set; }
        internal AdminSupplierListQuery? AdminListQuery { get; private set; }
        internal Guid? ApproveReviewerId { get; private set; }
        internal Guid? RejectReviewerId { get; private set; }
        internal SupplierManagementResult ApproveResult { get; set; } = new()
        {
            Outcome = SupplierManagementOutcome.NotFound
        };

        public Task<AdminSupplierListResponse> GetAdminListAsync(
            AdminSupplierListQuery query, CancellationToken cancellationToken)
        {
            AdminListCalls++;
            AdminListQuery = query;
            return Task.FromResult(new AdminSupplierListResponse
            {
                Items = [],
                Page = query.Page,
                PageSize = query.PageSize
            });
        }

        public Task<AdminSupplierDetailsResponse?> GetAdminDetailsAsync(
            int supplierId, CancellationToken cancellationToken)
        {
            AdminDetailsId = supplierId;
            return Task.FromResult<AdminSupplierDetailsResponse?>(null);
        }

        public Task<IReadOnlyList<SupplierManagementResponse>> GetPendingAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<SupplierManagementResponse> response = Array.Empty<SupplierManagementResponse>();
            return Task.FromResult(response);
        }

        public Task<SupplierManagementResult> ApproveAsync(
            int supplierId, Guid reviewerAdminId, CancellationToken cancellationToken)
        {
            ApproveCalls++;
            ApproveReviewerId = reviewerAdminId;
            return Task.FromResult(ApproveResult);
        }

        public Task<SupplierManagementResult> RejectAsync(
            int supplierId, string rejectionReason, Guid reviewerAdminId, CancellationToken cancellationToken)
        {
            RejectCalls++;
            RejectReviewerId = reviewerAdminId;
            return Task.FromResult(new SupplierManagementResult { Outcome = SupplierManagementOutcome.NotFound });
        }
    }
}
