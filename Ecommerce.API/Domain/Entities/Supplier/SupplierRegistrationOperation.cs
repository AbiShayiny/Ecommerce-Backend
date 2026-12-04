namespace Ecommerce_Backend.Domain.Entities.Supplier;

public sealed class SupplierRegistrationOperation
{
    public required Guid Id { get; init; }
    public required DateTime CreatedAtUtc { get; set; }
    public required DateTime LastActivityAtUtc { get; set; }
    public SupplierRegistrationOperationStatus Status { get; set; } = SupplierRegistrationOperationStatus.InProgress;
    public int? SupplierId { get; set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();
}
