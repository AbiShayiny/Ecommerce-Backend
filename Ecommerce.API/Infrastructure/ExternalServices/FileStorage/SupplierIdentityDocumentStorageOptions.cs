namespace Ecommerce_Backend.Infrastructure.ExternalServices.FileStorage;

public sealed class SupplierIdentityDocumentStorageOptions
{
    public const string SectionName = "SupplierIdentityDocumentStorage";

    public string RootPath { get; set; } = string.Empty;

    public static bool IsValidRootPath(string? rootPath, string contentRootPath, string? webRootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || !Path.IsPathFullyQualified(rootPath))
        {
            return false;
        }

        try
        {
            // Device paths must not bypass ordinary path comparison and containment.
            if (rootPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                rootPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                return false;
            }

            var root = Path.GetFullPath(rootPath);
            var content = Path.GetFullPath(contentRootPath);
            var web = Path.GetFullPath(string.IsNullOrWhiteSpace(webRootPath)
                ? Path.Combine(content, "wwwroot") : webRootPath);
            return !IsWithin(content, root) && !IsWithin(web, root)
                && !IsWithin(content, Path.Combine(root, "Staging"))
                && !IsWithin(content, Path.Combine(root, "Documents"))
                && !IsWithin(web, Path.Combine(root, "Staging"))
                && !IsWithin(web, Path.Combine(root, "Documents"));
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (PathTooLongException)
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
