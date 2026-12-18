namespace Ecommerce_Backend.Domain.Entities.Bidding;

public sealed class BiddingRequestItem
{
    public const int ProductNameLimit = 200;
    public const int SpecificationsLimit = 2000;

    public long Id { get; private set; }
    public long BiddingRequestId { get; private set; }
    public int CategoryId { get; private set; }
    public int? ReferenceProductId { get; private set; }
    public string ProductName { get; private set; } = null!;
    public int Quantity { get; private set; }
    public string Specifications { get; private set; } = null!;
    public decimal? TargetBudget { get; private set; }
    public int DisplayOrder { get; private set; }

    internal void SetRequirements(int categoryId, int? referenceProductId, string productName,
        int quantity, string specifications, decimal? budget, int displayOrder)
    {
        CategoryId = categoryId;
        ReferenceProductId = referenceProductId;
        ProductName = productName;
        Quantity = quantity;
        Specifications = specifications;
        TargetBudget = budget;
        DisplayOrder = displayOrder;
    }
}
