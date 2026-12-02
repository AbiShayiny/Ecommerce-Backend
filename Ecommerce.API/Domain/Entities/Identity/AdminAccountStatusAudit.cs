namespace Ecommerce_Backend.Domain.Entities.Identity;

public sealed class AdminAccountStatusAudit
{
    public Guid Id { get; init; }

    public Guid TargetUserId { get; init; }

    public Guid ActorUserId { get; init; }

    public bool PreviousIsActive { get; init; }

    public bool NewIsActive { get; init; }

    public DateTimeOffset OccurredAtUtc { get; init; }

    public string? Reason { get; init; }
}
