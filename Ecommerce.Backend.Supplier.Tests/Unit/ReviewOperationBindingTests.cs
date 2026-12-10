using Ecommerce_Backend.Application.Repositories.Implementations.Review;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ReviewOperationBindingTests
{
    [Fact]
    public void BindingSeparatesBuyerActionPayloadAndVersion()
    {
        var buyer = Guid.NewGuid();
        var order = Guid.NewGuid();
        var original = ReviewOperationBinding.Create(buyer, order, 7, 5, "synthetic");
        Assert.Equal(original, ReviewOperationBinding.Create(buyer, order, 7, 5, "synthetic"));
        Assert.NotEqual(original, ReviewOperationBinding.Create(Guid.NewGuid(), order, 7, 5, "synthetic"));
        Assert.NotEqual(original, ReviewOperationBinding.Create(buyer, order, 8, 5, "synthetic"));
        Assert.NotEqual(original, ReviewOperationBinding.Create(buyer, order, 7, 5, null));
        Assert.NotEqual(ReviewOperationBinding.Create(buyer, order, 7, 5, null),
            ReviewOperationBinding.Create(buyer, order, 7, 5, ""));
        Assert.NotEqual(ReviewOperationBinding.Update(buyer, 7, 5, "synthetic", 1),
            ReviewOperationBinding.Update(buyer, 7, 5, "synthetic", 2));
        Assert.NotEqual(ReviewOperationBinding.Update(buyer, 7, 5, "synthetic", 1),
            ReviewOperationBinding.Delete(buyer, 7, 1));
    }
}
