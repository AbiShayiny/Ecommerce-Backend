using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Product;
using Ecommerce_Backend.Domain.Enums.Product;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

// Test-only loopback bridge. It permits the real frontend typed clients to call only
// the authenticated reverse-bidding and receipt routes on the isolated TestServer.
public sealed class BiddingCrossLayerAcceptanceTests
{
    [Fact]
    public async Task FrontendUsesAuthenticatedMutationClientsAndRecoversBackendReceipts()
    {
        var fixture = new SupplierIntegrationFixture();
        WebApplication? bridge = null;
        string? bundle = null;
        try
        {
            await fixture.InitializeAsync();
            var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
            var otherBuyer = await fixture.CreateUserAsync(UserRoles.Buyer);
            var supplier = await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved,
                categoryIds: [fixture.RegistrationCategoryId]);
            var otherSupplier = await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved,
                categoryIds: [fixture.RegistrationCategoryId]);
            var buyerToken = fixture.IssueToken(buyer.UserId, UserRoles.Buyer);
            var otherBuyerToken = fixture.IssueToken(otherBuyer.UserId, UserRoles.Buyer);
            var supplierToken = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
            var otherSupplierToken = fixture.IssueToken(otherSupplier.UserId, UserRoles.Supplier);
            var productId = await CreateProductAsync(fixture, supplier.SupplierId);

            var scenarios = new Dictionary<string, object?>
            {
                ["publish"] = await LifecycleScenario(fixture, buyerToken, "publish"),
                ["cancel"] = await LifecycleScenario(fixture, buyerToken, "cancel", open: true, reason: "Synthetic cancellation"),
                ["extend"] = await LifecycleScenario(fixture, buyerToken, "extend", open: true, reason: "Synthetic extension", extensionMinutes: 15),
                ["offer-submit"] = await OfferScenario(fixture, buyerToken, supplierToken, productId, "submit"),
                ["offer-revise"] = await OfferScenario(fixture, buyerToken, supplierToken, productId, "revise"),
                ["offer-withdraw"] = await OfferScenario(fixture, buyerToken, supplierToken, productId, "withdraw"),
                ["award"] = await AwardScenario(fixture, buyerToken, supplierToken, productId)
            };

