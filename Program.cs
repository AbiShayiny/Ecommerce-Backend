using System.Collections.Concurrent;
using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ecommerce_Backend.Application.DTOs.Admin;
using Ecommerce_Backend.Application.DTOs.Auth;
using Ecommerce_Backend.Application.DTOs.Category;
using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Pickup;
using Ecommerce_Backend.Application.Services.Interfaces.Pickup;
using Ecommerce_Backend.Application.Repositories.Implementations.Pickup;
using Ecommerce_Backend.Application.Repositories.Interfaces.Pickup;
using Ecommerce_Backend.Application.Validators.Supplier;
using Ecommerce_Backend.Application.Validators.Admin;
using Ecommerce_Backend.Application.Validators.Auth;
using Ecommerce_Backend.Application.Validators.Category;
using Ecommerce_Backend.Application.Validators.Product;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using System.Threading.RateLimiting;
using Ecommerce_Backend.Application.Repositories.Implementations.Buyer;
using Ecommerce_Backend.Application.Repositories.Interfaces.Buyer;
using Ecommerce_Backend.Application.Repositories.Implementations.Chatbot;
using Ecommerce_Backend.Application.Repositories.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Repositories.Implementations.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Repositories.Implementations.Category;
using Ecommerce_Backend.Application.Repositories.Interfaces.Category;
using Ecommerce_Backend.Application.DTOs.Payment;
using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Repositories.Implementations.Cart;
using Ecommerce_Backend.Application.Repositories.Implementations.Order;
using Ecommerce_Backend.Application.Repositories.Interfaces.Order;
using Ecommerce_Backend.Application.Services.Implementations;
using Ecommerce_Backend.Application.Repositories.Interfaces.Cart;
using Ecommerce_Backend.Application.Repositories.Implementations.Product;
using Ecommerce_Backend.Application.Repositories.Interfaces.Product;
using Ecommerce_Backend.Application.Repositories.Interfaces.Review;
using Ecommerce_Backend.Application.Repositories.Implementations.Review;
using Ecommerce_Backend.Application.Services.Implementations.Review;
using Ecommerce_Backend.Application.Services.Interfaces.Review;
using Ecommerce_Backend.Application.DTOs.Review;
using Ecommerce_Backend.Application.Validators.Review;
using Ecommerce_Backend.Application.Services.Implementations.Cart;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using Ecommerce_Backend.Application.Validators.Cart;
using Ecommerce_Backend.Application.Repositories.Implementations.Payment;
using Ecommerce_Backend.Application.Repositories.Interfaces.Payment;
using Ecommerce_Backend.Application.Services.Implementations.Payment;
using Ecommerce_Backend.Application.Services.Interfaces.Payment;
using Ecommerce_Backend.Application.Validators.Payment;
using FluentValidation;
using Ecommerce_Backend.Application.Services.Implementations.Admin;
using Ecommerce_Backend.Application.Services.Implementations.Auth;
using Ecommerce_Backend.Application.Services.Implementations.Buyer;
using Ecommerce_Backend.Application.Services.Implementations.Chatbot;
using Ecommerce_Backend.Application.Services.Implementations.Notification;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Application.Repositories.Implementations.Bidding;
using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Bidding;
using Ecommerce_Backend.Application.Services.Interfaces.Bidding;
using Ecommerce_Backend.Application.Validators.Bidding;
using Ecommerce_Backend.Application.Services.Implementations.Supplier;
using Ecommerce_Backend.Application.Services.Implementations.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Admin;
using Ecommerce_Backend.Application.Services.Interfaces.Auth;
using Ecommerce_Backend.Application.Services.Interfaces.Buyer;
using Ecommerce_Backend.Application.Services.Implementations.Promotion;
using Ecommerce_Backend.Application.Services.Interfaces.Promotion;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Notification;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Configuration;
using Ecommerce_Backend.Controllers.Auth;
using Ecommerce_Backend.Controllers.Chatbot;
using Ecommerce_Backend.Controllers.Supplier;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Entities.Identity;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Infrastructure.Data.Seed;
using Ecommerce_Backend.Infrastructure.ExternalServices.Authentication;
using Ecommerce_Backend.Infrastructure.ExternalServices.Email;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage.Local;
using Ecommerce_Backend.Infrastructure.ExternalServices.FileValidation;
using Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Ecommerce_Backend.Application.Services.Interfaces.Category;

namespace Ecommerce_Backend
{
    public class Program
    {
        private const string SeedRolesCommand = "--seed-roles";
        private const string SeedDevelopmentDemoCommand = "--seed-development-demo";
        private const string SeedAdminCommand = "--seed-admin";
        private const string ResetAdminPasswordCommand = "--reset-admin-password";
        private const string VerifyAdminPasswordCommand = "--verify-admin-password";
        private const string VerifyJwtCommand = "--verify-jwt";

        public static async Task<int> Main(string[] args)
        {
            if (Array.IndexOf(args, VerifyAdminPasswordCommand) >= 0)
            {
                if (args is not [VerifyAdminPasswordCommand] || !IsDevelopmentInvocation())
                {
                    Console.Error.WriteLine(
                        "Admin password verification requires Development and --verify-admin-password as the sole argument.");
                    return 2;
                }

                return await VerifyAdminPasswordAsync();
            }

            if (Array.IndexOf(args, ResetAdminPasswordCommand) >= 0)
            {
                if (args is not [ResetAdminPasswordCommand] || !IsDevelopmentInvocation())
                {
                    Console.Error.WriteLine(
                        "Admin password reset requires Development and --reset-admin-password as the sole argument.");
                    return 2;
                }

                return await ResetAdminPasswordAsync();
            }

            if (Array.IndexOf(args, VerifyJwtCommand) >= 0)
            {
                if (args is not [VerifyJwtCommand] || !IsDevelopmentInvocation())
                {
                    Console.WriteLine("JWT verification: FAIL (requires Development and --verify-jwt as the sole argument).");
                    return 2;
                }

                return await VerifyJwtAsync();
            }

            if (Array.IndexOf(args, SeedDevelopmentDemoCommand) >= 0)
            {
                if (args is not [SeedDevelopmentDemoCommand] || !IsDevelopmentInvocation())
                {
                    Console.Error.WriteLine(
                        "Development demo seeding requires Development and --seed-development-demo as the sole argument.");
                    return 2;
                }

                return await SeedDevelopmentDemoAsync();
            }

            var seedAdminIndex = Array.IndexOf(args, SeedAdminCommand);

            if (seedAdminIndex >= 0)
            {
                if (seedAdminIndex != 0 ||
                    Array.IndexOf(args, SeedAdminCommand, 1) >= 0 ||
                    Array.IndexOf(args, SeedRolesCommand) >= 0)
                {
                    Console.Error.WriteLine(
                        "Specify --seed-admin once, as the first application argument, "
                        + "and run --seed-roles separately.");
                    return 2;
                }

                return await SeedAdminAsync(args[1..]);
            }

            var seedCommandIndex = Array.IndexOf(args, SeedRolesCommand);

            if (seedCommandIndex >= 0)
            {
                if (seedCommandIndex != 0 ||
                    Array.IndexOf(args, SeedRolesCommand, 1) >= 0)
                {
                    Console.Error.WriteLine(
                        "Specify --seed-roles once, as the first application argument.");
                    return 2;
                }

                return await SeedRolesAsync(args[1..]);
            }

            var app = BuildApplication(args, seedRoles: false);

            // Configure the HTTP request pipeline.
            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            app.Use(async (context, next) =>
            {
                var isAdminPendingImageList = context.Request.Path.Equals(
                    "/api/admin/products/images/pending", StringComparison.OrdinalIgnoreCase);
                var isAdminImagePreview = IsAdminProductImagePreviewPath(context.Request.Path);
                var isAdminImageModeration = IsAdminProductImageModerationPath(context.Request.Path);
                var isAssistantConversationCreate = HttpMethods.IsPost(context.Request.Method) &&
                    string.Equals(context.Request.Path.Value?.TrimEnd('/'),
                        "/api/assistant/conversations", StringComparison.OrdinalIgnoreCase);
                var isAssistantConversationHistory = HttpMethods.IsGet(context.Request.Method) &&
                    IsAssistantConversationHistoryPath(context.Request.Path);
                var isAssistantMessageSubmit = HttpMethods.IsPost(context.Request.Method) &&
                    IsAssistantMessageSubmitPath(context.Request.Path);
                if (isAdminPendingImageList || isAdminImagePreview || isAdminImageModeration)
                {
                    context.Response.Headers.CacheControl = "no-store";
                }

                if (isAssistantConversationCreate || isAssistantConversationHistory || isAssistantMessageSubmit)
                {
                    context.Response.Headers.CacheControl = "no-store";
                }

                if (isAssistantMessageSubmit &&
                    context.Request.ContentLength is > AssistantMessagesController.MaximumRequestBodyBytes)
                {
                    context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                    return;
                }

                if (isAdminImagePreview || isAdminImageModeration)
                {
                    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                }

                if (!context.Request.IsHttps && HttpMethods.IsPost(context.Request.Method) &&
                    (context.Request.Path == "/api/auth/refresh" ||
                     context.Request.Path == "/api/auth/refresh/" ||
                     context.Request.Path == "/api/auth/logout" ||
                     context.Request.Path == "/api/auth/logout/"))
                {
                    context.Response.Headers.CacheControl = "no-store";
                }

                await next(context);
            });
            app.UseHttpsRedirection();
            app.UseRouting();
            app.UseCors();
            app.UseAuthentication();
            app.UseRateLimiter();
            app.UseAuthorization();

            app.MapControllers();
            await app.RunAsync();
            return 0;
        }

