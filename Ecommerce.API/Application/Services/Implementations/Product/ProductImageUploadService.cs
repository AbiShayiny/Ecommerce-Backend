using System.Data;
using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

public sealed class ProductImageUploadService(
    ApplicationDbContext dbContext,
    IProductRepository products,
    IAuthSessionService sessions,
    IJwtAccountStateReader jwtAccountState,
    ISupplierIdentityService supplierIdentity,
    ISupplierEligibilityService supplierEligibility,
    IProductImageStorage storage,
    IProductImageContentValidator contentValidator,
    IProductImageMalwareScanner malwareScanner,
    IValidator<UploadProductImageRequest> requestValidator,
    IProductImagePersistenceVerifier persistenceVerifier,
    ILogger<ProductImageUploadService> logger) : IProductImageUploadService
{
    private const long MaximumEncodedBytes = 5L * 1024 * 1024;
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    public async Task<ProductImageUploadResult> CheckAccessAsync(
        int productId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var eligibility = await CheckCurrentSupplierAsync(principal, account, sessionId, cancellationToken);
        if (eligibility.Status != ProductImageUploadStatus.Created)
        {
            return new(eligibility.Status);
        }

        var product = await products.GetOwnedProductImageUploadPreflightAsync(
            productId, eligibility.SupplierId!.Value, cancellationToken);
        if (product is null)
        {
            return new(ProductImageUploadStatus.NotFound);
        }

        return GetProductConflict(product) is { } code
            ? new(ProductImageUploadStatus.Conflict, ConflictCode: code)
            : new(ProductImageUploadStatus.Created);
    }

    public async Task<ProductImageUploadResult> UploadAsync(
        int productId,
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        UploadProductImageRequest request,
        CancellationToken cancellationToken)
    {
        var uploadId = Guid.NewGuid();
        var rawStorageKey = string.Empty;
        var normalizedStorageKey = string.Empty;
        var rawStaged = false;
        var normalizedStaged = false;
        var promoted = false;
        var persistenceConfirmed = false;
        var preservePromotedFile = false;
        var commitAttempted = false;
        ProductImagePersistenceIdentity? persistenceIdentity = null;
        ProductImage? persistedImage = null;
        ProductEntity? persistedProduct = null;

        try
        {
            var access = await CheckAccessAsync(productId, principal, account, sessionId, cancellationToken);
            if (access.Status != ProductImageUploadStatus.Created)
            {
                return access;
            }

            var validation = await requestValidator.ValidateAsync(request, cancellationToken);
            if (!validation.IsValid)
            {
                var firstCode = validation.Errors[0].ErrorCode;
                return new(firstCode switch
                {
                    "FileTooLarge" => ProductImageUploadStatus.TooLarge,
                    "UnsupportedImageFormat" => ProductImageUploadStatus.UnsupportedFormat,
                    _ => ProductImageUploadStatus.InvalidRequest
                });
            }

            var file = request.File!;
            if (file.Length > MaximumEncodedBytes)
            {
                return new(ProductImageUploadStatus.TooLarge);
            }

            try
            {
                storage.ValidateConfiguration();
            }
            catch (ProductImageStorageUnavailableException)
            {
                return new(ProductImageUploadStatus.StorageUnavailable);
            }

            var extension = GetSafeExtension(file.FileName);
            rawStorageKey = storage.GenerateStorageKey();
            await using (var uploadStream = file.OpenReadStream())
            {
                try
                {
                    await storage.StageAsync(rawStorageKey, uploadStream, MaximumEncodedBytes, cancellationToken);
                }
                catch (ProductImageStorageCleanupException)
                {
                    rawStaged = true;
                    throw;
                }
            }

            rawStaged = true;
            var originalScan = await ScanStagedAsync(rawStorageKey, cancellationToken);
            if (originalScan == ProductImageMalwareVerdict.Malicious)
            {
                return new(ProductImageUploadStatus.MaliciousContent);
            }

            if (originalScan != ProductImageMalwareVerdict.Clean)
            {
                return new(ProductImageUploadStatus.ScannerUnavailable);
            }

            ProductImageContentValidationResult normalized;
            await using (var original = await storage.OpenStagedReadAsync(rawStorageKey, cancellationToken))
            {
                normalized = await contentValidator.NormalizeAsync(
                    original, extension, file.ContentType, cancellationToken);
            }

            var normalizedStatus = MapContentStatus(normalized.Status);
            if (normalizedStatus != ProductImageUploadStatus.Created)
            {
                return new(normalizedStatus);
            }

            var normalizedBytes = normalized.NormalizedBytes!;
            try
            {
                normalizedStorageKey = storage.GenerateStorageKey();
                await using var normalizedStream = new MemoryStream(normalizedBytes, writable: false);
                try
                {
                    await storage.StageAsync(
                        normalizedStorageKey, normalizedStream, MaximumEncodedBytes, cancellationToken);
                }
                catch (ProductImageStorageCleanupException)
                {
                    normalizedStaged = true;
                    throw;
                }
                normalizedStaged = true;
            }
            finally
            {
                Array.Clear(normalizedBytes);
            }

            var normalizedScan = await ScanStagedAsync(normalizedStorageKey, cancellationToken);
            if (normalizedScan == ProductImageMalwareVerdict.Malicious)
            {
                return new(ProductImageUploadStatus.MaliciousContent);
            }

            if (normalizedScan != ProductImageMalwareVerdict.Clean)
            {
                return new(ProductImageUploadStatus.ScannerUnavailable);
            }

            // The session service checks the authoritative session immediately before persistence.
            // The final transaction below repeats the check under row locks and holds eligibility
            // stable through commit.
            var sessionStillValid = await sessions.ValidateSessionAsync(
                sessionId, account.UserId, UserRoles.Supplier, cancellationToken);
            if (!sessionStillValid)
            {
                return new(ProductImageUploadStatus.Unauthorized);
            }

            var finalEligibility = ProductImageUploadStatus.Forbidden;
            string? conflictCode = null;
            await using (var transaction = await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, cancellationToken))
            {
                var currentSupplierId = await LockAndResolveSupplierAsync(account, sessionId, cancellationToken);
                if (currentSupplierId.Status != ProductImageUploadStatus.Created)
                {
                    finalEligibility = currentSupplierId.Status;
                }
                else
                {
                    var product = await products.LockOwnedProductForImageUploadAsync(
                        productId, currentSupplierId.SupplierId!.Value, cancellationToken);
                    if (product is null)
                    {
                        finalEligibility = ProductImageUploadStatus.NotFound;
                    }
                    else if (GetProductConflict(product) is { } productConflict)
                    {
                        finalEligibility = ProductImageUploadStatus.Conflict;
                        conflictCode = productConflict;
                    }
                    else
                    {
                        var image = new ProductImage(normalizedStorageKey);
                        if (!product.TryAddImage(image))
                        {
                            finalEligibility = ProductImageUploadStatus.Conflict;
                            conflictCode = "MaximumImagesReached";
                        }
                        else
                        {
                            dbContext.Set<ProductImage>().Add(image);
                            await storage.PromoteAsync(normalizedStorageKey, cancellationToken);
                            promoted = true;
                            await dbContext.SaveChangesAsync(cancellationToken);
                            persistedProduct = product;
                            persistedImage = image;
                            persistenceIdentity = new ProductImagePersistenceIdentity(
                                image.Id, image.ProductId, image.StorageKey);
                            finalEligibility = ProductImageUploadStatus.Created;
                            commitAttempted = true;
                            await transaction.CommitAsync(cancellationToken);
                            persistenceConfirmed = true;
                        }
                    }
                }
            }

            if (!persistenceConfirmed)
            {
                return new(finalEligibility, ConflictCode: conflictCode);
            }

            await DeleteStagedSafelyAsync(rawStorageKey, uploadId);
            rawStaged = false;
            await DeleteStagedSafelyAsync(normalizedStorageKey, uploadId);
            normalizedStaged = false;
            return CreatedResult(persistedProduct!, persistedImage!);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (commitAttempted)
            {
                var outcome = await persistenceVerifier.VerifyAsync(
                    dbContext.Database.GetDbConnection(), persistenceIdentity!.Value, uploadId);
                persistenceConfirmed = outcome == ProductImagePersistenceVerificationOutcome.Committed;
                preservePromotedFile = outcome == ProductImagePersistenceVerificationOutcome.Unknown;
            }

            throw;
        }
        catch (Exception exception) when (commitAttempted)
        {
            var outcome = await persistenceVerifier.VerifyAsync(
                dbContext.Database.GetDbConnection(), persistenceIdentity!.Value, uploadId);
            if (outcome == ProductImagePersistenceVerificationOutcome.Committed)
            {
                persistenceConfirmed = true;
                logger.LogWarning(
                    "Product Image upload {UploadId} had an ambiguous commit response; persistence was confirmed.",
                    uploadId);
                return CreatedResult(persistedProduct!, persistedImage!);
            }

            if (outcome == ProductImagePersistenceVerificationOutcome.Unknown)
            {
                preservePromotedFile = true;
                logger.LogCritical(
                    "Product Image upload {UploadId} has an unresolved database commit outcome. Storage was preserved for reconciliation.",
                    uploadId);
                throw new ProductImagePersistenceOutcomeUnknownException();
            }

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
            throw;
        }
        finally
        {
            if (rawStaged)
            {
                await DeleteStagedSafelyAsync(rawStorageKey, uploadId);
            }

            if (normalizedStaged)
            {
                await DeleteStagedSafelyAsync(normalizedStorageKey, uploadId);
            }

            if (promoted && !persistenceConfirmed && !preservePromotedFile)
            {
                await DeleteFinalSafelyAsync(normalizedStorageKey, uploadId);
            }
        }
    }

    private async Task<EligibilityResult> CheckCurrentSupplierAsync(
        ClaimsPrincipal principal,
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        if (principal.Identity?.IsAuthenticated != true || account.UserId == Guid.Empty || sessionId == Guid.Empty)
        {
            return new(ProductImageUploadStatus.Unauthorized);
        }

        var state = await jwtAccountState.CheckAsync(account.UserId, account.TokenVersion, cancellationToken);
        if (state == JwtAccountState.DatabaseUnavailable)
        {
            return new(ProductImageUploadStatus.DatabaseUnavailable);
        }

        if (state != JwtAccountState.Current ||
            !await sessions.ValidateSessionAsync(sessionId, account.UserId, UserRoles.Supplier, cancellationToken))
        {
            return new(ProductImageUploadStatus.Unauthorized);
        }

        var identity = await supplierIdentity.ResolveAsync(principal, cancellationToken);
        if (identity.ApplicationUserId != account.UserId)
        {
            return new(ProductImageUploadStatus.Forbidden);
        }

        var eligibility = supplierEligibility.Evaluate(identity, SupplierEligibilityOperation.CreateProduct);
        if (!eligibility.IsAllowed || eligibility.SupplierId is not > 0)
        {
            return new(ProductImageUploadStatus.Forbidden);
        }

        return new(ProductImageUploadStatus.Created, eligibility.SupplierId);
    }

    private async Task<EligibilityResult> LockAndResolveSupplierAsync(
        AuthenticatedJwtAccount account,
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var nowOffset = DateTimeOffset.UtcNow;
        var user = await dbContext.Users.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AspNetUsers] WITH (HOLDLOCK) WHERE [Id] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (user is null || !user.IsActive || user.TokenVersion != account.TokenVersion ||
            (user.LockoutEnabled && user.LockoutEnd is { } lockoutEnd && lockoutEnd >= nowOffset))
        {
            return new(ProductImageUploadStatus.Unauthorized);
        }

        var roles = await dbContext.Database.SqlQuery<string>($"""
            SELECT [r].[Name] AS [Value]
            FROM [AspNetUserRoles] AS [ur] WITH (HOLDLOCK)
            INNER JOIN [AspNetRoles] AS [r] WITH (HOLDLOCK) ON [r].[Id] = [ur].[RoleId]
            WHERE [ur].[UserId] = {account.UserId}
            """).ToListAsync(cancellationToken);
        if (roles.Count != 1 || roles[0] != UserRoles.Supplier)
        {
            return new(ProductImageUploadStatus.Forbidden);
        }

        var suppliers = await dbContext.Suppliers.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[Suppliers] WITH (HOLDLOCK)
            WHERE [ApplicationUserId] = {account.UserId}
            """).AsNoTracking().Take(2).ToListAsync(cancellationToken);
        if (suppliers.Count != 1 || suppliers[0].ApprovalStatus != SupplierApprovalStatus.Approved)
        {
            return new(ProductImageUploadStatus.Forbidden);
        }

        var session = await dbContext.AuthSessions.FromSqlInterpolated($"""
            SELECT * FROM [dbo].[AuthSessions] WITH (HOLDLOCK)
            WHERE [Id] = {sessionId} AND [UserId] = {account.UserId}
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (session is null || session.Role != UserRoles.Supplier || session.RevokedAtUtc is not null ||
            session.IdleExpiresAtUtc <= now || session.AbsoluteExpiresAtUtc <= now)
        {
            return new(ProductImageUploadStatus.Unauthorized);
        }

        return new(ProductImageUploadStatus.Created, suppliers[0].Id);
    }

    private async Task<ProductImageMalwareVerdict> ScanStagedAsync(
        string storageKey,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await storage.OpenStagedReadAsync(storageKey, cancellationToken);
            var result = await malwareScanner.ScanAsync(stream, cancellationToken);
            return result.Verdict;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            logger.LogWarning(
                "Product Image malware scan failed closed. Failure type {FailureType}.",
                failure.GetType().Name);
            return ProductImageMalwareVerdict.Unavailable;
        }
    }

    private async Task DeleteStagedSafelyAsync(string storageKey, Guid uploadId)
    {
        if (string.IsNullOrEmpty(storageKey))
        {
            return;
        }

        using var cleanup = new CancellationTokenSource(CleanupTimeout);
        try
        {
            await storage.DeleteStagedAsync(storageKey, cleanup.Token);
        }
        catch (Exception failure)
        {
            logger.LogError(
                "Product Image upload {UploadId} staged-file cleanup failed. Failure type {FailureType}.",
                uploadId,
                failure.GetType().Name);
        }
    }

    private async Task DeleteFinalSafelyAsync(string storageKey, Guid uploadId)
    {
        using var cleanup = new CancellationTokenSource(CleanupTimeout);
        try
        {
            await storage.DeleteFinalAsync(storageKey, cleanup.Token);
        }
        catch (Exception failure)
        {
            logger.LogCritical(
                "Product Image upload {UploadId} compensating cleanup failed; reconcile the private storage entry. Failure type {FailureType}.",
                uploadId,
                failure.GetType().Name);
        }
    }

    private static ProductImageUploadResult CreatedResult(ProductEntity product, ProductImage image)
    {
        var response = ProductImageMapper.MapSupplierImages(product)
            .Single(candidate => candidate.Id == image.Id);
        return new(ProductImageUploadStatus.Created, response);
    }

    private static ProductImageUploadStatus MapContentStatus(ProductImageContentValidationStatus status) =>
        status switch
        {
            ProductImageContentValidationStatus.Valid => ProductImageUploadStatus.Created,
            ProductImageContentValidationStatus.UnsupportedFormat => ProductImageUploadStatus.UnsupportedFormat,
            ProductImageContentValidationStatus.EncodedSizeExceeded => ProductImageUploadStatus.TooLarge,
            ProductImageContentValidationStatus.DecodedSizeExceeded => ProductImageUploadStatus.InvalidImage,
            ProductImageContentValidationStatus.ProcessingUnavailable => ProductImageUploadStatus.ImageProcessingUnavailable,
            _ => ProductImageUploadStatus.InvalidImage
        };

    private static string? GetProductConflict(ProductEntity product)
    {
        if (product.ModerationStatus == ProductModerationStatus.Suspended)
        {
            return "ProductSuspended";
        }

        if (product.Status is not (ProductStatus.Draft or ProductStatus.Published or ProductStatus.Deactivated))
        {
            return "InvalidProductLifecycle";
        }

        return product.CanAddImage() ? null : "MaximumImagesReached";
    }

    private static string GetSafeExtension(string filename)
    {
        var leaf = filename.Replace('\\', '/');
        var lastSlash = leaf.LastIndexOf('/');
        leaf = lastSlash >= 0 ? leaf[(lastSlash + 1)..] : leaf;
        return Path.GetExtension(leaf);
    }

    private sealed record EligibilityResult(ProductImageUploadStatus Status, int? SupplierId = null);
}

public sealed class ProductImagePersistenceOutcomeUnknownException : Exception
{
    public ProductImagePersistenceOutcomeUnknownException()
        : base("Product Image persistence outcome could not be established.")
    {
    }
}
