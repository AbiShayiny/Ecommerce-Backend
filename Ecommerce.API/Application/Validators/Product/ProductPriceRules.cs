namespace Ecommerce_Backend.Application.Validators.Product
{
    public static class ProductPriceRules
    {
        private const decimal MinimumPrice = 0.01m;
        private const decimal MaximumPrice = 9_999_999_999_999_999.99m;

        public static bool IsValid(decimal price)
        {
            return price >= MinimumPrice
                && price <= MaximumPrice
                && price % MinimumPrice == 0m;
        }
    }
}
