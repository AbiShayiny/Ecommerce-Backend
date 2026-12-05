namespace Ecommerce_Backend.Application.DTOs.Admin;

public sealed record AdminProductImageModerationResponse(
    int ProductId,
    int ImageId,
    string ModerationStatus,
    string? RejectionReason,
    int DisplayOrder,
    bool IsPrimary)
{
    public string PreviewUrl => $"/api/admin/products/{ProductId}/images/{ImageId}";
}
