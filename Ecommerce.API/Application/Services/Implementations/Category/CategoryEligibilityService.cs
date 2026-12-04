using Ecommerce_Backend.Application.Repositories.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Category;

namespace Ecommerce_Backend.Application.Services.Implementations.Category;

public sealed class CategoryEligibilityService : ICategoryEligibilityService
{
    private readonly ICategoryRepository _repository;

    public CategoryEligibilityService(ICategoryRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    public async Task<bool> AreEligibleSubcategoriesAsync(
        IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(categoryIds);
        cancellationToken.ThrowIfCancellationRequested();

        var requestedIds = categoryIds.Distinct().ToArray();
        if (requestedIds.Any(id => id <= 0))
        {
            return false;
        }

        if (requestedIds.Length == 0)
        {
            return true;
        }

        var eligibleIds = await _repository.GetEligibleSubcategoryIdsAsync(requestedIds, cancellationToken);
        var eligibleSet = eligibleIds.ToHashSet();
        return requestedIds.All(eligibleSet.Contains);
    }
}
