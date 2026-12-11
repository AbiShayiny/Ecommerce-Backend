namespace Ecommerce_Backend.Application.Services.Interfaces.Category;

public interface ICategoryEligibilityService
{
    Task<bool> AreEligibleSubcategoriesAsync(
        IReadOnlyCollection<int> categoryIds,
        CancellationToken cancellationToken);
}
