namespace Ecommerce_Backend.Application.Exceptions.Category;

public sealed class InvalidCategoryParentException : InvalidOperationException
{
    public InvalidCategoryParentException()
        : base("A Subcategory cannot be used as a Parent Category.")
    {
    }
}