        private static bool IsDevelopmentInvocation()
        {
            var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

            return string.Equals(environment, Environments.Development, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAdminProductImagePreviewPath(PathString path)
        {
            var segments = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return segments is { Length: 6 } &&
                string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[1], "admin", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[2], "products", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[4], "images", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAdminProductImageModerationPath(PathString path)
        {
            var segments = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return segments is { Length: 7 } &&
                string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[1], "admin", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[2], "products", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[4], "images", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[6], "moderation-status", StringComparison.OrdinalIgnoreCase);
        }

        internal static WebApplication BuildApplication(
            string[] args, bool seedRoles, bool resetAdminPassword = false) =>
            BuildApplicationCore(args, seedRoles, resetAdminPassword, seedDevelopmentDemo: false);

        private static WebApplication BuildDevelopmentDemoApplication(string[] args) =>
            BuildApplicationCore(args, seedRoles: true, resetAdminPassword: false, seedDevelopmentDemo: true);

        private static WebApplication BuildApplicationCore(
            string[] args, bool seedRoles, bool resetAdminPassword, bool seedDevelopmentDemo)
        {
            var builder = WebApplication.CreateBuilder(args);

            if (seedRoles)
            {
                builder.Logging.ClearProviders();
            }

            var connectionString = builder.Configuration.GetConnectionString("EcommerceDatabase");

            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "Configure the ConnectionStrings:EcommerceDatabase setting.");
            }

            builder.Services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(connectionString));

