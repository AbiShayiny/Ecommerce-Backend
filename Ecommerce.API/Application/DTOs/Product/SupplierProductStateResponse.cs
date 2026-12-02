using Ecommerce_Backend.Domain.Enums.Product;

namespace Ecommerce_Backend.Application.DTOs.Product;

public sealed record SupplierProductStateResponse(
    int Id, ProductStatus Status, ProductModerationStatus ModerationStatus);
