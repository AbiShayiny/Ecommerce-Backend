using Ecommerce_Backend.Application.DTOs.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product;

/// <summary>Extracts an unambiguous brand from legacy product specifications.</summary>
public static class ProductBrandExtractor
{
    public static string? FromSpecifications(IEnumerable<ProductSpecificationDto>? specifications)
    {
        if (specifications is null) return null;

        string? brand = null;
        foreach (var item in specifications)
        {
            if (item is null || !string.Equals(item.Key?.Trim(), "brand", StringComparison.OrdinalIgnoreCase)) continue;
            var candidate = ExtractCandidate(item.Value);
            if (candidate is null) return null;
            if (brand is not null && !string.Equals(brand, candidate, StringComparison.OrdinalIgnoreCase)) return null;
            brand ??= candidate;
        }

        return brand;
    }

    private static string? ExtractCandidate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.IndexOfAny(['\r', '\n']) >= 0) return null;
        var parts = value.Split(';');
        var candidate = parts[0].Trim();
        if (candidate.Length == 0 || candidate.Contains(':')) return null;

        // Only accept suffixes which are clearly separate nonempty Key: Value fields.
        foreach (var part in parts.Skip(1))
        {
            var separator = part.IndexOf(':');
            if (separator < 1 || string.IsNullOrWhiteSpace(part[..separator]) ||
                string.IsNullOrWhiteSpace(part[(separator + 1)..])) return null;
        }

        return candidate;
    }
}
