namespace Ecommerce_Backend.Application.DTOs.Auth;

public sealed record SupplierLoginRejectionResponse(
    string Message,
    string RejectionReason);
