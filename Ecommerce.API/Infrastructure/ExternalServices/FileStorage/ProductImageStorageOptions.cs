namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage;

public sealed class ProductImageStorageOptions
{
    public const string SectionName = "ProductImageStorage";

    public string RootPath { get; set; } = string.Empty;

    public static bool TryGetValidatedRootPath(
        string? productRootPath,
        string? supplierDocumentRootPath,
        string contentRootPath,
        string? webRootPath,
        out string root)
    {
        root = string.Empty;
        if (string.IsNullOrWhiteSpace(productRootPath) || !Path.IsPathFullyQualified(productRootPath))
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsWindows() &&
                (productRootPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                 productRootPath.StartsWith(@"\\.\", StringComparison.Ordinal)))
            {
                return false;
            }

            root = Path.GetFullPath(productRootPath);
            var content = Path.GetFullPath(contentRootPath);
            var web = Path.GetFullPath(string.IsNullOrWhiteSpace(webRootPath)
                ? Path.Combine(content, "wwwroot")
                : webRootPath);
            if (IsWithin(content, root) || IsWithin(web, root) ||
                IsWithin(root, content) || IsWithin(root, web))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(supplierDocumentRootPath))
            {
                if (!Path.IsPathFullyQualified(supplierDocumentRootPath))
                {
                    return false;
                }

                var supplierRoot = Path.GetFullPath(supplierDocumentRootPath);
                if (IsWithin(root, supplierRoot) || IsWithin(supplierRoot, root))
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static bool IsWithin(string directory, string path)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return string.Equals(root, candidate, comparison) || candidate.StartsWith(prefix, comparison);
    }
}
