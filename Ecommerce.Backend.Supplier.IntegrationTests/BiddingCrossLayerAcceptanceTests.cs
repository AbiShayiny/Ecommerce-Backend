using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Application.DTOs.Bidding;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Domain.Enums.Payment;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

// Explicitly selected; the bridge permits only authenticated receipt GETs.
public sealed class BiddingCrossLayerAcceptanceTests
{
    [Fact]
    public async Task FrontendCoordinatorsRecoverBackendGeneratedReceipts()
    {
        var fixture = new SupplierIntegrationFixture(); WebApplication? bridge = null; string? bundle = null;
        try
        {
            await fixture.InitializeAsync();
            var buyer = await fixture.CreateUserAsync(UserRoles.Buyer);
            var otherBuyer = await fixture.CreateUserAsync(UserRoles.Buyer);
            var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
            var otherSupplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
            var row = new byte[] { 1,2,3,4,5,6,7,8 }; const long id = long.MaxValue; const long bidId = long.MaxValue - 1;
            var now = DateTimeOffset.UtcNow;
            var items = new List<SupplierBidItemInput> { new() { BiddingRequestItemId=id, ProductId=8, Quantity=1, UnitPrice=0.0000001m, WarrantyMonths=12, DeliveryDays=3 } };
            var operations = new Dictionary<string,Guid>();
            await using (var scope = fixture.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                foreach (var action in new[] { "publish", "cancel", "extend", "award", "offer-submit", "offer-revise", "offer-withdraw" })
                {
                    var operation = Guid.NewGuid(); operations.Add(action,operation);
                    object payload = action switch {
                        "publish" => new { action="publish", id, rowVersion=row },
                        "cancel" => new { action="cancel", id, rowVersion=row, reason="Synthetic é" },
                        "extend" => new { action="extend", id, RowVersion=row, ExtensionMinutes=15, reason="Synthetic é" },
                        "offer-submit" => new { action="offer-submit", requestId=id, Items=items, Terms=(string?)null },
                        "offer-revise" => new { action="offer-revise", id=bidId, RowVersion=row, Items=items, Terms=(string?)null, RevisionReason="Updated" },
                        "offer-withdraw" => new { action="offer-withdraw", id=bidId, RowVersion=row, reason="Synthetic é" },
                        _ => new ConfirmBiddingAward { OperationId=operation, RequestRowVersion=row, PaymentMethod=(PaymentMethod)1,
                            Allocations=[new() { BiddingRequestItemId=id, SupplierBidId=bidId, SupplierBidItemId=id, LatestRevisionNumber=2, QuotationRowVersion=row }] }
                    };
                    var request = new BiddingRequestResponse(id,null,"Synthetic","Synthetic",null,BiddingRequestStatus.Open,null,null,null,null,null,now,now,null,null,row,[]);
                    var extension = new BiddingExtensionResponse(id,BiddingRequestStatus.Open,1,15,now,now.AddMinutes(15),null,1,1,"Synthetic",now,row);
                    var bid = new SupplierBidResponse(bidId,id,"Synthetic",null,BiddingRequestStatus.Open,
                        action=="offer-withdraw"?SupplierBidStatus.Withdrawn:SupplierBidStatus.Active,10,null,now,now,null,null,1,row,[]);
                    var supplierAction = action.StartsWith("offer-",StringComparison.Ordinal);
                    var response = supplierAction ? JsonSerializer.Serialize(bid,new JsonSerializerOptions(JsonSerializerDefaults.Web)) :
                        action=="extend" ? JsonSerializer.Serialize(extension) : JsonSerializer.Serialize(request);
                    db.BiddingOperationReceipts.Add(new BiddingOperationReceipt { OperationId=operation, BuyerUserId=supplierAction?Guid.Empty:buyer.UserId,
                        SupplierUserId=supplierAction?supplier.UserId:null, BiddingRequestId=id, Action=action,
                        RequestHash=SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)), AwardId=action=="award"?Guid.NewGuid():null,
                        ResponseJson=response, CompletedAtUtc=now });
                }
                await db.SaveChangesAsync();
            }
            var frontend=FrontendAcceptancePaths.Root();
            bundle=Path.Combine(Path.GetTempPath(),$"bidlify-browser-{Guid.NewGuid():N}.js");
            var bundler=new ProcessStartInfo("node") { WorkingDirectory=frontend,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true };
            foreach(var argument in new[]{FrontendAcceptancePaths.Module(frontend,Path.Combine("esbuild","bin","esbuild")),"acceptance/bidding-browser.ts","--bundle","--platform=browser","--format=iife",$"--outfile={bundle}"})bundler.ArgumentList.Add(argument);
            using(var build=Process.Start(bundler) ?? throw new InvalidOperationException("Browser bundler did not start")) { var outTask=build.StandardOutput.ReadToEndAsync(); var errTask=build.StandardError.ReadToEndAsync(); await build.WaitForExitAsync(); Assert.True(build.ExitCode==0,(await outTask)+(await errTask)); }
            var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); var port=((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            var builder=WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName="IntegrationTesting" });
            builder.WebHost.ConfigureKestrel(options=>options.Listen(IPAddress.Loopback,port)); bridge=builder.Build();
            bridge.Run(async context=> {
                if(context.Request.Method=="GET" && context.Request.Path=="/acceptance") { context.Response.ContentType="text/html"; await context.Response.WriteAsync("<script src='/acceptance.js'></script>"); return; }
                if(context.Request.Method=="GET" && context.Request.Path=="/acceptance.js") { context.Response.ContentType="text/javascript"; await context.Response.SendFileAsync(bundle); return; }
                if(context.Request.Method!="GET" || !context.Request.Path.StartsWithSegments("/api/bidding/operations")) { context.Response.StatusCode=405; return; }
                using var upstream=new HttpRequestMessage(HttpMethod.Get,context.Request.Path+context.Request.QueryString);
                foreach(var header in context.Request.Headers) if(!header.Key.Equals("Host",StringComparison.OrdinalIgnoreCase)) upstream.Headers.TryAddWithoutValidation(header.Key,header.Value.ToArray());
                using var response=await fixture.Client.SendAsync(upstream,context.RequestAborted);
                context.Response.StatusCode=(int)response.StatusCode; context.Response.ContentType=response.Content.Headers.ContentType?.ToString();
                await response.Content.CopyToAsync(context.Response.Body,context.RequestAborted);
            });
            await bridge.StartAsync();
            var start=new ProcessStartInfo("node") { WorkingDirectory=frontend,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true };
            foreach(var argument in new[]{FrontendAcceptancePaths.Module(frontend,Path.Combine("@angular","cli","bin","ng.js")),"test","--watch=false","--include=src/app/core/api/bidding-cross-layer.acceptance.spec.ts"})start.ArgumentList.Add(argument);
            start.Environment["BIDLIFY_CROSS_LAYER"]=JsonSerializer.Serialize(new { url=$"http://127.0.0.1:{port}", operations,
                buyer=buyer.UserId, buyerToken=fixture.IssueToken(buyer.UserId,UserRoles.Buyer), otherBuyerToken=fixture.IssueToken(otherBuyer.UserId,UserRoles.Buyer),
                supplier=supplier.UserId, supplierToken=fixture.IssueToken(supplier.UserId,UserRoles.Supplier), otherSupplierToken=fixture.IssueToken(otherSupplier.UserId,UserRoles.Supplier) });
            using var process=Process.Start(start) ?? throw new InvalidOperationException("Frontend test runner did not start.");
            var stdout=process.StandardOutput.ReadToEndAsync(); var stderr=process.StandardError.ReadToEndAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await process.WaitForExitAsync(timeout.Token); } catch { process.Kill(true); throw; }
            var output=await stdout; var error=await stderr; Console.WriteLine(output);
            Assert.True(process.ExitCode==0,$"Cross-layer frontend acceptance failed: {error}\n{output}");
            Assert.Matches(@"Tests\s+8 passed \(8\)",output);
            var browser=new ProcessStartInfo("node") { WorkingDirectory=frontend,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true };
            browser.ArgumentList.Add(Path.Combine(frontend,"acceptance","bidding-browser.cjs"));
            browser.Environment["BIDLIFY_CROSS_LAYER"]=start.Environment["BIDLIFY_CROSS_LAYER"];
            using var browserProcess=Process.Start(browser) ?? throw new InvalidOperationException("Browser runner did not start");
            var browserOut=browserProcess.StandardOutput.ReadToEndAsync(); var browserErr=browserProcess.StandardError.ReadToEndAsync();
            using var browserTimeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await browserProcess.WaitForExitAsync(browserTimeout.Token); } catch { browserProcess.Kill(true); throw; }
            var report=await browserOut; var browserError=await browserErr; Console.WriteLine(report);
            Assert.True(browserProcess.ExitCode==0,$"Browser acceptance failed: {browserError}\n{report}");
            Assert.Contains("no automatic dispatch: passed",report);
        }
        finally { try { if(bridge is not null){await bridge.StopAsync();await bridge.DisposeAsync();} if(bundle is not null && File.Exists(bundle))File.Delete(bundle); } finally { await fixture.DisposeAsync(); } }
    }
}
