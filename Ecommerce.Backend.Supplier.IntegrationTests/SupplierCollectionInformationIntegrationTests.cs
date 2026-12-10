using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;
using Ecommerce_Backend.Domain.Constants;
using Ecommerce_Backend.Domain.Enums.Supplier;
using Xunit;

namespace Ecommerce.Backend.Supplier.IntegrationTests;

public sealed class SupplierCollectionInformationIntegrationTests(SupplierIntegrationFixture fixture)
    : IClassFixture<SupplierIntegrationFixture>
{
    [Fact]
    public async Task ApprovedSupplierCanReadOnlyItsAttestedCurrentValues()
    {
        var supplier = await fixture.CreateSupplierAsync(SupplierApprovalStatus.Approved);
        var token = fixture.IssueToken(supplier.UserId, UserRoles.Supplier);
        using var initial = await Send(HttpMethod.Get, token);
        Assert.Equal(HttpStatusCode.OK, initial.StatusCode);
        var originalEtag = initial.Headers.ETag!.ToString();
        using var missingPrecondition = await Send(HttpMethod.Put, token, new
        {
            collectionAddress = "Synthetic collection address",
            collectionDistrict = "Synthetic district",
            collectionInstructions = "Synthetic gate instructions",
            confirmsActualCollectionLocation = true
        });
        Assert.Equal((HttpStatusCode)428, missingPrecondition.StatusCode);

        using var save = await Send(HttpMethod.Put, token, new
        {
            collectionAddress = "Synthetic collection address",
            collectionDistrict = "Synthetic district",
            collectionInstructions = "Synthetic gate instructions",
            confirmsActualCollectionLocation = true
        }, originalEtag);
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var updatedEtag = save.Headers.ETag!.ToString();
        Assert.NotEqual(originalEtag, updatedEtag);
        using var stale = await Send(HttpMethod.Put, token, new
        {
            collectionAddress = "Stale synthetic address", collectionDistrict = "Synthetic district",
            collectionInstructions = "Synthetic gate instructions", confirmsActualCollectionLocation = true
        }, originalEtag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        using var response = await Send(HttpMethod.Get, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Synthetic collection address", json.RootElement.GetProperty("collectionAddress").GetString());
        Assert.Equal("Synthetic district", json.RootElement.GetProperty("collectionDistrict").GetString());
        Assert.Equal("Synthetic gate instructions", json.RootElement.GetProperty("collectionInstructions").GetString());
        Assert.True(json.RootElement.GetProperty("collectionDetailsAttestedAtUtc").GetDateTime() > DateTime.MinValue);

        using var anonymous = await fixture.Client.GetAsync("/api/supplier/collection-information");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string token, object? body = null, string? etag = null)
    {
        using var request = new HttpRequestMessage(method, "/api/supplier/collection-information");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (etag is not null) request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag));
        if (body is not null) request.Content = JsonContent.Create(body);
        return await fixture.Client.SendAsync(request);
    }
}
