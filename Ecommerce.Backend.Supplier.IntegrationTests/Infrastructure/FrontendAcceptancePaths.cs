namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

// The two repositories need not have machine-specific directory names in review or CI.
internal static class FrontendAcceptancePaths
{
    public static string Root()
    {
        var configured = Environment.GetEnvironmentVariable("BIDLIFY_FRONTEND_ROOT");
        var root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(AppContext.BaseDirectory, "../../../../../../bidlify-frontend-checkout/sprint1-frontend")
            : configured);
        if (!File.Exists(Path.Combine(root, "package.json")))
            throw new InvalidOperationException("Set BIDLIFY_FRONTEND_ROOT to the frontend checkout containing package.json.");
        return root;
    }

    public static string Module(string root, string relative)
    {
        foreach (var directory in new[] { root, Path.GetDirectoryName(root)! })
        {
            var candidate = Path.Combine(directory, "node_modules", relative);
            if (File.Exists(candidate)) return candidate;
        }
        throw new InvalidOperationException($"Frontend dependency {relative} was not found; install the frontend dependencies.");
    }
}
