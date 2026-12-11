using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Ecommerce_Backend.Infrastructure.Data;
using Ecommerce_Backend.Domain.Entities.Chatbot;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class ProviderCrossLayerAcceptanceTests
{
    [Fact]
    public async Task SyntheticAuthenticationTransportReachesIsolatedBackend()
    {
        var fixture=new SupplierIntegrationFixture(); WebApplication? bridge=null;
        try
        {
            fixture.EnableSyntheticDurablePaymentRecovery = true;
            await fixture.InitializeAsync();
            var buyer=await fixture.CreateUserAsync(UserRoles.Buyer);
            var priorToken=fixture.IssueToken(buyer.UserId,UserRoles.Buyer);
            var other=await fixture.CreateUserAsync(UserRoles.Buyer);
            var otherToken=fixture.IssueToken(other.UserId,UserRoles.Buyer);
            var supplier=await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved);
            var otherSupplier=await fixture.CreateSupplierAsync(Ecommerce_Backend.Domain.Enums.Supplier.SupplierApprovalStatus.Approved);
            var supplierToken=fixture.IssueToken(supplier.UserId,UserRoles.Supplier);
            var otherSupplierToken=fixture.IssueToken(otherSupplier.UserId,UserRoles.Supplier);
            var paymentOrder=Guid.NewGuid();var collectionOrder=Guid.NewGuid();
            var conversation=Guid.NewGuid();
            await using (var scope=fixture.Services.CreateAsyncScope()) {
                var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var buyerId=await db.Buyers.Where(x=>x.ApplicationUserId==buyer.UserId).Select(x=>x.Id).SingleAsync();
                db.AssistantConversations.Add(AssistantConversation.Create(conversation,buyerId,DateTime.UtcNow)); await db.SaveChangesAsync();
                var now=DateTime.UtcNow;
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT dbo.Orders (Id,BuyerUserId,SupplierId,Total,Currency,PaymentMethod,PaymentState,IsPickupEnrolled,PickupCollectionAddress,PickupCollectionDistrict,CreatedAtUtc)
                    VALUES ({paymentOrder},{buyer.UserId},{supplier.SupplierId},10,'LKR',1,1,1,'Synthetic address','Synthetic district',{now});
                    INSERT dbo.Payments (OrderId,Method,AmountDue,Status) VALUES ({paymentOrder},1,10,2);
                    INSERT dbo.Orders (Id,BuyerUserId,SupplierId,Total,Currency,PaymentMethod,PaymentState,IsPickupEnrolled,PickupCollectionAddress,PickupCollectionDistrict,CreatedAtUtc,ReadyAtUtc)
                    VALUES ({collectionOrder},{buyer.UserId},{supplier.SupplierId},10,'LKR',2,2,1,'Synthetic address','Synthetic district',{now},{now});
                    INSERT dbo.Payments (OrderId,Method,AmountDue,Status,ConfirmedAtUtc) VALUES ({collectionOrder},2,10,3,{now});
                    """);
            }
            var cookies=new ConcurrentDictionary<string,string>();
            var bridgeKey=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); var port=((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop();
            var builder=WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName="IntegrationTesting" });
            builder.WebHost.ConfigureKestrel(o=>o.Listen(IPAddress.Loopback,port));bridge=builder.Build();
            bridge.Run(async context=>{
                if(context.Request.Headers["X-Synthetic-Bridge"]!=bridgeKey){context.Response.StatusCode=403;return;}
                if(context.Request.Method=="GET" && context.Request.Path=="/fixture/reset-token") {
                    var message=fixture.PasswordResetEmailSender.Messages.Single(x=>x.ToAddress==buyer.Email);
                    var uri=new Uri(message.TextBody.Split("\n\n",StringSplitOptions.None).Last());
                    var token=QueryHelpers.ParseQuery(uri.Query)["token"].ToString();
                    context.Response.Headers.CacheControl="no-store";
                    await context.Response.WriteAsJsonAsync(new { token });return;
                }
                var path=context.Request.Path.Value ?? "";
                var ownedOrderRead = context.Request.Method=="GET" && (path==$"/api/assistant/conversations/{conversation:D}" ||
                    path==$"/api/orders/{paymentOrder:D}" || path==$"/api/supplier/orders/{paymentOrder:D}" || path==$"/api/supplier/orders/{collectionOrder:D}");
                var durablePaymentRoute =
                    path.StartsWith($"/__synthetic/api/orders/{paymentOrder:D}/payment/durable-reference-operations", StringComparison.Ordinal) ||
                    path.StartsWith($"/__synthetic/api/supplier/orders/{paymentOrder:D}/payment/durable-acknowledgement-operations", StringComparison.Ordinal) ||
                    path.StartsWith($"/__synthetic/api/supplier/orders/{collectionOrder:D}/pickup/durable-collection-operations", StringComparison.Ordinal);
                var durableAssistantRoute =
                    path.StartsWith($"/__synthetic/api/assistant/conversations/{conversation:D}/durable-operations", StringComparison.Ordinal);
                if (ownedOrderRead || (durablePaymentRoute || durableAssistantRoute) && context.Request.Method is "GET" or "PUT")
                {
                    using var upstreamRequest = new HttpRequestMessage(new HttpMethod(context.Request.Method), context.Request.Path+context.Request.QueryString);
                    foreach (var header in context.Request.Headers)
                        if (!header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
                            !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) &&
                            !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
                            !header.Key.Equals("X-Synthetic-Bridge", StringComparison.OrdinalIgnoreCase))
                            upstreamRequest.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
                    if (context.Request.Method is not ("GET" or "HEAD"))
                    {
                        upstreamRequest.Content = new StreamContent(context.Request.Body);
                        if (!string.IsNullOrWhiteSpace(context.Request.ContentType))
                            upstreamRequest.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(context.Request.ContentType);
                    }
                    using var result=await fixture.Client.SendAsync(upstreamRequest,context.RequestAborted);
                    context.Response.StatusCode=(int)result.StatusCode;context.Response.ContentType=result.Content.Headers.ContentType?.ToString();
                    await result.Content.CopyToAsync(context.Response.Body,context.RequestAborted);return;
                }
                var allowed=context.Request.Method=="POST" && path is "/api/auth/password-reset" or "/api/auth/password-reset/confirm" or "/api/auth/google/challenge" or "/api/auth/google/sign-in";
                if(!allowed){context.Response.StatusCode=405;return;}
                using var request=new HttpRequestMessage(HttpMethod.Post,context.Request.Path+context.Request.QueryString) { Content=new StreamContent(context.Request.Body) };
                request.Content.Headers.TryAddWithoutValidation("Content-Type",context.Request.ContentType);
                request.Headers.Add("Origin",fixture.FrontendOrigin);
                if(context.Request.Headers.TryGetValue("X-CSRF-Protection",out var csrf))request.Headers.TryAddWithoutValidation("X-CSRF-Protection",csrf.ToArray());
                var browser=context.Request.Headers["X-Synthetic-Browser"].ToString();
                if(cookies.TryGetValue(browser,out var cookie))request.Headers.TryAddWithoutValidation("Cookie",cookie);
                using var response=await fixture.Client.SendAsync(request,context.RequestAborted);
                if(path.EndsWith("/challenge") && response.Headers.TryGetValues("Set-Cookie",out var values))cookies[browser]=values.Single().Split(';',2)[0];
                context.Response.StatusCode=(int)response.StatusCode;context.Response.ContentType=response.Content.Headers.ContentType?.ToString();
                await response.Content.CopyToAsync(context.Response.Body,context.RequestAborted);
            });
            await bridge.StartAsync();
            var frontend=FrontendAcceptancePaths.Root();
            var start=new ProcessStartInfo("node") { WorkingDirectory=frontend,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true };
            foreach(var argument in new[]{FrontendAcceptancePaths.Module(frontend,Path.Combine("@angular","cli","bin","ng.js")),"test","--watch=false","--include=src/app/core/api/provider-cross-layer.acceptance.spec.ts"})start.ArgumentList.Add(argument);
            start.Environment["BIDLIFY_PROVIDER_ACCEPTANCE"]=JsonSerializer.Serialize(new { url=$"http://127.0.0.1:{port}", email=buyer.Email, bridgeKey,
                buyer=buyer.UserId, other=other.UserId, priorToken, otherToken, conversation, supplier=supplier.UserId, supplierToken, otherSupplierToken, paymentOrder, collectionOrder });
            using var process=Process.Start(start)??throw new InvalidOperationException("Frontend acceptance runner did not start");
            var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            try { await process.WaitForExitAsync(timeout.Token); } catch { process.Kill(true); throw; }
            var output=await stdout;var error=await stderr;
            Assert.True(process.ExitCode==0,$"Frontend provider acceptance failed: {error}\n{output}");
            Assert.Matches(@"Tests\s+6 passed \(6\)",output);
            using var profile=new HttpRequestMessage(HttpMethod.Get,"/api/buyer/profile");
            profile.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",priorToken);
            using var after=await fixture.Client.SendAsync(profile);Assert.Equal(HttpStatusCode.Unauthorized,after.StatusCode);
        }
        finally {if(bridge is not null){await bridge.StopAsync();await bridge.DisposeAsync();}await fixture.DisposeAsync();}
    }
}
