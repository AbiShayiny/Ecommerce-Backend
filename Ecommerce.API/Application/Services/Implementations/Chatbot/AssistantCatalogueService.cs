using System.Globalization;
using System.Text.RegularExpressions;
using Ecommerce_Backend.Application.DTOs.Chatbot;
using Ecommerce_Backend.Application.DTOs.Product;
using Ecommerce_Backend.Application.Services.Implementations.Product;
using Ecommerce_Backend.Application.Services.Interfaces.Category;
using Ecommerce_Backend.Application.Services.Interfaces.Chatbot;
using Ecommerce_Backend.Application.Services.Interfaces.Product;
using Ecommerce_Backend.Application.Validators.Product;

namespace Ecommerce_Backend.Application.Services.Implementations.Chatbot;

public sealed class AssistantCatalogueService(
    IProductService products,
    ICategoryService categories) : IAssistantCatalogueService
{
    public const int MaximumCandidateProducts = 20;
    public const int MaximumRecommendations = 5;
    public const int MaximumCatalogueContextCharacters = 16_000;

    private const int MaximumSearchTerms = 3;
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "can", "for", "from", "good", "help", "i", "in", "is", "it",
        "looking", "me", "my", "of", "on", "or", "please", "recommend", "recommendation",
        "recommendations", "show", "suggest", "suggestion", "suggestions", "the", "to", "what",
        "with", "under", "below", "less", "than", "up", "at", "most", "maximum", "minimum",
        "budget", "price", "prices", "cost", "costs", "rs", "lkr", "rupee", "rupees", "between",
        "over", "above", "more", "best", "find", "search", "product", "products", "buy", "want"
    };

    private static readonly Regex WordPattern = new("[\\p{L}\\p{N}]{2,}", RegexOptions.Compiled);
    private static readonly Regex MaximumPricePattern = new(
        @"\b(?:under|below|less\s+than|up\s+to|at\s+most|max(?:imum)?|budget(?:\s+of)?)\s*(?:rs\.?|lkr|rupees?)?\s*(?<amount>\d[\d,]*(?:\.\d{1,2})?)\s*(?<suffix>k)?\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MinimumPricePattern = new(
        @"\b(?:over|above|more\s+than|at\s+least|min(?:imum)?)\s*(?:rs\.?|lkr|rupees?)?\s*(?<amount>\d[\d,]*(?:\.\d{1,2})?)\s*(?<suffix>k)?\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BetweenPricePattern = new(
        @"\bbetween\s+(?:rs\.?|lkr|rupees?)?\s*(?<min>\d[\d,]*(?:\.\d{1,2})?)\s*(?<minSuffix>k)?\s+and\s+(?:rs\.?|lkr|rupees?)?\s*(?<max>\d[\d,]*(?:\.\d{1,2})?)\s*(?<maxSuffix>k)?\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public async Task<AssistantCatalogueLookup> SearchCandidatesAsync(
        string buyerMessage,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buyerMessage);

        var publicCategories = await categories.ListPublicAsync(cancellationToken);
        var matchedCategory = publicCategories
            .Where(category => buyerMessage.Contains(category.Name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(category => category.Name.Length)
            .ThenBy(category => category.Id)
            .FirstOrDefault();
        var (minimumPrice, maximumPrice) = ParsePriceBounds(buyerMessage);
        if (minimumPrice.HasValue && maximumPrice.HasValue && minimumPrice > maximumPrice)
        {
            minimumPrice = null;
            maximumPrice = null;
        }

        var terms = ExtractSearchTerms(buyerMessage);
        var searches = terms.Count == 0 ? new string?[] { null } : terms.Cast<string?>().ToArray();
        var summaries = new Dictionary<int, ProductSummaryResponse>();

        foreach (var term in searches)
        {
            var query = new ProductListQuery
            {
                Page = 1,
                PageSize = MaximumCandidateProducts,
                Search = term,
                CategoryId = matchedCategory?.Id,
                MinPrice = minimumPrice,
                MaxPrice = maximumPrice,
                Sort = maximumPrice.HasValue || minimumPrice.HasValue
                    ? ProductListQuery.PriceAscendingSort
                    : ProductListQuery.NewestSort
            };
            var page = await products.ListPublishedAsync(query, cancellationToken);
            foreach (var item in page.Items.Where(item => item.IsInStock))
            {
                summaries.TryAdd(item.Id, item);
                if (summaries.Count == MaximumCandidateProducts)
                {
                    break;
                }
            }

            if (summaries.Count == MaximumCandidateProducts)
            {
                break;
            }
        }

        var candidates = new List<AssistantAiProductCandidate>(MaximumCandidateProducts);
        var usedCharacters = 0;
        foreach (var summary in summaries.Values)
        {
            var detail = await products.GetPublicDetailAsync(summary.Id, cancellationToken);
            if (detail is null || !detail.IsInStock)
            {
                continue;
            }

            var candidate = ToCandidate(detail);
            var candidateCharacters = EstimateContextCharacters(candidate);
            if (usedCharacters + candidateCharacters > MaximumCatalogueContextCharacters)
            {
                break;
            }

            candidates.Add(candidate);
            usedCharacters += candidateCharacters;
        }

        return new AssistantCatalogueLookup(candidates);
    }

    public async Task<AssistantCatalogueRecommendationLookup> GetCurrentRecommendationsAsync(
        IReadOnlyCollection<AssistantAiProductCandidate> originalCandidates,
        IReadOnlyCollection<int> productIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(originalCandidates);
        ArgumentNullException.ThrowIfNull(productIds);

        if (productIds.Count > MaximumRecommendations || productIds.Distinct().Count() != productIds.Count)
        {
            return new(false, Array.Empty<AssistantProductRecommendationResponse>());
        }

        var originalById = originalCandidates.ToDictionary(candidate => candidate.ProductId);
        var current = new List<AssistantProductRecommendationResponse>(productIds.Count);
        foreach (var productId in productIds)
        {
            if (!originalById.TryGetValue(productId, out var original))
            {
                return new(false, Array.Empty<AssistantProductRecommendationResponse>());
            }

            var detail = await products.GetPublicDetailAsync(productId, cancellationToken);
            if (detail is null || !detail.IsInStock || !SameProviderSnapshot(original, ToCandidate(detail)))
            {
                return new(false, Array.Empty<AssistantProductRecommendationResponse>());
            }

            var imageUrl = detail.Images.FirstOrDefault(image => image.IsCoverImage)?.ImageUrl;
            current.Add(new AssistantProductRecommendationResponse(
                detail.Id,
                detail.Name,
                detail.Category.Name,
                detail.Price,
                detail.IsInStock,
                detail.WarrantyDurationMonths,
                imageUrl));
        }

        return new(true, current);
    }

    private static AssistantAiProductCandidate ToCandidate(ProductDetailResponse product)
    {
        var specifications = product.Specifications
            .Take(3)
            .Select(specification => new AssistantAiProductSpecification(
                Bound(specification.Key, 40), Bound(specification.Value, 80)))
            .ToArray();

        return new AssistantAiProductCandidate(
            product.Id,
            Bound(product.Name, 160),
            Bound(product.Description, 200),
            Bound(product.Category.Name, 100),
            product.Price,
            product.IsInStock,
            product.WarrantyDurationMonths,
            specifications);
    }

    private static bool SameProviderSnapshot(
        AssistantAiProductCandidate expected,
        AssistantAiProductCandidate current) =>
        expected.ProductId == current.ProductId &&
        expected.Name == current.Name &&
        expected.Description == current.Description &&
        expected.Category == current.Category &&
        expected.Price == current.Price &&
        expected.IsInStock == current.IsInStock &&
        expected.WarrantyDurationMonths == current.WarrantyDurationMonths &&
        expected.Specifications.SequenceEqual(current.Specifications);

    private static int EstimateContextCharacters(AssistantAiProductCandidate candidate) =>
        96 + candidate.Name.Length + candidate.Description.Length + candidate.Category.Length +
        candidate.Specifications.Sum(specification => specification.Key.Length + specification.Value.Length + 12);

    private static IReadOnlyList<string> ExtractSearchTerms(string message) => WordPattern.Matches(message)
        .Select(match => match.Value)
        .Where(term => !StopWords.Contains(term) && !decimal.TryParse(
            term, NumberStyles.Number, CultureInfo.InvariantCulture, out _))
        .Select(term => term.Length <= 60 ? term : term[..60])
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(MaximumSearchTerms)
        .ToArray();

    private static (decimal? Minimum, decimal? Maximum) ParsePriceBounds(string message)
    {
        var between = BetweenPricePattern.Match(message);
        if (between.Success &&
            TryParseAmount(between.Groups["min"].Value, between.Groups["minSuffix"].Value, out var min) &&
            TryParseAmount(between.Groups["max"].Value, between.Groups["maxSuffix"].Value, out var max))
        {
            return (min, max);
        }

        decimal? minimum = MinimumPricePattern.Match(message) is { Success: true } minMatch &&
            TryParseAmount(minMatch.Groups["amount"].Value, minMatch.Groups["suffix"].Value, out var parsedMin)
                ? parsedMin
                : null;
        decimal? maximum = MaximumPricePattern.Match(message) is { Success: true } maxMatch &&
            TryParseAmount(maxMatch.Groups["amount"].Value, maxMatch.Groups["suffix"].Value, out var parsedMax)
                ? parsedMax
                : null;
        return (minimum, maximum);
    }

    private static bool TryParseAmount(string amount, string suffix, out decimal value)
    {
        value = 0;
        if (!decimal.TryParse(amount.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        try
        {
            value = string.Equals(suffix, "k", StringComparison.OrdinalIgnoreCase)
                ? checked(parsed * 1000m)
                : parsed;
            return ProductPriceRules.IsValid(value);
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static string Bound(string? value, int maximumLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maximumLength ? trimmed : trimmed[..maximumLength];
    }
}