            var frontend = FrontendAcceptancePaths.Root();
            bundle = Path.Combine(Path.GetTempPath(), $"bidlify-browser-{Guid.NewGuid():N}.js");
            var bundler = new ProcessStartInfo("node") { WorkingDirectory = frontend, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[] { FrontendAcceptancePaths.Module(frontend, Path.Combine("esbuild", "bin", "esbuild")),
                "acceptance/bidding-browser.ts", "--bundle", "--platform=browser", "--format=iife", $"--outfile={bundle}" })
                bundler.ArgumentList.Add(argument);
            using (var build = Process.Start(bundler) ?? throw new InvalidOperationException("Browser bundler did not start"))
            {
                var buildOutput = build.StandardOutput.ReadToEndAsync();
                var buildError = build.StandardError.ReadToEndAsync();
                await build.WaitForExitAsync();
                Assert.True(build.ExitCode == 0, (await buildOutput) + (await buildError));
            }

            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "IntegrationTesting" });
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
            bridge = builder.Build();
            bridge.Run(async context =>
            {
                var path = context.Request.Path;
                var allowed = path.StartsWithSegments("/api/buyer/bidding") ||
                    path.StartsWithSegments("/api/supplier/bidding") ||
                    path.StartsWithSegments("/api/bidding/operations");
                if (context.Request.Method == "GET" && path == "/acceptance")
                {
                    context.Response.ContentType = "text/html";
                    await context.Response.WriteAsync("<script src='/acceptance.js'></script>");
                    return;
                }
                if (context.Request.Method == "GET" && path == "/acceptance.js")
                {
                    context.Response.ContentType = "text/javascript";
                    await context.Response.SendFileAsync(bundle);
                    return;
                }
                if (!allowed)
                {
                    context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                    return;
                }

                using var upstream = new HttpRequestMessage(new HttpMethod(context.Request.Method),
                    context.Request.Path + context.Request.QueryString);
                foreach (var header in context.Request.Headers)
                {
                    if (!header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
                        !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) &&
                        !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        upstream.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
                }
                if (context.Request.ContentLength is > 0)
                {
                    var body = new MemoryStream();
                    await context.Request.Body.CopyToAsync(body, context.RequestAborted);
                    body.Position = 0;
                    upstream.Content = new StreamContent(body);
                    if (!string.IsNullOrWhiteSpace(context.Request.ContentType))
                        upstream.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(context.Request.ContentType);
                }
                using var response = await fixture.Client.SendAsync(upstream, context.RequestAborted);
                context.Response.StatusCode = (int)response.StatusCode;
                if (response.Content.Headers.ContentType is { } contentType)
                    context.Response.ContentType = contentType.ToString();
                await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
            });
            await bridge.StartAsync();

            var start = new ProcessStartInfo("node") { WorkingDirectory = frontend, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in new[] { FrontendAcceptancePaths.Module(frontend, Path.Combine("@angular", "cli", "bin", "ng.js")),
                "test", "--watch=false", "--include=src/app/core/api/bidding-cross-layer.acceptance.spec.ts" })
                start.ArgumentList.Add(argument);
            start.Environment["BIDLIFY_CROSS_LAYER"] = JsonSerializer.Serialize(new
            {
                url = $"http://127.0.0.1:{port}", buyer = buyer.UserId, buyerToken, otherBuyerToken,
                supplier = supplier.UserId, supplierToken, otherSupplierToken, scenarios
            });
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Frontend test runner did not start.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch { process.Kill(true); throw; }
            var output = await stdout;
            var error = await stderr;
            Console.WriteLine(output);
            Assert.True(process.ExitCode == 0, $"Cross-layer frontend acceptance failed: {error}\n{output}");
            Assert.Matches(@"Tests\s+8 passed \(8\)", output);

            var browser = new ProcessStartInfo("node") { WorkingDirectory = frontend, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            browser.ArgumentList.Add(Path.Combine(frontend, "acceptance", "bidding-browser.cjs"));
            browser.Environment["BIDLIFY_CROSS_LAYER"] = start.Environment["BIDLIFY_CROSS_LAYER"];
            using var browserProcess = Process.Start(browser) ?? throw new InvalidOperationException("Browser runner did not start");
            var browserOutput = browserProcess.StandardOutput.ReadToEndAsync();
            var browserError = browserProcess.StandardError.ReadToEndAsync();
            using var browserTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await browserProcess.WaitForExitAsync(browserTimeout.Token); }
            catch { browserProcess.Kill(true); throw; }
            var report = await browserOutput;
            var browserFailure = await browserError;
            Console.WriteLine(report);
            Assert.True(browserProcess.ExitCode == 0, $"Browser acceptance failed: {browserFailure}\n{report}");
            Assert.Contains("no automatic dispatch: passed", report);
        }
        finally
        {
            try
            {
                if (bridge is not null) { await bridge.StopAsync(); await bridge.DisposeAsync(); }
                if (bundle is not null && File.Exists(bundle)) File.Delete(bundle);
            }
            finally { await fixture.DisposeAsync(); }
        }
    }

    private static async Task<Dictionary<string, object?>> LifecycleScenario(SupplierIntegrationFixture fixture, string buyerToken,
        string action, bool open = false, string? reason = null, int extensionMinutes = 0)
    {
        var request = await CreateRequestAsync(fixture, buyerToken);
        if (open) request = await PublishAsync(fixture, buyerToken, request);
        return new Dictionary<string, object?>
        {
            ["requestId"] = String(request, "id"), ["rowVersion"] = String(request, "rowVersion"),
            ["itemId"] = String(request.GetProperty("items")[0], "id"), ["operationId"] = Guid.NewGuid(),
            ["reason"] = reason, ["extensionMinutes"] = extensionMinutes == 0 ? null : extensionMinutes
        };
    }

    private static async Task<Dictionary<string, object?>> OfferScenario(SupplierIntegrationFixture fixture, string buyerToken,
        string supplierToken, int productId, string action)
    {
        var request = await PublishAsync(fixture, buyerToken, await CreateRequestAsync(fixture, buyerToken));
        var itemId = String(request.GetProperty("items")[0], "id");
        JsonElement bid = default;
        if (action != "submit")
            bid = await SubmitBidAsync(fixture, supplierToken, String(request, "id"), itemId, productId);
        var rowVersion = action == "submit" ? String(request, "rowVersion") : String(bid, "rowVersion");
        return new Dictionary<string, object?>
        {
            ["requestId"] = String(request, "id"), ["rowVersion"] = rowVersion, ["itemId"] = itemId,
            ["operationId"] = Guid.NewGuid(), ["bidId"] = action == "submit" ? null : String(bid, "id"),
            ["bidItemId"] = action == "submit" ? null : String(bid.GetProperty("items")[0], "id"),
            ["items"] = new[] { new { biddingRequestItemId = itemId, productId, quantity = 1, unitPrice = 1.25m,
                warrantyMonths = 12, deliveryDays = 3, specifications = (string?)null, terms = (string?)null } },
            ["reason"] = action == "withdraw" ? "Synthetic withdrawal" : null
        };
    }

    private static async Task<Dictionary<string, object?>> AwardScenario(SupplierIntegrationFixture fixture, string buyerToken,
        string supplierToken, int productId)
    {
        var request = await PublishAsync(fixture, buyerToken, await CreateRequestAsync(fixture, buyerToken));
        var itemId = String(request.GetProperty("items")[0], "id");
        var bid = await SubmitBidAsync(fixture, supplierToken, String(request, "id"), itemId, productId);
        await CloseRequestAsync(fixture, long.Parse(String(request, "id"), System.Globalization.CultureInfo.InvariantCulture));
        request = await GetRequestAsync(fixture, buyerToken, String(request, "id"));
        var bidItemId = String(bid.GetProperty("items")[0], "id");
        var selection = new[] { new { requestItemId = itemId, bidId = String(bid, "id"), bidItemId } };
        var prepared = new
        {
            requestId = String(request, "id"), requestRowVersion = String(request, "rowVersion"), paymentMethod = 1,
            allocations = new[] { new { biddingRequestItemId = itemId, supplierBidId = String(bid, "id"),
                supplierBidItemId = bidItemId, latestRevisionNumber = bid.GetProperty("revisionNumber").GetInt32(),
                quotationRowVersion = String(bid, "rowVersion") } }
        };
        return new Dictionary<string, object?>
        {
            ["requestId"] = String(request, "id"), ["rowVersion"] = String(request, "rowVersion"), ["itemId"] = itemId,
            ["operationId"] = Guid.NewGuid(), ["selection"] = selection, ["paymentMethod"] = 1, ["prepared"] = prepared
        };
    }

    private static async Task<JsonElement> CreateRequestAsync(SupplierIntegrationFixture fixture, string buyerToken) =>
        await ReadJsonAsync(fixture, HttpStatusCode.Created, HttpMethod.Post, "/api/buyer/bidding/requests/v2", buyerToken,
            new { title = "Synthetic reverse bidding", deliveryLocation = "Synthetic location", targetBudget = 100m,
                items = new[] { new { categoryId = fixture.RegistrationCategoryId, productName = "Synthetic keyboard",
                    quantity = 1, specifications = "Synthetic specification", targetBudget = 100m } } });

    private static async Task<JsonElement> PublishAsync(SupplierIntegrationFixture fixture, string buyerToken, JsonElement request) =>
        await ReadJsonAsync(fixture, HttpStatusCode.OK, HttpMethod.Post,
            $"/api/buyer/bidding/requests/v2/{String(request, "id")}/publish", buyerToken,
            new { operationId = Guid.NewGuid(), rowVersion = Convert.FromBase64String(String(request, "rowVersion")) });

    private static async Task<JsonElement> GetRequestAsync(SupplierIntegrationFixture fixture, string buyerToken, string id) =>
        await ReadJsonAsync(fixture, HttpStatusCode.OK, HttpMethod.Get, $"/api/buyer/bidding/requests/v2/{id}", buyerToken);

    private static async Task<JsonElement> SubmitBidAsync(SupplierIntegrationFixture fixture, string supplierToken, string requestId,
        string itemId, int productId) => await ReadJsonAsync(fixture, HttpStatusCode.Created, HttpMethod.Post,
        $"/api/supplier/bidding/requests/v2/{requestId}/bids", supplierToken,
        new { operationId = Guid.NewGuid(), items = new[] { new { biddingRequestItemId = itemId, productId, quantity = 1,
            unitPrice = 1.25m, warrantyMonths = 12, deliveryDays = 3, specifications = (string?)null, terms = (string?)null } },
            terms = (string?)null, revisionReason = (string?)null });

    private static async Task CloseRequestAsync(SupplierIntegrationFixture fixture, long id)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE dbo.BiddingRequests SET PublishedAtUtc = DATEADD(minute,-5,SYSUTCDATETIME()),
                StartAtUtc = DATEADD(minute,-5,SYSUTCDATETIME()), EndAtUtc = DATEADD(minute,-1,SYSUTCDATETIME())
            WHERE Id = {id}
            """);
    }

    private static async Task<int> CreateProductAsync(SupplierIntegrationFixture fixture, int supplierId)
    {
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = new Product { SupplierId = supplierId, CategoryId = fixture.RegistrationCategoryId,
            Name = "Synthetic bidding product", Price = 100m, Description = "Synthetic inventory", StockQuantity = 10,
            CreatedAt = DateTime.UtcNow };
        db.Set<Product>().Add(product);
        db.Entry(product).Property(nameof(Product.Status)).CurrentValue = ProductStatus.Published;
        await db.SaveChangesAsync();
        return product.Id;
    }

    private static string String(JsonElement value, string property) => value.GetProperty(property).GetString()!;

    private static async Task<JsonElement> ReadJsonAsync(SupplierIntegrationFixture fixture, HttpStatusCode expected,
        HttpMethod method, string path, string? token, object? body = null)
    {
        using var response = await SendAsync(fixture, method, path, token, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {path}: expected {expected}, got {response.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> SendAsync(SupplierIntegrationFixture fixture, HttpMethod method,
        string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
