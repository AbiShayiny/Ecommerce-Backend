using System.Security.Claims;
using Ecommerce_Backend.Application.DTOs.Supplier;

namespace Ecommerce_Backend.Application.Services.Interfaces.Supplier;

public interface ISupplierCategoryService
{
    /// <summary>Returns the resolved Supplier's selections, or null when identity or profile access is denied.</summary>
    Task<IReadOnlyList<int>?> GetSelectedCategoryIdsAsync(
        ClaimsPrincipal principal, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the entire selection, distinguishing access denial from invalid Category selection.
    /// An empty collection clears the selection.
    /// </summary>
    /// <remarks>
    /// Null arguments throw ArgumentNullException. Persistence failures and cancellation propagate.
    /// Success is returned only after the SERIALIZABLE transaction commits.
    /// </remarks>
    Task<SupplierCategoryReplacementResult> ReplaceSelectedCategoryIdsAsync(
        ClaimsPrincipal principal, IReadOnlyCollection<int> categoryIds, CancellationToken cancellationToken);
}
