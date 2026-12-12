using System.Security.Cryptography;
using System.Text.Json;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Entities.Buyer;
using Ecommerce_Backend.Domain.Entities.Category;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Domain.Entities.Notification;
using Ecommerce_Backend.Domain.Entities.Order;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Entities.Review;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using CategoryEntity = Ecommerce_Backend.Domain.Entities.Category.Category;
using NotificationEntity = Ecommerce_Backend.Domain.Entities.Notification.Notification;
using ProductEntity = Ecommerce_Backend.Domain.Entities.Product.Product;
using SupplierEntity = Ecommerce_Backend.Domain.Entities.Supplier.Supplier;

namespace Ecommerce_Backend.Infrastructure.Data.Seed;

/// <summary>
/// Development-only, additive demo data. Stable natural keys make reruns idempotent;
/// collisions with unrelated data fail instead of overwriting it.
/// </summary>
public sealed class DevelopmentDemoSeeder(
    ApplicationDbContext dbContext,
    UserManager<ApplicationUser> userManager,
    IdentityRoleSeeder roleSeeder,
    IdentityAdminSeeder adminSeeder,
    IProductImageStorage productImageStorage)
{
    public const string AdminEmail = "admin.demo@bidlify.local";
    public const string AdminPassword = "Demo-Admin-2026!";

    public const string BuyerAshaEmail = "buyer.asha@bidlify.local";
    public const string BuyerNimalEmail = "buyer.nimal@bidlify.local";
    public const string SupplierLankaEmail = "supplier.lankatech@bidlify.local";
    public const string SupplierIslandEmail = "supplier.islanddigital@bidlify.local";
    public const string DemoPassword = "Demo-Account-2026!";

    private static readonly Guid BuyerAshaId = Guid.Parse("4b1d6b64-1b2d-4c2d-8a01-000000000001");
    private static readonly Guid BuyerNimalId = Guid.Parse("4b1d6b64-1b2d-4c2d-8a01-000000000002");
    private static readonly Guid SupplierLankaId = Guid.Parse("4b1d6b64-1b2d-4c2d-8a01-000000000011");
    private static readonly Guid SupplierIslandId = Guid.Parse("4b1d6b64-1b2d-4c2d-8a01-000000000012");
    private static readonly Guid DemoCheckoutKey = Guid.Parse("4b1d6b64-1b2d-4c2d-8a01-000000000101");

    private const string ComputingCode = "demo-computing";
    private const string MobileCode = "demo-mobile-accessories";
    private const string DemoTag = "[BIDLIFY-DEMO]";
    private const string SwiftBookImageKey = "04f5e62245df72124e0f0f3a61a1d6288864bda3c37f3e593b7744336f9563af";
    private const string AncHeadphonesImageKey = "353d7f207551b363815b782ddb713569edd821cf4b7e8d6d2169e36d2420be2f";
    private const string WorkMateImageKey = "0b4aeb31af4225b171e5fdd2b055001b44d00ffc4e3898a1a95d99ace4c5a9b7";
    private const int DemoImageWidth = 320;
    private const int DemoImageHeight = 240;
    private const int DemoImageJpegQuality = 90;
    private const int MaximumDemoImageBytes = 5 * 1024 * 1024;

    public async Task<DevelopmentDemoSeedSummary> SeedAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Reuse the existing guarded identity provisioners. They are idempotent and
        // reject an ineligible account occupying a demo email.
        await roleSeeder.SeedAsync(cancellationToken);
        await adminSeeder.SeedAsync(AdminEmail, AdminPassword, cancellationToken);
        productImageStorage.ValidateConfiguration();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;

        var asha = await EnsureAccountAsync(
            BuyerAshaEmail, BuyerAshaId, UserRoles.Buyer, DemoPassword, cancellationToken);
        var nimal = await EnsureAccountAsync(
            BuyerNimalEmail, BuyerNimalId, UserRoles.Buyer, DemoPassword, cancellationToken);
        var lankaUser = await EnsureAccountAsync(
            SupplierLankaEmail, SupplierLankaId, UserRoles.Supplier, DemoPassword, cancellationToken);
        var islandUser = await EnsureAccountAsync(
            SupplierIslandEmail, SupplierIslandId, UserRoles.Supplier, DemoPassword, cancellationToken);

        var ashaBuyer = await EnsureBuyerAsync(
            asha, "Asha Perera", "+94771234567", "42 Flower Road", "Colombo", cancellationToken);
        _ = await EnsureBuyerAsync(
            nimal, "Nimal Fernando", "+94772345678", "18 Lake View", "Kandy", cancellationToken);
        var lanka = await EnsureSupplierAsync(
            lankaUser, "LankaTech Solutions", "Tharindu Silva", "+94112345678",
            "Colombo", "No. 15 Union Place", "Colombo", "demo-business-0001", cancellationToken);
        var island = await EnsureSupplierAsync(
            islandUser, "Island Digital Traders", "Madhavi Jayasinghe", "+94812345678",
            "Kandy", "No. 8 Peradeniya Road", "Kandy", "demo-business-0002", cancellationToken);

        var electronics = await EnsureCategoryAsync(
            CategoryEntity.ElectronicsCode, "Electronics", null,
            "Electronics root category used by development demo data.", cancellationToken);
        var computing = await EnsureCategoryAsync(
            ComputingCode, "Computers & Laptops", electronics.Id,
            "Work and study computing equipment.", cancellationToken);
        var mobile = await EnsureCategoryAsync(
            MobileCode, "Mobile Accessories", electronics.Id,
            "Mobile devices and everyday accessories.", cancellationToken);

        await EnsureSupplierCategoryAsync(lanka.Id, computing.Id, cancellationToken);
        await EnsureSupplierCategoryAsync(lanka.Id, mobile.Id, cancellationToken);
        await EnsureSupplierCategoryAsync(island.Id, computing.Id, cancellationToken);
        await EnsureSupplierCategoryAsync(island.Id, mobile.Id, cancellationToken);

        var lankaLaptop = await EnsureProductAsync(
            lanka.Id, computing.Id, "[Demo] LankaTech SwiftBook 14",
            "A fictional Sri Lankan demo laptop for development catalogue flows.",
            285000m, 12, 24, SwiftBookImageKey,
            [("RAM", "16 GB"), ("Storage", "512 GB SSD")], cancellationToken);
        _ = await EnsureProductAsync(
            lanka.Id, mobile.Id, "[Demo] LankaTech ANC Headphones",
            "A fictional wireless headset used by the development demo catalogue.",
            45000m, 20, 12, AncHeadphonesImageKey,
            [("Battery", "35 hours"), ("Warranty", "12 months")], cancellationToken);
        var islandLaptop = await EnsureProductAsync(
            island.Id, computing.Id, "[Demo] Island Digital WorkMate 14",
            "A fictional alternative laptop for reverse-bidding offer comparisons.",
            275000m, 10, 18, WorkMateImageKey,
            [("RAM", "16 GB"), ("Storage", "512 GB SSD")], cancellationToken);

        var request = await EnsureBiddingRequestAsync(
            ashaBuyer.Id, computing.Id, lankaLaptop.Id, now, cancellationToken);
        var lankaBid = await EnsureSupplierBidAsync(
            request, lanka, lankaLaptop, 278000m, now, cancellationToken);
        _ = await EnsureSupplierBidAsync(
            request, island, islandLaptop, 269000m, now, cancellationToken);

        var order = await EnsureOrderAsync(
            asha.Id, lanka, lankaLaptop, now, cancellationToken);
        await EnsureReviewAsync(order, lankaLaptop.Id, cancellationToken);
        await EnsureNotificationAsync(
            asha.Id, NotificationType.OrderPlaced, "Demo order placed",
            "Your fictional LKR demo order has been placed.", "demo-order-placed",
            RelatedEntityType.Order, order.Id.ToString("D"), now, cancellationToken);
        await EnsureNotificationAsync(
            lankaUser.Id, NotificationType.NewOrderReceived, "Demo order received",
            "A fictional LKR demo order is ready for supplier review.", "demo-order-received",
            RelatedEntityType.Order, order.Id.ToString("D"), now, cancellationToken);
        await EnsureNotificationAsync(
            asha.Id, NotificationType.BiddingUpdate, "Demo bidding request is open",
            "Two fictional suppliers have submitted LKR offers for your demo request.",
            "demo-bidding-open", RelatedEntityType.BiddingRequest, request.Id.ToString(), now, cancellationToken);
        await EnsureNotificationAsync(
            lankaUser.Id, NotificationType.BiddingUpdate, "Demo offer submitted",
            "Your fictional LKR offer is visible in the demo bidding request.",
            $"demo-bidding-offer-{lankaBid.Id}", RelatedEntityType.BiddingRequest,
            request.Id.ToString(), now, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DevelopmentDemoSeedSummary(
            Accounts: 5,
            Buyers: 2,
            Suppliers: 2,
            Categories: 3,
            SupplierCategoryAssignments: 4,
            Products: 3,
            ProductImages: 3,
            BiddingRequests: 1,
            BiddingRequestItems: 1,
            SupplierOffers: 2,
            Orders: 1,
            OrderItems: 1,
            Payments: 1,
            Reviews: 1,
            Notifications: 4);
    }

    private async Task<ApplicationUser> EnsureAccountAsync(
        string email, Guid expectedId, string role, string password, CancellationToken cancellationToken)
    {
        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
        {
            if (existing.Id != expectedId || !existing.IsActive)
                throw new InvalidOperationException($"The demo account '{email}' is not the expected active account.");

            var roles = await userManager.GetRolesAsync(existing);
            if (roles.Count != 1 || roles[0] != role)
                throw new InvalidOperationException($"The demo account '{email}' has an unexpected role set.");

            return existing;
        }

        if (await dbContext.Users.AnyAsync(user => user.Id == expectedId, cancellationToken))
            throw new InvalidOperationException($"The deterministic demo account identifier for '{email}' is already in use.");

        var user = new ApplicationUser
        {
            Id = expectedId,
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            IsActive = true
        };
        var create = await userManager.CreateAsync(user, password);
        if (!create.Succeeded)
            throw new InvalidOperationException($"Identity rejected demo account '{email}'.");

        var roleResult = await userManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
            throw new InvalidOperationException($"Identity rejected role '{role}' for demo account '{email}'.");

        return user;
    }

    private async Task<Buyer> EnsureBuyerAsync(
        ApplicationUser user, string fullName, string phone, string address, string district,
        CancellationToken cancellationToken)
    {
        var buyer = await dbContext.Buyers.SingleOrDefaultAsync(
            candidate => candidate.ApplicationUserId == user.Id, cancellationToken);
        if (buyer is not null)
        {
            if (buyer.FullName != fullName || buyer.Phone != phone || buyer.Address != address || buyer.District != district)
                throw new InvalidOperationException($"The demo Buyer profile for '{user.Email}' does not match the seed plan.");
            return buyer;
        }

        buyer = new Buyer
        {
            ApplicationUserId = user.Id,
            FullName = fullName,
            Phone = phone,
            Address = address,
            District = district
        };
        dbContext.Buyers.Add(buyer);
        await dbContext.SaveChangesAsync(cancellationToken);
        return buyer;
    }

    private async Task<SupplierEntity> EnsureSupplierAsync(
        ApplicationUser user, string businessName, string ownerName, string phone, string district,
        string address, string city, string businessNumber, CancellationToken cancellationToken)
    {
        var supplier = await dbContext.Suppliers.SingleOrDefaultAsync(
            candidate => candidate.ApplicationUserId == user.Id, cancellationToken);
        if (supplier is not null)
        {
            if (supplier.BusinessName != businessName || supplier.BusinessRegistrationNumber != businessNumber ||
                supplier.ApprovalStatus != SupplierApprovalStatus.Approved)
                throw new InvalidOperationException($"The demo Supplier profile for '{user.Email}' is not eligible.");
            return supplier;
        }

        supplier = new SupplierEntity
        {
            ApplicationUserId = user.Id,
            BusinessName = businessName,
            OwnerContactName = ownerName,
            Phone = phone,
            District = district,
            BusinessAddress = address,
            CityOrTown = city,
            BusinessRegistrationNumber = businessNumber,
            BusinessType = "Retail technology",
            BusinessOfficialMail = user.Email,
            CompanyDescription = $"{DemoTag} Fictional development supplier.",
            OwnerResidentialAddress = address,
            OwnerMobileNumber = phone
        };
        supplier.Approve();
        dbContext.Suppliers.Add(supplier);
        await dbContext.SaveChangesAsync(cancellationToken);
        return supplier;
    }

    private async Task<CategoryEntity> EnsureCategoryAsync(
        string code, string name, int? parentId, string description, CancellationToken cancellationToken)
    {
        var category = await dbContext.Set<CategoryEntity>().SingleOrDefaultAsync(
            candidate => candidate.Code == code, cancellationToken);
        if (category is not null)
        {
            if (category.Name != name || category.ParentId != parentId)
                throw new InvalidOperationException($"The category code '{code}' is already used by unrelated data.");
            return category;
        }

        if (await dbContext.Set<CategoryEntity>().AnyAsync(candidate => candidate.Name == name, cancellationToken))
            throw new InvalidOperationException($"The category name '{name}' is already used by unrelated data.");

        category = new CategoryEntity { Code = code, Name = name, Description = description, ParentId = parentId };
        dbContext.Set<CategoryEntity>().Add(category);
        await dbContext.SaveChangesAsync(cancellationToken);
        return category;
    }

    private async Task EnsureSupplierCategoryAsync(
        int supplierId, int categoryId, CancellationToken cancellationToken)
    {
        if (!await dbContext.Set<SupplierCategory>().AnyAsync(
                link => link.SupplierId == supplierId && link.CategoryId == categoryId, cancellationToken))
        {
            dbContext.Set<SupplierCategory>().Add(new SupplierCategory { SupplierId = supplierId, CategoryId = categoryId });
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<ProductEntity> EnsureProductAsync(
        int supplierId, int categoryId, string name, string description, decimal price,
        int stock, int warrantyMonths, string imageKey, (string Key, string Value)[] specifications,
        CancellationToken cancellationToken)
    {
        await EnsureImageFixtureAsync(imageKey, cancellationToken);
        var expectedDescription = $"{DemoTag} {description}";
        var expectedBrand = name.Contains("LankaTech", StringComparison.Ordinal)
            ? "LankaTech"
            : "Island Digital";
        var product = await dbContext.Set<ProductEntity>()
            .Include(candidate => candidate.Images)
            .Include(candidate => candidate.Specifications)
            .SingleOrDefaultAsync(candidate => candidate.SupplierId == supplierId && candidate.Name == name,
                cancellationToken);
        if (product is not null)
        {
            if (product.CategoryId != categoryId || product.Description != expectedDescription || product.Price != price ||
                product.StockQuantity != stock || !product.Description.Contains(DemoTag, StringComparison.Ordinal))
                throw new InvalidOperationException($"The demo Product '{name}' does not match the seed plan.");

            if (product.Brand != expectedBrand)
            {
                product.Brand = expectedBrand;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var legacyImageKey = imageKey switch
            {
                SwiftBookImageKey => "demo/lankatech-swiftbook-14-cover.jpg",
                AncHeadphonesImageKey => "demo/lankatech-anc-headphones-cover.jpg",
                WorkMateImageKey => "demo/island-digital-workmate-14-cover.jpg",
                _ => null
            };
            var existingImage = product.Images.SingleOrDefault(image => image.StorageKey == imageKey)
                ?? (legacyImageKey is null
                    ? null
                    : product.Images.SingleOrDefault(image => image.StorageKey == legacyImageKey));
            if (existingImage is not null && existingImage.StorageKey != imageKey)
            {
                dbContext.Entry(existingImage).Property(image => image.StorageKey).CurrentValue = imageKey;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            if (!product.Images.Any(image => image.StorageKey == imageKey))
            {
                var image = new ProductImage(imageKey);
                if (!product.TryAddImage(image))
                    throw new InvalidOperationException($"The demo Product '{name}' cannot accept its sample image.");
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            var demoImage = product.Images.Single(image => image.StorageKey == imageKey);
            if (demoImage.ModerationStatus != ProductImageModerationStatus.Approved)
                product.TryApproveImage(demoImage.Id);
            if (!product.Images.Any(image => image.IsPrimary && image.ModerationStatus == ProductImageModerationStatus.Approved))
                product.TrySetPrimaryImage(demoImage.Id);
            if (product.Status == ProductStatus.Draft)
                product.TryPublish();
            await dbContext.SaveChangesAsync(cancellationToken);
            return product;
        }

        product = new ProductEntity
        {
            SupplierId = supplierId,
            CategoryId = categoryId,
            Name = name,
            Brand = expectedBrand,
            Description = expectedDescription,
            Price = price,
            StockQuantity = stock,
            WarrantyDurationMonths = warrantyMonths,
            CreatedAt = DateTime.UtcNow,
            Specifications = specifications.Select(item => new ProductSpecification
            {
                Key = item.Key, Value = item.Value
            }).ToList()
        };
        var pendingImage = new ProductImage(imageKey);
        if (!product.TryAddImage(pendingImage))
            throw new InvalidOperationException($"The demo Product '{name}' could not attach its sample image.");

        dbContext.Set<ProductEntity>().Add(product);
        await dbContext.SaveChangesAsync(cancellationToken);
        if (!product.TryApproveImage(pendingImage.Id) || !product.TrySetPrimaryImage(pendingImage.Id) ||
            !product.TryPublish())
            throw new InvalidOperationException($"The demo Product '{name}' could not reach Published state.");
        await dbContext.SaveChangesAsync(cancellationToken);
        return product;
    }

    private async Task EnsureImageFixtureAsync(
        string storageKey, CancellationToken cancellationToken)
    {
        var expectedBytes = CreateDeterministicJpeg(storageKey);
        if (await ExistingImageMatchesAsync(storageKey, expectedBytes, cancellationToken))
        {
            return;
        }

        var staged = false;
        try
        {
            await using (var source = new MemoryStream(expectedBytes, writable: false))
            {
                await productImageStorage.StageAsync(
                    storageKey, source, MaximumDemoImageBytes, cancellationToken);
                staged = true;
            }

            await productImageStorage.PromoteAsync(storageKey, cancellationToken);
            staged = false;
        }
        catch (ProductImageStorageConflictException) when (staged)
        {
            await productImageStorage.DeleteStagedAsync(storageKey, cancellationToken);
            staged = false;

            if (!await ExistingImageMatchesAsync(storageKey, expectedBytes, cancellationToken))
            {
                throw new ProductImageStorageConflictException();
            }
        }
        finally
        {
            if (staged)
            {
                await productImageStorage.DeleteStagedAsync(storageKey, cancellationToken);
            }
        }
    }

    private async Task<bool> ExistingImageMatchesAsync(
        string storageKey, byte[] expectedBytes, CancellationToken cancellationToken)
    {
        try
        {
            await using var existing = await productImageStorage.OpenFinalReadAsync(
                storageKey, cancellationToken);
            if (!existing.CanRead || !existing.CanSeek || existing.Length != expectedBytes.Length)
            {
                throw new ProductImageStorageConflictException();
            }

            existing.Position = 0;
            var buffer = new byte[16 * 1024];
            var offset = 0;
            try
            {
                while (offset < expectedBytes.Length)
                {
                    var count = await existing.ReadAsync(
                        buffer.AsMemory(0, Math.Min(buffer.Length, expectedBytes.Length - offset)),
                        cancellationToken);
                    if (count == 0 || !buffer.AsSpan(0, count).SequenceEqual(expectedBytes.AsSpan(offset, count)))
                    {
                        throw new ProductImageStorageConflictException();
                    }

                    offset += count;
                }
            }
            finally
            {
                Array.Clear(buffer);
            }

            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private static byte[] CreateDeterministicJpeg(string storageKey)
    {
        using var bitmap = new SKBitmap(
            DemoImageWidth, DemoImageHeight, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);

        var fixture = storageKey switch
        {
            SwiftBookImageKey => DemoImageFixture.OpenLaptop,
            AncHeadphonesImageKey => DemoImageFixture.Headphones,
            WorkMateImageKey => DemoImageFixture.ClosedLaptop,
            _ => DemoImageFixture.GenericElectronics
        };
        DrawProductBackground(canvas, fixture);
        switch (fixture)
        {
            case DemoImageFixture.OpenLaptop:
                DrawLaptop(canvas, open: true, new SKColor(184, 188, 194));
                break;
            case DemoImageFixture.ClosedLaptop:
                DrawLaptop(canvas, open: false, new SKColor(82, 88, 98));
                break;
            case DemoImageFixture.Headphones:
                DrawHeadphones(canvas);
                break;
            default:
                DrawGenericElectronics(canvas);
                break;
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, DemoImageJpegQuality)
            ?? throw new InvalidOperationException("SkiaSharp could not encode the demo JPEG fixture.");
        return encoded.ToArray();
    }

    private static void DrawProductBackground(SKCanvas canvas, DemoImageFixture fixture)
    {
        canvas.Clear(fixture == DemoImageFixture.OpenLaptop
            ? new SKColor(247, 243, 238)
            : fixture == DemoImageFixture.Headphones
                ? new SKColor(235, 238, 243)
                : new SKColor(231, 238, 248));
        using var shadow = new SKPaint
        {
            Color = new SKColor(30, 39, 52, 44),
            IsAntialias = true,
            Style = SKPaintStyle.Fill,
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4)
        };
        canvas.DrawOval(new SKRect(48, 188, 278, 223), shadow);
    }

    private static void DrawLaptop(SKCanvas canvas, bool open, SKColor bodyColor)
    {
        using var body = new SKPaint { Color = bodyColor, IsAntialias = true, Style = SKPaintStyle.Fill };
        using var edge = new SKPaint { Color = new SKColor(38, 43, 50), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2 };
        using var screen = new SKPaint { Color = new SKColor(20, 23, 28), IsAntialias = true, Style = SKPaintStyle.Fill };
        using var key = new SKPaint { Color = new SKColor(35, 39, 45), IsAntialias = false, Style = SKPaintStyle.Fill };
        using var trackpad = new SKPaint { Color = new SKColor(202, 205, 210), IsAntialias = true, Style = SKPaintStyle.Fill };

        if (open)
        {
            using var displayFrame = new SKPath();
            displayFrame.MoveTo(48, 42); displayFrame.LineTo(271, 36); displayFrame.LineTo(279, 145); displayFrame.LineTo(39, 145); displayFrame.Close();
            canvas.DrawPath(displayFrame, body);
            canvas.DrawPath(displayFrame, edge);
            using var display = new SKPath();
            display.MoveTo(56, 50); display.LineTo(263, 45); display.LineTo(270, 135); display.LineTo(49, 135); display.Close();
            canvas.DrawPath(display, screen);
        }

        using var basePath = new SKPath();
        basePath.MoveTo(open ? 38 : 34, open ? 144 : 139);
        basePath.LineTo(open ? 280 : 286, open ? 144 : 139);
        basePath.LineTo(302, 196);
        basePath.QuadTo(300, 204, 289, 205);
        basePath.LineTo(47, 205);
        basePath.QuadTo(35, 204, 33, 197);
        basePath.Close();
        canvas.DrawPath(basePath, body);
        canvas.DrawPath(basePath, edge);

        if (open)
        {
            for (var row = 0; row < 4; row++)
            for (var column = 0; column < 11; column++)
                canvas.DrawRoundRect(new SKRect(58 + column * 16, 153 + row * 7, 69 + column * 16, 158 + row * 7), 1, 1, key);
            canvas.DrawRoundRect(new SKRect(136, 183, 204, 198), 4, 4, trackpad);
        }
        else
        {
            using var lid = new SKPaint { Color = bodyColor, IsAntialias = true, Style = SKPaintStyle.Fill };
            canvas.DrawRoundRect(new SKRect(42, 142, 283, 181), 5, 5, lid);
            canvas.DrawRoundRect(new SKRect(42, 142, 283, 181), 5, 5, edge);
        }
    }

    private static void DrawHeadphones(SKCanvas canvas)
    {
        using var band = new SKPaint { Color = new SKColor(35, 39, 46), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 18, StrokeCap = SKStrokeCap.Round };
        using var cup = new SKPaint { Color = new SKColor(51, 57, 67), IsAntialias = true, Style = SKPaintStyle.Fill };
        using var cushion = new SKPaint { Color = new SKColor(26, 30, 37), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 9 };
        using var accent = new SKPaint { Color = new SKColor(170, 164, 153), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5 };
        var arch = new SKPath();
        arch.MoveTo(86, 132); arch.CubicTo(87, 28, 230, 21, 241, 132);
        canvas.DrawPath(arch, band);
        canvas.DrawCircle(92, 145, 42, cup); canvas.DrawCircle(222, 145, 42, cup);
        canvas.DrawCircle(92, 145, 30, cushion); canvas.DrawCircle(222, 145, 30, cushion);
        canvas.DrawLine(111, 101, 124, 79, accent); canvas.DrawLine(202, 79, 215, 101, accent);
    }

    private static void DrawGenericElectronics(SKCanvas canvas)
    {
        using var device = new SKPaint { Color = new SKColor(70, 76, 86), IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(new SKRect(82, 62, 238, 178), 12, 12, device);
        using var screen = new SKPaint { Color = new SKColor(18, 22, 28), IsAntialias = true, Style = SKPaintStyle.Fill };
        canvas.DrawRoundRect(new SKRect(96, 76, 224, 151), 6, 6, screen);
    }

    private enum DemoImageFixture
    {
        GenericElectronics,
        OpenLaptop,
        Headphones,
        ClosedLaptop
    }

    private async Task<BiddingRequest> EnsureBiddingRequestAsync(
        int buyerId, int categoryId, int referenceProductId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        const string title = "[Demo] Laptop for Colombo home office";
        var request = await dbContext.BiddingRequests
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(candidate => candidate.BuyerId == buyerId && candidate.Title == title,
                cancellationToken);
        if (request is not null)
        {
            if (request.StatusAt(now) != BiddingRequestStatus.Open || request.Items.Count != 1)
                throw new InvalidOperationException("The demo bidding request is not in the expected Open state.");
            return request;
        }

        var settings = await dbContext.ReverseBiddingSettingsVersions
            .OrderByDescending(candidate => candidate.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
            throw new InvalidOperationException("Reverse-bidding settings must exist before demo seeding.");

        var publishedAt = now.AddMinutes(-30);
        request = new BiddingRequest(buyerId, publishedAt);
        request.Edit(title, "Colombo 07", 300000m, 1440, null, publishedAt);
        request.Publish(settings.Id, 1440, publishedAt, now.AddDays(2), publishedAt);
        var item = new BiddingRequestItem();
        item.SetRequirements(categoryId, referenceProductId, "Business laptop", 1,
            "16 GB RAM, 512 GB SSD, Sinhala/English keyboard preferred.", 300000m, 0);
        request.Items.Add(item);
        dbContext.BiddingRequests.Add(request);
        await dbContext.SaveChangesAsync(cancellationToken);
        return request;
    }

    private async Task<SupplierBid> EnsureSupplierBidAsync(
        BiddingRequest request, SupplierEntity supplier, ProductEntity product,
        decimal unitPrice, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var bid = await dbContext.SupplierBids
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(candidate => candidate.BiddingRequestId == request.Id && candidate.SupplierId == supplier.Id,
                cancellationToken);
        if (bid is not null)
        {
            if (bid.Status != SupplierBidStatus.Active || bid.TotalAmount != unitPrice || bid.Items.Count != 1)
                throw new InvalidOperationException("The demo Supplier offer is not in the expected Active state.");
            return bid;
        }

        var requestItem = request.Items.Single();
        bid = new SupplierBid(request.Id, supplier.Id, now);
        var item = new SupplierBidItem
        {
            BiddingRequestItemId = requestItem.Id,
            ProductId = product.Id,
            Quantity = 1,
            UnitPrice = unitPrice,
            LineTotal = unitPrice,
            WarrantyMonths = product.WarrantyDurationMonths,
            DeliveryDays = 5,
            Specifications = "Synthetic demo offer; delivery within Colombo district.",
            Terms = "LKR price includes standard delivery."
        };
        bid.ReplaceQuote(unitPrice, "Fictional development offer with standard warranty.", [item],
            JsonSerializer.Serialize(new { product = product.Name, unitPrice, currency = "LKR" }), null, now);
        dbContext.SupplierBids.Add(bid);
        await dbContext.SaveChangesAsync(cancellationToken);
        return bid;
    }

    private async Task<Order> EnsureOrderAsync(
        Guid buyerUserId, SupplierEntity supplier, ProductEntity product,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var order = await dbContext.Orders
            .Include(candidate => candidate.Payment)
            .Include(candidate => candidate.Items)
            .SingleOrDefaultAsync(candidate => candidate.CheckoutKey == DemoCheckoutKey, cancellationToken);
        if (order is not null)
        {
            if (order.BuyerUserId != buyerUserId || order.SupplierId != supplier.Id || order.Payment is null)
                throw new InvalidOperationException("The deterministic demo order key is already in use.");
            return order;
        }

        var item = new OrderItem(product.Id, product.Name, 1, product.Price);
        order = Order.FromCheckout(
            buyerUserId, supplier.Id, "LKR", PaymentMethod.PayOnCollection, DemoCheckoutKey,
            [item], new OrderPickupSnapshot(supplier.BusinessAddress, supplier.District, "Demo handover point"), now);
        dbContext.Orders.Add(order);
        await dbContext.SaveChangesAsync(cancellationToken);

        var paidAt = now.AddMinutes(5);
        order.Payment!.ConfirmReceipt(supplier.ApplicationUserId, paidAt);
        order.MarkPaymentConfirmed();
        order.StartPreparing(now.AddMinutes(10));
        order.MarkReadyForPickup(now.AddMinutes(20));
        order.ConfirmCollection(now.AddMinutes(30));
        await dbContext.SaveChangesAsync(cancellationToken);
        return order;
    }

    private async Task EnsureReviewAsync(Order order, int productId, CancellationToken cancellationToken)
    {
        if (!await dbContext.Reviews.AnyAsync(
                review => review.OrderId == order.Id && review.ProductId == productId, cancellationToken))
        {
            dbContext.Reviews.Add(Review.Create(order.Id, productId, 5,
                "Fictional demo purchase; prompt delivery and a useful laptop.",
                order.CreatedAtUtc ?? DateTimeOffset.UtcNow));
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task EnsureNotificationAsync(
        Guid recipientUserId, NotificationType type, string title, string message, string eventKey,
        RelatedEntityType relatedType, string relatedId, DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        if (!await dbContext.Notifications.AnyAsync(
                notification => notification.RecipientUserId == recipientUserId && notification.EventKey == eventKey,
                cancellationToken))
        {
            dbContext.Notifications.Add(NotificationEntity.Create(
                recipientUserId, type, title, message, createdAtUtc, eventKey, relatedType, relatedId));
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}

public sealed record DevelopmentDemoSeedSummary(
    int Accounts,
    int Buyers,
    int Suppliers,
    int Categories,
    int SupplierCategoryAssignments,
    int Products,
    int ProductImages,
    int BiddingRequests,
    int BiddingRequestItems,
    int SupplierOffers,
    int Orders,
    int OrderItems,
    int Payments,
    int Reviews,
    int Notifications);
