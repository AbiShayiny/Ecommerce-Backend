namespace Ecommerce_Backend.Application.Exceptions.Category;

public sealed class DuplicateCategoryNameException : InvalidOperationException
{
    public DuplicateCategoryNameException()
        : base("A Category with this name already exists.")
    {
    }
}
