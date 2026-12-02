using Ecommerce_Backend.Application.DTOs.Cart;
using Ecommerce_Backend.Application.Repositories.Interfaces.Cart;
using Ecommerce_Backend.Application.Services.Interfaces.Cart;
using FluentValidation;

namespace Ecommerce_Backend.Application.Services.Implementations.Cart;

public sealed class CartService(
    ICartRepository cartRepository, IValidator<AddCartItemRequest> validator, IConfiguration configuration) : ICartService
{
    public async Task<CartViewResponse> ViewAsync(Guid buyerUserId, CancellationToken cancellationToken)
    {
        var items = await cartRepository.ViewItemsAsync(buyerUserId, cancellationToken);
        return new CartViewResponse(
            items,
            items.Sum(item => (long)item.Quantity),
            // Sum whole minor units so a large total cannot silently lose cents.
            items.Sum(item => item.LineTotal * 100m) / 100m,
            configuration["Checkout:Currency"] ?? "LKR");
    }

    public async Task<AddCartItemResult> AddItemAsync(
        Guid buyerUserId, AddCartItemRequest request, CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty)
        {
            return new(AddCartItemStatus.IneligibleBuyer);
        }

        if (!(await validator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return new(AddCartItemStatus.InvalidRequest);
        }

        return await cartRepository.AddItemAsync(buyerUserId, request, cancellationToken);
    }

    public async Task<AddCartItemResult> UpdateItemAsync(
        Guid buyerUserId, int productId, UpdateCartItemRequest request, CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty)
        {
            return new(AddCartItemStatus.IneligibleBuyer);
        }

        if (!(await validator.ValidateAsync(new AddCartItemRequest(productId, request.Quantity), cancellationToken)).IsValid)
        {
            return new(AddCartItemStatus.InvalidRequest);
        }

        return await cartRepository.UpdateItemAsync(buyerUserId, productId, request.Quantity, cancellationToken);
    }

    public Task<RemoveCartItemStatus> RemoveItemAsync(
        Guid buyerUserId, int productId, CancellationToken cancellationToken)
    {
        if (buyerUserId == Guid.Empty)
        {
            return Task.FromResult(RemoveCartItemStatus.IneligibleBuyer);
        }

        if (productId <= 0)
        {
            return Task.FromResult(RemoveCartItemStatus.InvalidProductId);
        }

        return cartRepository.RemoveItemAsync(buyerUserId, productId, cancellationToken);
    }
}
