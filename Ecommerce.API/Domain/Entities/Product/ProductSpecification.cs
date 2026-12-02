namespace Ecommerce_Backend.Domain.Entities.Product
{
    public sealed class ProductSpecification
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public required string Key { get; set; }
        public required string Value { get; set; }
    }
}
