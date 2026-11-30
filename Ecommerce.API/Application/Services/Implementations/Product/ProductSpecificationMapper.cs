using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Domain.Entities.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Product
{
    public static class ProductSpecificationMapper
    {
        public static ProductSpecification Map(ProductSpecificationDto specification)
        {
            if (specification is null)
            {
                throw new ArgumentNullException(nameof(specification));
            }

            return new ProductSpecification
            {
                Key = specification.Key.Trim(),
                Value = specification.Value.Trim()
            };
        }

        public static ProductSpecificationDto ToDto(ProductSpecification specification)
        {
            ArgumentNullException.ThrowIfNull(specification);

            return new ProductSpecificationDto
            {
                Key = specification.Key,
                Value = specification.Value
            };
        }

        public static bool Replace(
            ICollection<ProductSpecification> existing,
            IReadOnlyList<ProductSpecificationDto>? submitted)
        {
            ArgumentNullException.ThrowIfNull(existing);

            if (submitted is null || submitted.Count == 0)
            {
                if (existing.Count == 0)
                {
                    return false;
                }

                existing.Clear();
                return true;
            }

            var desiredByKey = submitted.Select(Map)
                .ToDictionary(specification => specification.Key, StringComparer.OrdinalIgnoreCase);
            var existingByKey = existing.ToDictionary(
                specification => specification.Key.Trim(), StringComparer.OrdinalIgnoreCase);

            var changed = false;
            foreach (var (key, specification) in existingByKey)
            {
                if (!desiredByKey.Remove(key, out var desired))
                {
                    existing.Remove(specification);
                    changed = true;
                    continue;
                }

                if (specification.Key != desired.Key)
                {
                    specification.Key = desired.Key;
                    changed = true;
                }

                if (specification.Value != desired.Value)
                {
                    specification.Value = desired.Value;
                    changed = true;
                }
            }

            foreach (var specification in desiredByKey.Values)
            {
                existing.Add(specification);
                changed = true;
            }

            return changed;
        }
    }
}
