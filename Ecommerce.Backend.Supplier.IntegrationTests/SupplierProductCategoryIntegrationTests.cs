using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierProductCategoryIntegrationTests(SupplierIntegrationFixture fixture) : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task CreateEditAndPublishRequireCurrentAssignedCategory()
    {
        var supplier=await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token=fixture.IssueToken(supplier.UserId,UserRoles.Supplier);
        var category=fixture.RegistrationCategoryId;
        var create=new {name="Synthetic device",description="Synthetic description",categoryId=category,price=100m,stockQuantity=3,warrantyDurationMonths=1};
        using(var unassigned=await SendAsync(HttpMethod.Post,"/api/supplier/products",token,create)) Assert.Equal(HttpStatusCode.BadRequest,unassigned.StatusCode);
        await using(var scope=fixture.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Set<SupplierCategory>().Add(new SupplierCategory {SupplierId=supplier.SupplierId,CategoryId=category});
            await db.SaveChangesAsync();
        }
        using var created=await SendAsync(HttpMethod.Post,"/api/supplier/products",token,create);
        Assert.Equal(HttpStatusCode.Created,created.StatusCode);
        using var json=JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var productId=json.RootElement.GetProperty("id").GetInt32();
        await using(var scope=fixture.Services.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.ProductImage (ProductId,StorageKey,IsPrimary,DisplayOrder,ModerationStatus,RejectionReason) VALUES ({productId},{"synthetic-test-key"},{true},{0},{2},{(string?)null})");
            await db.Set<SupplierCategory>().Where(x=>x.SupplierId==supplier.SupplierId && x.CategoryId==category).ExecuteDeleteAsync();
        }
        var update=new {name="Synthetic device",description="Synthetic description",categoryId=category,price=100m,stockQuantity=3,expectedStockQuantity=3,warrantyDurationMonths=1};
        using(var edited=await SendAsync(HttpMethod.Put,$"/api/supplier/products/{productId}",token,update)) Assert.Equal(HttpStatusCode.BadRequest,edited.StatusCode);
        using(var published=await SendAsync(HttpMethod.Put,$"/api/supplier/products/{productId}/publish",token,null)) Assert.Equal(HttpStatusCode.Conflict,published.StatusCode);
    }
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method,string path,string token,object? body)
    {
        using var request=new HttpRequestMessage(method,path);
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        if(body is not null) request.Content=JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