            var identity = builder.Services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = Ecommerce_Backend.Domain.Constants.PasswordPolicy.MinimumLength;
                options.Password.RequiredUniqueChars = 1;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                options.User.RequireUniqueEmail = true;
            })
                .AddRoles<IdentityRole<Guid>>()
                .AddEntityFrameworkStores<ApplicationDbContext>();

            if (resetAdminPassword)
            {
                builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
                identity.AddTokenProvider<DataProtectorTokenProvider<ApplicationUser>>(
                    TokenOptions.DefaultProvider);
            }

            if (!seedRoles && !resetAdminPassword)
            {
                builder.Services.Configure<PasswordResetTokenProviderOptions>(options =>
                {
                    options.Name = PasswordResetDataProtectorTokenProvider.ProviderName;
                    options.TokenLifespan = TimeSpan.FromMinutes(30);
                });
                builder.Services.Configure<IdentityOptions>(options =>
                    options.Tokens.PasswordResetTokenProvider =
                        PasswordResetDataProtectorTokenProvider.ProviderName);
                identity.AddTokenProvider<PasswordResetDataProtectorTokenProvider>(
                    PasswordResetDataProtectorTokenProvider.ProviderName);
            }

            builder.Services.AddScoped<IdentityRoleSeeder>();

            if (seedRoles)
            {
                builder.Services.AddScoped<IdentityAdminSeeder>();
            }

            if (seedDevelopmentDemo)
            {
                builder.Services.AddOptions<SupplierIdentityDocumentStorageOptions>()
                    .Bind(builder.Configuration.GetSection(SupplierIdentityDocumentStorageOptions.SectionName));
                builder.Services.AddOptions<ProductImageStorageOptions>()
                    .Bind(builder.Configuration.GetSection(ProductImageStorageOptions.SectionName));
                builder.Services.AddScoped<IProductImageStorage, LocalProductImageStorage>();
                builder.Services.AddScoped<DevelopmentDemoSeeder>();
            }

            // Provisioning hosts also validate and resolve the session dependencies.
            builder.Services.AddScoped<AuthSessionService>();
            builder.Services.AddScoped<IAuthSessionService>(provider =>
                provider.GetRequiredService<AuthSessionService>());
            builder.Services.AddScoped<IJwtAccountStateReader, JwtAccountStateReader>();
            builder.Services.AddScoped<IJwtAccountStateStore, EfJwtAccountStateStore>();

            if (!seedRoles)
            {
                identity.AddSignInManager();
                AddJwtAuthentication(builder.Services, builder.Configuration);
                builder.Services.AddAuthorization();
            }
            else
            {
                builder.Services.AddScoped<JwtAccountStateEvents>();
            }

            // Add services to the container.
            builder.Services.AddControllers();

            var allowedCorsOrigins =
                builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
            builder.Services.AddCors(options =>
            {
                options.AddDefaultPolicy(policy =>
                {
                    if (allowedCorsOrigins.Length > 0)
                    {
                        policy.WithOrigins(allowedCorsOrigins);
                    }

                    policy.WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
                        .WithHeaders("Authorization", "Content-Type", "X-CSRF-Protection",
                            "If-Match", "Idempotency-Key", "Review-Operation-Id", "Bidding-Intent-Hash")
                        .WithExposedHeaders("ETag")
                        .AllowCredentials();
                });
                options.AddPolicy(SupplierProfileController.CorsPolicyName, policy =>
                {
                    if (allowedCorsOrigins.Length > 0)
                    {
                        policy.WithOrigins(allowedCorsOrigins);
                    }

                    policy.WithMethods("GET", "PUT")
                        .WithHeaders("Authorization", "Content-Type", "If-Match")
                        .WithExposedHeaders("ETag");
                });
                options.AddPolicy(AdminSupplierDocumentReviewCorsPolicy.Name, policy =>
                {
                    if (allowedCorsOrigins.Length > 0)
                    {
                        policy.WithOrigins(allowedCorsOrigins);
                    }

                    policy.WithMethods("GET")
                        .WithHeaders("Authorization")
                        .WithExposedHeaders("Content-Disposition", "Content-Type", "Cache-Control",
                            "Pragma", "X-Content-Type-Options", "Content-Security-Policy",
                            "Cross-Origin-Resource-Policy");
                });
            });

            if (!seedRoles)
            {
                builder.Services.AddDataProtection();
                builder.Services.AddScoped<INotificationQueryService, NotificationQueryService>();
                builder.Services.AddScoped<INotificationWriteService, NotificationWriteService>();
                builder.Services.AddScoped<IBiddingSettingsRepository, BiddingSettingsRepository>();
                builder.Services.AddScoped<IBiddingSettingsService, BiddingSettingsService>();
                builder.Services.AddScoped<IBiddingRequestRepository, BiddingRequestRepository>();
                builder.Services.AddScoped<IBiddingRequestService, BiddingRequestService>();
                builder.Services.AddScoped<AdminBiddingReadService>();
                builder.Services.AddScoped<BiddingNotificationWriter>();
                builder.Services.AddScoped<BiddingLifecycleProcessor>();
                builder.Services.AddHostedService<BiddingLifecycleWorker>();
                builder.Services.AddScoped<ISupplierBidRepository, SupplierBidRepository>();
                builder.Services.AddScoped<SupplierBidService>();
                builder.Services.AddScoped<IValidator<UpdateBiddingSettingsRequest>, UpdateBiddingSettingsRequestValidator>();
                builder.Services.AddScoped<IGoogleChallengeService, GoogleChallengeService>();
                builder.Services.Configure<GoogleAuthOptions>(
                    builder.Configuration.GetSection(GoogleAuthOptions.SectionName));
                builder.Services.AddScoped<IGoogleIdTokenValidator, GoogleIdTokenValidator>();
                builder.Services.AddScoped<IGoogleBuyerSignInService, GoogleBuyerSignInService>();
                builder.Services.AddScoped<IPasswordLoginService, PasswordLoginService>();

                if (!resetAdminPassword)
                {
                    var smtpEnabled = builder.Configuration.GetValue<bool>(
                        $"{SmtpEmailOptions.SectionName}:Enabled");
                    builder.Services.AddOptions<PasswordResetOptions>()
                        .Bind(builder.Configuration.GetSection(PasswordResetOptions.SectionName))
                        .Validate(options => !smtpEnabled ||
                            PasswordResetOptions.IsTrustedResetUrl(options.FrontendResetUrl),
                            "Configure PasswordReset:FrontendResetUrl as a trusted absolute HTTPS URL without query or fragment data.")
                        .ValidateOnStart();
                    builder.Services.AddOptions<SmtpEmailOptions>()
                        .Bind(builder.Configuration.GetSection(SmtpEmailOptions.SectionName))
                        .Validate(SmtpEmailOptions.IsValid,
                            "When SMTP is enabled, configure a secure SMTP host, port, credentials, and sender address.")
                        .ValidateOnStart();
                    builder.Services.AddSingleton<SmtpEmailQueue>();
                    builder.Services.AddSingleton<Ecommerce_Backend.Application.Services.Interfaces.Email.IEmailSender>(
                        services => services.GetRequiredService<SmtpEmailQueue>());
                    builder.Services.AddHostedService(services =>
                        services.GetRequiredService<SmtpEmailQueue>());
                    builder.Services.AddScoped<IPasswordResetRequestService, PasswordResetRequestService>();
                    builder.Services.AddScoped<IValidator<PasswordResetRequest>, PasswordResetRequestValidator>();
                    builder.Services.AddScoped<IPasswordResetConfirmationService, PasswordResetConfirmationService>();
                    builder.Services.AddScoped<IValidator<PasswordResetConfirmRequest>, PasswordResetConfirmRequestValidator>();
                }

                builder.Services.AddScoped<IBuyerRepository, BuyerRepository>();
                builder.Services.AddScoped<IBuyerRegistrationService, BuyerRegistrationService>();
                builder.Services.AddScoped<IBuyerProfileService, BuyerProfileService>();
                builder.Services.AddScoped<ISavedProductService, SavedProductService>();
                builder.Services.AddScoped<ISponsoredPromotionService, SponsoredPromotionService>();
                builder.Services.AddScoped<IAssistantConversationRepository, AssistantConversationRepository>();
                builder.Services.AddScoped<IAssistantConversationService, AssistantConversationService>();
                builder.Services.AddScoped<IAssistantMessageRepository, AssistantMessageRepository>();
                builder.Services.AddScoped<IAssistantMessageService, AssistantMessageService>();
                builder.Services.AddScoped<IAssistantCatalogueService, AssistantCatalogueService>();
                builder.Services.AddScoped<IAssistantRecommendationService, AssistantRecommendationService>();
                builder.Services.AddOptions<GeminiCompatibleAssistantAiProviderOptions>()
                    .Bind(builder.Configuration.GetSection(
                        GeminiCompatibleAssistantAiProviderOptions.SectionName))
                    .Validate(options => !options.Enabled ||
                        (options.TryGetEndpoint(out _) &&
                         options.HasValidApiKey &&
                         options.HasValidModel &&
                         options.HasValidTimeout),
                        "When Gemini is enabled, configure only the approved HTTPS endpoint, model, API key, and bounded timeout.")
                    .ValidateOnStart();
                builder.Services.AddSingleton<IAssistantAiProvider>(services =>
                {
                    var options = services
                        .GetRequiredService<Microsoft.Extensions.Options.IOptions<GeminiCompatibleAssistantAiProviderOptions>>()
                        .Value;

                    return options.Enabled
                        ? new GeminiCompatibleAssistantAiProvider(options)
                        : new UnconfiguredAssistantAiProvider();
                });
                builder.Services.AddSingleton<IAssistantProviderConcurrencyGate, AssistantProviderConcurrencyGate>();

                builder.Services.AddScoped<ISupplierRepository, SupplierRepository>();
                builder.Services.AddScoped<ISupplierRegistrationService, SupplierRegistrationService>();
                builder.Services.AddScoped<ISupplierManagementService, SupplierManagementService>();
                builder.Services.AddScoped<ISupplierLoginService, SupplierLoginService>();
                builder.Services.AddScoped<ISupplierReapplicationCredentialVerifier, SupplierLoginService>();
                builder.Services.AddScoped<ISupplierIdentityDocumentRepository, SupplierIdentityDocumentRepository>();
                builder.Services.AddScoped<ISupplierIdentityDocumentAccessAuditRepository, SupplierIdentityDocumentAccessAuditRepository>();
                builder.Services.AddScoped<ISupplierIdentityDocumentReviewService, SupplierIdentityDocumentReviewService>();
                builder.Services.AddScoped<ISupplierRegistrationPersistence, SupplierRegistrationPersistence>();
                builder.Services.AddScoped<IValidator<RegisterSupplierRequest>, RegisterSupplierRequestValidator>();
                builder.Services.AddScoped<IValidator<RejectSupplierRequest>, RejectSupplierRequestValidator>();
                builder.Services.AddScoped<IValidator<AdminSupplierListQuery>, AdminSupplierListQueryValidator>();
                builder.Services.AddScoped<IValidator<ReapplySupplierRequest>, ReapplySupplierRequestValidator>();
                builder.Services.AddScoped<ISupplierReapplicationPersistence, SupplierReapplicationPersistence>();
                builder.Services.AddScoped<ISupplierReapplicationService, SupplierReapplicationService>();
                builder.Services.AddScoped<ISupplierRegistrationOperationRepository, SupplierRegistrationOperationRepository>();
                builder.Services.AddScoped<ISupplierRegistrationDocumentCompletionService, SupplierRegistrationDocumentCompletionService>();
                builder.Services.AddScoped<ISupplierRegistrationDocumentUploadService, SupplierRegistrationDocumentUploadService>();
                builder.Services.AddScoped<ISupplierIdentityService, SupplierIdentityService>();
                builder.Services.AddScoped<ISupplierEligibilityService, SupplierEligibilityService>();
                builder.Services.AddScoped<ISupplierProfileService, SupplierProfileService>();
                builder.Services.AddScoped<IValidator<UpdateSupplierProfileRequest>, UpdateSupplierProfileRequestValidator>();
                builder.Services.AddScoped<ISupplierCategoryRepository, SupplierCategoryRepository>();
                builder.Services.AddScoped<ISupplierCategoryService, SupplierCategoryService>();
                builder.Services.AddScoped<ICategoryEligibilityService, CategoryEligibilityService>();
                builder.Services.AddScoped<ISupplierCollectionInformationService, SupplierCollectionInformationService>();
                builder.Services.AddScoped<IValidator<SupplierCollectionInformationRequest>, SupplierCollectionInformationRequestValidator>();
                builder.Services.AddScoped<IValidator<CreateCategoryRequest>, CreateCategoryRequestValidator>();
                builder.Services.AddScoped<IValidator<UpdateCategoryRequest>, UpdateCategoryRequestValidator>();
                builder.Services.AddScoped<IValidator<ReplaceSupplierCategoriesRequest>, ReplaceSupplierCategoriesRequestValidator>();

                builder.Services.AddOptions<SupplierIdentityDocumentStorageOptions>()
                    .Bind(builder.Configuration.GetSection(SupplierIdentityDocumentStorageOptions.SectionName))
                    .Validate(options => SupplierIdentityDocumentStorageOptions.IsValidRootPath(
                        options.RootPath, builder.Environment.ContentRootPath, builder.Environment.WebRootPath),
                        "Configure SupplierIdentityDocumentStorage:RootPath as a private absolute path outside application and web roots.")
                    .ValidateOnStart();
                builder.Services.AddScoped<ISupplierIdentityDocumentStorage, LocalSupplierIdentityDocumentStorage>();
                builder.Services.AddScoped<ISupplierRegistrationOperationLock, LocalSupplierRegistrationOperationLock>();
                builder.Services.AddScoped<ISupplierIdentityDocumentContentValidator, SupplierIdentityDocumentContentValidator>();
                // Product Image storage is optional at application startup. The upload path validates
                // its private root and fails closed if deployment has not configured it.
                builder.Services.AddOptions<ProductImageStorageOptions>()
                    .Bind(builder.Configuration.GetSection(ProductImageStorageOptions.SectionName));
                builder.Services.AddScoped<IProductImageStorage, LocalProductImageStorage>();
                builder.Services.AddSingleton<IProductImageContentValidator, ProductImageContentValidator>();
                builder.Services.AddOptions<ClamAvScannerOptions>()
                    .Bind(builder.Configuration.GetSection(ClamAvScannerOptions.SectionName))
                    .Validate(ClamAvScannerOptions.IsValid,
                        "Configure ClamAV with a loopback address and bounded timeouts.")
                    .ValidateOnStart();
                builder.Services.AddOptions<SupplierIdentityDocumentScanJobOptions>()
                    .Bind(builder.Configuration.GetSection(SupplierIdentityDocumentScanJobOptions.SectionName))
                    .Validate(SupplierIdentityDocumentScanJobOptions.IsValid,
                        "Configure bounded Supplier document scan-job batches, leases, and retry delays.")
                    .ValidateOnStart();
                var scanJobConfiguration = builder.Configuration
                    .GetSection(SupplierIdentityDocumentScanJobOptions.SectionName)
                    .Get<SupplierIdentityDocumentScanJobOptions>() ?? new SupplierIdentityDocumentScanJobOptions();
                var scannerConfiguration = builder.Configuration
                    .GetSection(ClamAvScannerOptions.SectionName)
                    .Get<ClamAvScannerOptions>() ?? new ClamAvScannerOptions();
                builder.Services.AddOptions<SupplierIdentityDocumentScanWorkerOptions>()
                    .Bind(builder.Configuration.GetSection(SupplierIdentityDocumentScanWorkerOptions.SectionName))
                    .Validate(SupplierIdentityDocumentScanWorkerOptions.IsValid,
                        "Configure bounded Supplier document scan polling and lease margins.")
                    .Validate(options => SupplierIdentityDocumentScanWorkerOptions.HasSufficientLease(
                        options, scanJobConfiguration, scannerConfiguration),
                        "When enabled, the scan lease must cover the scanner timeout and safety margin.")
                    .ValidateOnStart();
                builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
                builder.Services.AddSingleton<IPasswordResetRequestThrottle, PasswordResetRequestThrottle>();
                builder.Services.AddSingleton<ISupplierDocumentMalwareScanner, ClamAvSupplierDocumentMalwareScanner>();
                builder.Services.AddSingleton<IProductImageMalwareScanner, ProductImageMalwareScannerAdapter>();
                builder.Services.AddSingleton<IProductImagePersistenceVerifier, ProductImagePersistenceVerifier>();
                builder.Services.AddSingleton<IProductImageDeletionVerifier, ProductImageDeletionVerifier>();
                builder.Services.AddSingleton<IProductImageReorderVerifier, ProductImageReorderVerifier>();
                builder.Services.AddSingleton<IProductImageModerationVerifier, ProductImageModerationVerifier>();
                builder.Services.AddScoped<ISupplierIdentityDocumentScanJobRepository, SupplierIdentityDocumentScanJobRepository>();
                builder.Services.AddScoped<ISupplierIdentityDocumentScanCoordinator, SupplierIdentityDocumentScanCoordinator>();
                builder.Services.AddHostedService<SupplierIdentityDocumentScanWorker>();

                builder.Services.AddScoped<ICategoryRepository, CategoryRepository>();
                builder.Services.AddScoped<ICategoryService, CategoryService>();
                builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
                builder.Services.AddScoped<IPaymentService, PaymentService>();
                builder.Services.AddScoped<IValidator<SubmitPaymentReferenceRequest>, SubmitPaymentReferenceRequestValidator>();
                builder.Services.AddScoped<ICartRepository, CartRepository>();
                builder.Services.AddScoped<ICartService, CartService>();
                builder.Services.AddScoped<IValidator<AddCartItemRequest>, AddCartItemRequestValidator>();
                builder.Services.AddScoped<IProductRepository, ProductRepository>();
                builder.Services.AddScoped<IProductService, ProductService>();
                builder.Services.AddScoped<IProductImageContentReader, ProductImageContentReader>();
                builder.Services.AddScoped<IPublicProductImageRetrievalService, PublicProductImageRetrievalService>();
                builder.Services.AddScoped<IAdminProductImagePreviewService, AdminProductImagePreviewService>();
                builder.Services.AddScoped<IAdminProductImageModerationService, AdminProductImageModerationService>();
                builder.Services.AddScoped<IProductReviewRepository, ProductRepository>();
                builder.Services.AddScoped<IProductReviewService, ProductReviewService>();
                builder.Services.AddScoped<IValidator<ProductReviewsQuery>, ProductReviewsQueryValidator>();
                builder.Services.AddScoped<IReviewCreationRepository, ReviewCreationRepository>();
                builder.Services.AddScoped<IReviewCreationService, ReviewCreationService>();
                builder.Services.AddScoped<IValidator<CreateReviewRequest>, CreateReviewRequestValidator>();
                builder.Services.AddScoped<IReviewUpdateRepository, ReviewUpdateRepository>();
                builder.Services.AddScoped<IReviewUpdateService, ReviewUpdateService>();
                builder.Services.AddScoped<IReviewDeletionRepository, ReviewDeletionRepository>();
                builder.Services.AddScoped<IReviewDeletionService, ReviewDeletionService>();
                builder.Services.AddScoped<IValidator<UpdateReviewRequest>, UpdateReviewRequestValidator>();
                builder.Services.AddScoped<IProductImageUploadService, ProductImageUploadService>();
                builder.Services.AddScoped<IProductImageDeletionService, ProductImageDeletionService>();
                builder.Services.AddScoped<IProductImageReorderingService, ProductImageReorderingService>();
                builder.Services.AddScoped<IValidator<CreateProductRequest>, CreateProductRequestValidator>();
                builder.Services.AddScoped<IValidator<UpdateProductRequest>, UpdateProductRequestValidator>();
                builder.Services.AddScoped<IValidator<UploadProductImageRequest>, UploadProductImageRequestValidator>();
                builder.Services.AddScoped<IValidator<ReorderProductImagesRequest>, ReorderProductImagesRequestValidator>();
                builder.Services.AddScoped<IValidator<SupplierProductListQuery>, SupplierProductListQueryValidator>();
                builder.Services.AddScoped<IValidator<ProductListQuery>, ProductListQueryValidator>();
                builder.Services.AddScoped<IProductCheckoutInventory, ProductRepository>();
                builder.Services.AddScoped<IProductModerationRepository, ProductRepository>();
                builder.Services.AddScoped<ICheckoutService, CheckoutService>();
                builder.Services.AddScoped<IOrderReadRepository, OrderReadRepository>();
                builder.Services.AddScoped<OrderReadService>();
                builder.Services.AddScoped<IPickupReadService, PickupReadService>();
                builder.Services.AddScoped<PickupWriteRepository>();
                builder.Services.AddScoped<IPickupWriteRepository>(services => services.GetRequiredService<PickupWriteRepository>());
                builder.Services.AddScoped<IOrderProgressRepository>(services => services.GetRequiredService<PickupWriteRepository>());
                builder.Services.AddScoped<IPickupWriteService, PickupWriteService>();
                builder.Services.AddScoped<IValidator<CheckoutRequest>, CheckoutRequestValidator>();

                builder.Services.AddScoped<IAdminUserReadService, AdminUserReadService>();
                builder.Services.AddScoped<IAdminProfileReadService, AdminProfileReadService>();
                builder.Services.AddScoped<IAdminProfileUpdateService, AdminProfileUpdateService>();
                builder.Services.AddScoped<IValidator<UpdateAdminProfileRequest>, UpdateAdminProfileRequestValidator>();
                builder.Services.AddScoped<IAdminOrderReadService, AdminOrderReadService>();
                builder.Services.AddScoped<IAdminPendingProductImagesService, AdminPendingProductImagesService>();
                builder.Services.AddScoped<IAdminAccountStatusService, AdminAccountStatusService>();
                builder.Services.AddScoped<AdminSupplierApprovalService>();
                builder.Services.AddScoped<IValidator<SupplierApprovalRequest>, SupplierApprovalRequestValidator>();
                builder.Services.AddScoped<IValidator<AdminProductImageModerationRequest>, AdminProductImageModerationRequestValidator>();
                builder.Services.AddScoped<AdminProductModerationService>();
                builder.Services.AddScoped<AdminProductModerationDiscoveryService>();
                builder.Services.AddScoped<AdminProductImageDiscoveryService>();
                builder.Services.AddScoped<IValidator<ProductModerationRequest>, ProductModerationRequestValidator>();
                builder.Services.AddHostedService<GoogleChallengeCleanupService>();
                builder.Services.AddHostedService<AuthSessionCleanupService>();

                builder.Services.AddRateLimiter(options =>
                {
                    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                    options.OnRejected = (context, _) =>
                    {
                        context.HttpContext.Response.Headers.CacheControl = "no-store";
                        return ValueTask.CompletedTask;
                    };

                    options.AddPolicy(AuthController.GoogleChallengeRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 10));
                    options.AddPolicy(AuthController.GoogleSignInRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 10));
                    options.AddPolicy(AuthController.PasswordLoginRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 20));
                    options.AddPolicy(AuthController.PasswordResetRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 20));
                    options.AddPolicy(AuthController.PasswordResetConfirmRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 30));
                    options.AddPolicy(AuthController.RefreshTokenRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 20));
                    options.AddPolicy(AuthController.LogoutRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 10));
                    options.AddPolicy(SupplierAuthController.SupplierPasswordLoginRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 20));
                    options.AddPolicy(SupplierRegistrationController.RegistrationRateLimitPolicy,
                        context => CreateIpRateLimitPartition(context, permitLimit: 5));
                    options.AddPolicy(AssistantConversationsController.CreateRateLimitPolicy,
                        context => CreateBuyerRateLimitPartition(context, permitLimit: 5));
                    options.AddPolicy(AssistantMessagesController.SubmitRateLimitPolicy,
                        context => CreateBuyerRateLimitPartition(context, permitLimit: 5));
                });
            }

            // Configure Swagger
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();

            return builder.Build();
        }

        private static void AddJwtAuthentication(
            IServiceCollection services, IConfiguration configuration)
        {
            var jwt = configuration
                .GetRequiredSection(JwtOptions.SectionName)
                .Get<JwtOptions>();

            if (jwt is null ||
                string.IsNullOrWhiteSpace(jwt.Issuer) ||
                string.IsNullOrWhiteSpace(jwt.Audience))
            {
                throw new InvalidOperationException("Configure Jwt:Issuer and Jwt:Audience.");
            }

            if (string.IsNullOrWhiteSpace(jwt.SigningKey))
            {
                throw new InvalidOperationException("Configure Jwt:SigningKey.");
            }

            byte[] signingKeyBytes;

            try
            {
                signingKeyBytes = Convert.FromBase64String(jwt.SigningKey);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException("Jwt:SigningKey must contain valid Base64.");
            }

            if (signingKeyBytes.Length < 32)
            {
                throw new InvalidOperationException(
                    "Jwt:SigningKey must decode to at least 32 bytes.");
            }

            var issuer = jwt.Issuer;
            var audience = jwt.Audience;
            var signingKey = new SymmetricSecurityKey(signingKeyBytes);

            services.AddSingleton<IJwtTokenService>(_ =>
                new JwtTokenService(issuer, audience, signingKey));

            services.AddScoped<JwtAccountStateEvents>();
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.MapInboundClaims = false;
                    options.IncludeErrorDetails = false;

                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = issuer,
                        ValidateAudience = true,
                        ValidAudience = audience,
                        RequireSignedTokens = true,
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = signingKey,
                        ValidAlgorithms = new[] { JwtOptions.Algorithm },
                        RequireExpirationTime = true,
                        ValidateLifetime = true,
                        ClockSkew = JwtOptions.ClockSkew,
                        NameClaimType = JwtOptions.SubjectClaimType,
                        RoleClaimType = JwtOptions.RoleClaimType
                    };

                    options.EventsType = typeof(JwtAccountStateEvents);
                });
        }

        private static async Task<int> VerifyJwtAsync()
        {
            const string issuer = "local-jwt-verification";
            const string audience = "local-jwt-verification-client";
            const string authenticatedRoute = "/authenticated";
            const string adminRoute = "/admin";
            var signingKeyBytes = RandomNumberGenerator.GetBytes(64);
            var userId = Guid.NewGuid();
            var sessionId = Guid.NewGuid();
            var buyerId = Guid.NewGuid();
            var buyerSessionId = Guid.NewGuid();
            var revokedSessionId = Guid.NewGuid();
            var unavailableSessionId = Guid.NewGuid();

        const long adminVersion = 2_147_483_648L;
        const long buyerVersion = 5L;

            var accountStates = new JwtVerificationAccountStates();

accountStates.Set(userId, isActive: true, adminVersion);
accountStates.Set(buyerId, isActive: true, buyerVersion);
            var passed = 0;
            var total = 0;

            using var cancellation = new CancellationTokenSource();
            var cancellationToken = cancellation.Token;
            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;

            try
            {
                var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
                {
                    Args = [],
                    EnvironmentName = Environments.Development
                });
                builder.Logging.ClearProviders();
                builder.Configuration.Sources.Clear();
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [$"{JwtOptions.SectionName}:Issuer"] = issuer,
                    [$"{JwtOptions.SectionName}:Audience"] = audience,
                    [$"{JwtOptions.SectionName}:SigningKey"] = Convert.ToBase64String(signingKeyBytes)
                });

                builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
                builder.Services.AddRouting();
                builder.Services.AddSingleton<IJwtAccountStateReader>(accountStates);
                AddJwtAuthentication(builder.Services, builder.Configuration);
                builder.Services.AddAuthorization();
                builder.Services.AddScoped<IAuthSessionService>(_ => new VerificationSessionService(
                    [
                        (sessionId, userId, UserRoles.Admin, false),
                        (buyerSessionId, buyerId, UserRoles.Buyer, false),
                        (revokedSessionId, userId, UserRoles.Admin, true)
                    ], unavailableSessionId));

                builder.Services.AddSingleton<IJwtAccountStateStore, JwtVerificationSupplierAccountStateStore>();

                await using (var app = builder.Build())
                {
                    app.UseRouting();
                    app.UseAuthentication();
                    app.UseAuthorization();
                    app.MapGet(authenticatedRoute, () => Results.NoContent()).RequireAuthorization();
                    app.MapGet(adminRoute, () => Results.NoContent())
                        .RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireRole(UserRoles.Admin));

                    await app.StartAsync(cancellationToken);

                    try
                    {
                        using var client = new HttpClient(new HttpClientHandler
                        {
                            UseProxy = false,
                            AllowAutoRedirect = false,
                            UseCookies = false
                        })
                        {
                            BaseAddress = new Uri(app.Urls.Single()),
                            Timeout = TimeSpan.FromSeconds(10)
                        };

                        var tokenService = app.Services.GetRequiredService<IJwtTokenService>();
                        var earliestIssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        var admin = tokenService.IssueAccessToken(
    userId, UserRoles.Admin, sessionId, adminVersion);
                        var latestIssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        var adminParts = admin.AccessToken.Split('.');
                        using var header = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(adminParts[0]));
                        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(adminParts[1]));
                        var claims = payload.RootElement;

                        Report("HS256 algorithm", header.RootElement.GetProperty("alg").GetString() == "HS256");
                        Report("Issuer claim", claims.GetProperty("iss").GetString() == issuer);
                        Report("Audience claim", claims.GetProperty("aud").GetString() == audience);
                        Report("User ID claim",
                            claims.GetProperty("sub").GetString() == userId.ToString("D"));
                        Report("Admin role claim", claims.GetProperty("role").GetString() == UserRoles.Admin);
                        var hasIssuedAt = TryReadNumericClaim(claims, "iat", out var issuedAt);
                        var hasExpiration = TryReadNumericClaim(claims, "exp", out var expiresAt);
                        Report("Numeric issued-at claim",
                            hasIssuedAt && issuedAt >= earliestIssuedAt && issuedAt <= latestIssuedAt);
                        Report("Numeric expiration claim", hasExpiration);
                        Report("900-second issued lifetime",
                            hasIssuedAt && hasExpiration && expiresAt - issuedAt == 900 &&
                            admin.ExpiresInSeconds == 900);

                        await CheckStatusAsync(client, "Valid session-bound Admin token", authenticatedRoute,
                            admin.AccessToken, HttpStatusCode.NoContent);
                        await CheckStatusAsync(client, "Valid session-bound Admin token", adminRoute,
                            admin.AccessToken, HttpStatusCode.NoContent);

                       var buyer = tokenService.IssueAccessToken(
    buyerId, UserRoles.Buyer, buyerSessionId, buyerVersion);
                        await CheckStatusAsync(client, "Valid non-Admin token", authenticatedRoute,
                            buyer.AccessToken, HttpStatusCode.NoContent);
                        await CheckStatusAsync(client, "Valid non-Admin token", adminRoute,
                            buyer.AccessToken, HttpStatusCode.Forbidden);

                        accountStates.Set(buyerId, isActive: false, buyerVersion + 1);
                        await CheckStatusAsync(client, "Original token after deactivation", authenticatedRoute,
                            buyer.AccessToken, HttpStatusCode.Unauthorized);
                        accountStates.Set(buyerId, isActive: true, buyerVersion + 1);
                        await CheckStatusAsync(client, "Same token after reactivation", authenticatedRoute,
                            buyer.AccessToken, HttpStatusCode.Unauthorized);

                       var reactivatedBuyer = tokenService.IssueAccessToken(
    buyerId, UserRoles.Buyer, buyerSessionId, buyerVersion + 1);
                        await CheckStatusAsync(client, "Fresh token after reactivation", authenticatedRoute,
                            reactivatedBuyer.AccessToken, HttpStatusCode.NoContent);
                        await CheckStatusAsync(client, "Unrelated account token remains valid", adminRoute,
                            admin.AccessToken, HttpStatusCode.NoContent);

                        accountStates.Unavailable = true;
                        await CheckStatusAsync(client, "Unavailable account database", authenticatedRoute,
                            admin.AccessToken, HttpStatusCode.ServiceUnavailable);
                        accountStates.Unavailable = false;

                        var originalPayload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                            payload.RootElement.GetRawText())!;
                        originalPayload["role"] = JsonSerializer.SerializeToElement(UserRoles.Buyer);
                        var tamperedPayload = Base64UrlEncoder.Encode(
                            JsonSerializer.SerializeToUtf8Bytes(originalPayload));
                        var tamperedToken = $"{adminParts[0]}.{tamperedPayload}.{adminParts[2]}";

                        var signingCredentials = new SigningCredentials(
                            new SymmetricSecurityKey(signingKeyBytes), SecurityAlgorithms.HmacSha256);
                        var wrongKeyCredentials = new SigningCredentials(
                            new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(64)),
                            SecurityAlgorithms.HmacSha256);
                        var wrongAlgorithmCredentials = new SigningCredentials(
                            signingCredentials.Key, SecurityAlgorithms.HmacSha384);
                        var fixtureTime = DateTimeOffset.UtcNow;
JwtPayload CreatePayload() => new()
{
    ["iss"] = issuer,
    ["aud"] = audience,
    ["sub"] = userId.ToString("D"),
    ["role"] = UserRoles.Admin,
    [JwtOptions.SessionClaimType] = sessionId.ToString("D"),
    [JwtOptions.TokenVersionClaimType] = adminVersion,
    ["iat"] = fixtureTime.ToUnixTimeSeconds(),
    ["exp"] = fixtureTime.AddMinutes(15).ToUnixTimeSeconds()
};
                        string CreateVariant(Action<JwtPayload> change)
                        {
                            var fixture = CreatePayload();
                            change(fixture);
                            return WriteVerificationToken(fixture, signingCredentials);
                        }

                        string CreateRawVersionVariant(string versionProperties)
                        {
                            var fixture = CreatePayload();
                            fixture.Remove(JwtOptions.TokenVersionClaimType);
                            var json = JsonSerializer.Serialize(fixture);
                            var encodedPayload = Base64UrlEncoder.Encode(
                                Encoding.UTF8.GetBytes(json[..^1] + "," + versionProperties + "}"));
                            var signingInput = $"{adminParts[0]}.{encodedPayload}";
                            var signature = HMACSHA256.HashData(
                                signingKeyBytes, Encoding.ASCII.GetBytes(signingInput));
                            return $"{signingInput}.{Base64UrlEncoder.Encode(signature)}";
                        }

                        var validFixture = WriteVerificationToken(CreatePayload(), signingCredentials);
                        await CheckStatusAsync(client, "Valid signed fixture", adminRoute,
                            validFixture, HttpStatusCode.NoContent);

                        // Sign raw JSON so the duplicate property survives serialization.
                        var duplicateSidPayload = payload.RootElement.GetRawText()[..^1] +
                            $",\"sid\":\"{sessionId:D}\"}}";
                        var duplicateSidInput = $"{adminParts[0]}." +
                            Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(duplicateSidPayload));
                        var duplicateSidSignature = HMACSHA256.HashData(
                            signingKeyBytes, Encoding.ASCII.GetBytes(duplicateSidInput));
                        var duplicateSidToken = $"{duplicateSidInput}.{Base64UrlEncoder.Encode(duplicateSidSignature)}";

                        var expiredAt = fixtureTime - JwtOptions.ClockSkew - TimeSpan.FromMinutes(1);
                        (string Name, string? Token)[] rejectionCases =
                        [
                            ("Tampered payload", tamperedToken),
                            ("Incorrect signing key", WriteVerificationToken(CreatePayload(), wrongKeyCredentials)),
                            ("Disallowed algorithm", WriteVerificationToken(CreatePayload(), wrongAlgorithmCredentials)),
                            ("Unsigned token", WriteVerificationToken(CreatePayload(), credentials: null)),
                            ("Incorrect issuer", CreateVariant(fixture => fixture["iss"] = "incorrect-issuer")),
                            ("Incorrect audience", CreateVariant(fixture => fixture["aud"] = "incorrect-audience")),
                            ("Expired beyond clock skew", CreateVariant(fixture =>
                            {
                                fixture["iat"] = expiredAt.AddMinutes(-15).ToUnixTimeSeconds();
                                fixture["exp"] = expiredAt.ToUnixTimeSeconds();
                            })),
                            ("Missing expiration", CreateVariant(fixture => fixture.Remove("exp"))),
                            ("Missing subject", CreateVariant(fixture => fixture.Remove("sub"))),
                            ("Malformed subject", CreateVariant(fixture => fixture["sub"] = "invalid-guid")),
                            ("Empty subject", CreateVariant(fixture => fixture["sub"] = "")),
                            ("Empty GUID subject", CreateVariant(fixture => fixture["sub"] = Guid.Empty.ToString("D"))),

("Missing token version", CreateVariant(fixture =>
    fixture.Remove(JwtOptions.TokenVersionClaimType))),
("String token version", CreateRawVersionVariant(
    "\"token_version\":\"2147483648\"")),
("Null token version", CreateRawVersionVariant(
    "\"token_version\":null")),
("Fractional token version", CreateRawVersionVariant(
    "\"token_version\":2147483648.0")),
("Exponent token version", CreateRawVersionVariant(
    "\"token_version\":2147483648e0")),
("Overflowed token version", CreateRawVersionVariant(
    "\"token_version\":9223372036854775808")),
("Duplicate token version", CreateRawVersionVariant(
    "\"token_version\":2147483648,\"token_version\":2147483648")),
("Negative token version", CreateVariant(fixture =>
    fixture[JwtOptions.TokenVersionClaimType] = -1L)),
("Mismatched token version", CreateVariant(fixture =>
    fixture[JwtOptions.TokenVersionClaimType] = adminVersion + 1)),

                            ("Missing bearer token", null)
                        ];

                        foreach (var (name, token) in rejectionCases)
                        {
                            await CheckStatusAsync(client, name, authenticatedRoute,
                                token, HttpStatusCode.Unauthorized);
                            await CheckStatusAsync(client, name, adminRoute,
                                token, HttpStatusCode.Unauthorized);
                        }
                    }
                    finally
                    {
                        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        await app.StopAsync(shutdown.Token);
                    }
                }

                Console.WriteLine($"JWT verification: {(passed == total ? "PASS" : "FAIL")} ({passed}/{total} checks passed).");
                return passed == total ? 0 : 1;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Console.WriteLine($"JWT verification: FAIL (canceled; {passed}/{total} completed checks passed).");
                return 130;
            }
            catch (Exception)
            {
                Console.WriteLine($"JWT verification: FAIL (verification could not complete; {passed}/{total} completed checks passed).");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
                CryptographicOperations.ZeroMemory(signingKeyBytes);
            }

            void Report(string name, bool success)
            {
                total++;
                if (success)
                {
                    passed++;
                }

                Console.WriteLine($"{name}: {(success ? "PASS" : "FAIL")}");
            }

            async Task CheckStatusAsync(
                HttpClient client, string name, string route, string? token, HttpStatusCode expected)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, route);
                if (token is not null)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                using var response = await client.SendAsync(request, cancellationToken);
                Report($"{name} ({route}, expected {(int)expected}, actual {(int)response.StatusCode})",
                    response.StatusCode == expected);
            }
        }

        private sealed class JwtVerificationSupplierAccountStateStore : IJwtAccountStateStore
        {
            public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(false);
            }

            public Task<bool> HasExactlySupplierRoleAsync(Guid userId, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(false);
            }

            public Task<SupplierApprovalStatus?> GetSupplierApprovalStatusAsync(
                Guid userId, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult<SupplierApprovalStatus?>(null);
            }
        }
        private sealed class JwtVerificationAccountStates : IJwtAccountStateReader
        {
            private readonly System.Collections.Concurrent.ConcurrentDictionary<
                Guid, (bool IsActive, long Version)> _accounts = new();

            internal volatile bool Unavailable;

            internal void Set(Guid userId, bool isActive, long version) =>
                _accounts[userId] = (isActive, version);

            public Task<JwtAccountState> CheckAsync(
                Guid userId, long tokenVersion, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (Unavailable)
                {
                    return Task.FromResult(JwtAccountState.DatabaseUnavailable);
                }

                var current = _accounts.TryGetValue(userId, out var state) &&
                    state.IsActive && state.Version == tokenVersion;

                return Task.FromResult(
                    current ? JwtAccountState.Current : JwtAccountState.Rejected);
            }
        }

        private sealed class VerificationSessionService(
            (Guid SessionId, Guid UserId, string Role, bool Revoked)[] sessions,
            Guid unavailableSessionId) : IAuthSessionService
        {
            public Task<bool> ValidateSessionAsync(
                Guid sessionId, Guid userId, string expectedRole,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (sessionId == unavailableSessionId)
                {
                    throw new InvalidOperationException(
                        "Synthetic session store unavailable.");
                }

                var valid = sessions.Any(session =>
                    session.SessionId == sessionId &&
                    session.UserId == userId &&
                    session.Role == expectedRole &&
                    !session.Revoked);

                return Task.FromResult(valid);
            }

            public Task<AuthSessionCredentials?> CreateSessionAsync(
                Guid userId, string expectedRole, string expectedSecurityStamp,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<RefreshTokenRotationResult> RotateRefreshTokenAsync(
                string? refreshCredential,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<bool> RevokeSessionAsync(
                string? refreshCredential,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task RevokeAllUserSessionsAsync(
                Guid userId, byte revocationReason,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();

            public Task<bool> RecordActivityAsync(
                Guid sessionId, Guid userId,
                CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();
        }


        private static bool TryReadNumericClaim(JsonElement claims, string name, out long value)
        {
            value = 0;
            return claims.TryGetProperty(name, out var claim) &&
                claim.ValueKind == JsonValueKind.Number &&
                claim.TryGetInt64(out value);
        }

        private static string WriteVerificationToken(JwtPayload payload, SigningCredentials? credentials)
        {
            var header = credentials is null
                ? new JwtHeader { ["alg"] = "none" }
                : new JwtHeader(credentials);
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(header, payload));
        }

        private static RateLimitPartition<string> CreateIpRateLimitPartition(
            HttpContext context, int permitLimit)
        {
            var remoteIp = context.Connection.RemoteIpAddress;

            if (remoteIp?.IsIPv4MappedToIPv6 == true)
            {
                remoteIp = remoteIp.MapToIPv4();
            }

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: remoteIp?.ToString() ?? "unknown",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        }

        private static RateLimitPartition<string> CreateBuyerRateLimitPartition(
            HttpContext context, int permitLimit)
        {
            var claims = context.User.FindAll(JwtOptions.SubjectClaimType).Take(2).ToArray();
            var partitionKey = claims.Length == 1 && claims[0].Type == JwtOptions.SubjectClaimType &&
                Guid.TryParseExact(claims[0].Value, "D", out var buyerId) && buyerId != Guid.Empty
                ? $"buyer:{buyerId:D}"
                : "unauthenticated";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        }

        private static bool IsAssistantMessageSubmitPath(PathString path)
        {
            var segments = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return segments is { Length: 5 } &&
                string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[1], "assistant", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(segments[2], "conversations", StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParse(segments[3], out var conversationId) && conversationId != Guid.Empty &&
                string.Equals(segments[4], "messages", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAssistantConversationHistoryPath(PathString path)
        {
            const string routePrefix = "/api/assistant/conversations/";
            var value = path.Value?.TrimEnd('/');
            return value is not null &&
                value.StartsWith(routePrefix, StringComparison.OrdinalIgnoreCase) &&
                !value[routePrefix.Length..].Contains('/');
        }

        private static async Task<int> VerifyAdminPasswordAsync()
        {
            if (Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                Console.Error.WriteLine("Admin password verification requires an interactive terminal.");
                return 2;
            }

            using var cancellation = new CancellationTokenSource();
            var cancellationToken = cancellation.Token;
            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;

            try
            {
                var email = (await ReadProvisioningInputAsync(
                    "Admin email: ", 256, mask: false, cancellationToken: cancellationToken))?.Trim();

                if (string.IsNullOrEmpty(email) ||
                    !MailAddress.TryCreate(email, out var address) ||
                    !string.Equals(email, address.Address, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("Enter a valid email address.");
                    return 2;
                }

                var password = await ReadProvisioningInputAsync(
                    "Admin password: ", IdentityAdminSeeder.MaxPasswordLength,
                    mask: true, cancellationToken: cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                var result = PasswordVerificationResult.Failed;

                if (!string.IsNullOrEmpty(password))
                {
                    await using var app = BuildApplication([], seedRoles: true);
                    await using var scope = app.Services.CreateAsyncScope();
                    var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    var normalizer = scope.ServiceProvider.GetRequiredService<ILookupNormalizer>();
                    var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<ApplicationUser>>();
                    var normalizedEmail = normalizer.NormalizeEmail(email);

                    var account = await (
                        from user in dbContext.Users.AsNoTracking()
                        join membership in dbContext.UserRoles on user.Id equals membership.UserId
                        join role in dbContext.Roles on membership.RoleId equals role.Id
                        where user.NormalizedEmail == normalizedEmail &&
                            dbContext.UserRoles.Count(entry => entry.UserId == user.Id) == 1
                        select new { User = user, Role = role.Name })
                        .SingleOrDefaultAsync(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();

                    if (account is not null &&
                        string.Equals(account.Role, UserRoles.Admin, StringComparison.Ordinal) &&
                        account.User.PasswordHash is { Length: > 0 } passwordHash)
                    {
                        result = passwordHasher.VerifyHashedPassword(account.User, passwordHash, password);
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                Console.WriteLine(result);
                return result == PasswordVerificationResult.Failed ? 1 : 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Console.Error.WriteLine("Admin password verification was canceled.");
                return 130;
            }
            catch (Exception)
            {
                Console.Error.WriteLine("Admin password verification could not complete.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }

        private static async Task<int> ResetAdminPasswordAsync()
        {
            if (Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                Console.Error.WriteLine("Admin password reset requires an interactive terminal.");
                return 2;
            }

            using var cancellation = new CancellationTokenSource();
            var cancellationToken = cancellation.Token;
            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;

            try
            {
                var email = (await ReadProvisioningInputAsync(
                    "Admin email: ", 256, mask: false, cancellationToken: cancellationToken))?.Trim();

                if (string.IsNullOrEmpty(email) ||
                    !MailAddress.TryCreate(email, out var address) ||
                    !string.Equals(email, address.Address, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("Enter a valid email address.");
                    return 2;
                }

                var password = await ReadProvisioningInputAsync(
                    "New Admin password: ", IdentityAdminSeeder.MaxPasswordLength,
                    mask: true, cancellationToken: cancellationToken);

                if (password is null || password.Length < IdentityAdminSeeder.MinPasswordLength)
                {
                    Console.Error.WriteLine(
                        $"Enter a password of {IdentityAdminSeeder.MinPasswordLength} "
                        + $"to {IdentityAdminSeeder.MaxPasswordLength} characters.");
                    return 2;
                }

                var confirmation = await ReadProvisioningInputAsync(
                    "Confirm new Admin password: ", IdentityAdminSeeder.MaxPasswordLength,
                    mask: true, cancellationToken: cancellationToken);

                if (!string.Equals(password, confirmation, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("Password confirmation did not match.");
                    return 2;
                }

                cancellationToken.ThrowIfCancellationRequested();

                await using var app = BuildApplication([], seedRoles: true, resetAdminPassword: true);
                await using var scope = app.Services.CreateAsyncScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var sessions = scope.ServiceProvider.GetRequiredService<AuthSessionService>();
                var normalizedEmail = userManager.NormalizeEmail(email);
                var candidateId = await dbContext.Users.AsNoTracking()
                    .Where(candidate => candidate.NormalizedEmail == normalizedEmail)
                    .Select(candidate => (Guid?)candidate.Id)
                    .SingleOrDefaultAsync(cancellationToken);

                if (candidateId is null)
                {
                    Console.Error.WriteLine("Admin password reset failed. Verify account eligibility.");
                    return 1;
                }

                await using var transaction = await dbContext.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);

                var user = await sessions.LockAdminForPasswordResetAsync(candidateId.Value, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                if (user is null ||
                    !string.Equals(user.NormalizedEmail, normalizedEmail, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("Admin password reset failed. Verify account eligibility.");
                    return 1;
                }

                // Check the stored hash directly so the comparison cannot trigger a rehash.
                if (user.PasswordHash is { } currentHash &&
                    userManager.PasswordHasher.VerifyHashedPassword(user, currentHash, password)
                        != PasswordVerificationResult.Failed)
                {
                    Console.Error.WriteLine("Choose a password different from the current password.");
                    return 2;
                }

                cancellationToken.ThrowIfCancellationRequested();
                var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
                cancellationToken.ThrowIfCancellationRequested();
                var result = await userManager.ResetPasswordAsync(user, resetToken, password);
                cancellationToken.ThrowIfCancellationRequested();

                if (!result.Succeeded)
                {
                    Console.Error.WriteLine("Admin password reset failed. Verify the password requirements.");
                    return 1;
                }

                await sessions.RevokeAllUserSessionsAsync(
                    user.Id, AuthSessionService.PasswordResetReason, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);

                Console.WriteLine("Admin password reset completed successfully.");
                return 0;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Console.Error.WriteLine("Admin password reset was canceled.");
                return 130;
            }
            catch (Exception)
            {
                Console.Error.WriteLine("Admin password reset failed. Verify the target database and account eligibility.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }

        private static async Task<int> SeedAdminAsync(string[] args)
        {
            if (args.Length != 0 &&
                (args is not ["--environment", var environment] ||
                 string.IsNullOrWhiteSpace(environment) ||
                 environment.StartsWith("-", StringComparison.Ordinal)))
            {
                Console.Error.WriteLine("Usage: --seed-admin [--environment <name>]");
                return 2;
            }

            if (Console.IsInputRedirected || Console.IsOutputRedirected)
            {
                Console.Error.WriteLine("Admin provisioning requires an interactive terminal.");
                return 2;
            }

            using var cancellation = new CancellationTokenSource();

            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };

            Console.CancelKeyPress += cancelHandler;

            try
            {
                var email = await ReadProvisioningInputAsync(
                    "Admin email: ", 256, mask: false, cancellationToken: cancellation.Token);

                if (string.IsNullOrWhiteSpace(email))
                {
                    Console.Error.WriteLine("Enter an email address of at most 256 characters.");
                    return 2;
                }

                var password = await ReadProvisioningInputAsync(
                    "Admin password: ", IdentityAdminSeeder.MaxPasswordLength,
                    mask: true, cancellationToken: cancellation.Token);

                if (password is null || password.Length < IdentityAdminSeeder.MinPasswordLength)
                {
                    Console.Error.WriteLine(
                        $"Enter a password of {IdentityAdminSeeder.MinPasswordLength} "
                        + $"to {IdentityAdminSeeder.MaxPasswordLength} characters.");
                    return 2;
                }

                cancellation.Token.ThrowIfCancellationRequested();

                await using var app = BuildApplication(args, seedRoles: true);
                await using var scope = app.Services.CreateAsyncScope();
                var seeder = scope.ServiceProvider.GetRequiredService<IdentityAdminSeeder>();
                var created = await seeder.SeedAsync(email, password, cancellation.Token);

                Console.WriteLine(created
                    ? "Admin account provisioning completed successfully."
                    : "An active Admin-only account already exists. Its password was unchanged.");

                return 0;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Console.Error.WriteLine(
                    "Admin provisioning was canceled. Rerun the command to confirm the outcome.");
                return 130;
            }
            catch (ArgumentException exception) when (exception.ParamName == "email")
            {
                Console.Error.WriteLine("Enter a valid email address.");
                return 2;
            }
            catch (Exception)
            {
                Console.Error.WriteLine(
                    "Admin provisioning failed. Verify the target database, the Admin role, "
                    + "account eligibility, and the password requirements.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }

        private static async Task<string?> ReadProvisioningInputAsync(
            string prompt, int maxLength, bool mask, CancellationToken cancellationToken)
        {
            var buffer = new char[maxLength];
            var length = 0;
            var exceededLimit = false;
            Console.Write(prompt);

            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!Console.KeyAvailable)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                        continue;
                    }

                    var key = Console.ReadKey(intercept: true);

                    if (key.Key == ConsoleKey.Enter)
                    {
                        return exceededLimit ? null : new string(buffer, 0, length);
                    }

                    if (exceededLimit)
                    {
                        continue;
                    }

                    if (key.Key == ConsoleKey.Backspace)
                    {
                        if (length > 0)
                        {
                            buffer[--length] = '\0';
                            Console.Write("\b \b");
                        }

                        continue;
                    }

                    if (char.IsControl(key.KeyChar))
                    {
                        continue;
                    }

                    if (length == buffer.Length)
                    {
                        exceededLimit = true;
                        continue;
                    }

                    buffer[length++] = key.KeyChar;
                    Console.Write(mask ? '*' : key.KeyChar);
                }
            }
            finally
            {
                Array.Clear(buffer, 0, buffer.Length);
                Console.WriteLine();
            }
        }

        private static async Task<int> SeedRolesAsync(string[] args)
        {
            using var cancellation = new CancellationTokenSource();

            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };

            Console.CancelKeyPress += cancelHandler;

            try
            {
                cancellation.Token.ThrowIfCancellationRequested();

                await using (var app = BuildApplication(args, seedRoles: true))
                {
                    cancellation.Token.ThrowIfCancellationRequested();

                    await using var scope = app.Services.CreateAsyncScope();
                    var seeder = scope.ServiceProvider.GetRequiredService<IdentityRoleSeeder>();

                    await seeder.SeedAsync(cancellation.Token);
                }

                cancellation.Token.ThrowIfCancellationRequested();
                Console.WriteLine("Identity role provisioning completed successfully.");
                return 0;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Console.Error.WriteLine(
                    "Identity role provisioning was canceled. Previously committed roles may remain.");
                return 130;
            }
            catch (Exception)
            {
                Console.Error.WriteLine(
                    "Identity role provisioning failed. Verify the target environment, "
                    + "Identity schema, and existing role names.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }

        private static async Task<int> SeedDevelopmentDemoAsync()
        {
            using var cancellation = new CancellationTokenSource();

            ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellation.Cancel();
            };

            Console.CancelKeyPress += cancelHandler;

            try
            {
                await using var app = BuildDevelopmentDemoApplication([]);
                await using var scope = app.Services.CreateAsyncScope();
                var seeder = scope.ServiceProvider.GetRequiredService<DevelopmentDemoSeeder>();
                var summary = await seeder.SeedAsync(cancellation.Token);

                Console.WriteLine(
                    $"Development demo data ensured: accounts={summary.Accounts}, buyers={summary.Buyers}, " +
                    $"suppliers={summary.Suppliers}, categories={summary.Categories}, products={summary.Products}, " +
                    $"images={summary.ProductImages}, biddingRequests={summary.BiddingRequests}, " +
                    $"offers={summary.SupplierOffers}, orders={summary.Orders}, payments={summary.Payments}, reviews={summary.Reviews}, " +
                    $"notifications={summary.Notifications}.");
                return 0;
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                Console.Error.WriteLine("Development demo seeding was canceled. Rerun to reconcile missing demo rows.");
                return 130;
            }
            catch (Exception)
            {
                Console.Error.WriteLine(
                    "Development demo seeding failed. No unrelated data was overwritten; verify the Development database and demo-key collisions.");
                return 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }
    }
}
