
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Ecommerce_Backend.Infrastructure.Data;

public sealed class ApplicationDbContextFactory
    : IDesignTimeDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext(string[] args)
    {
        var environmentName = new[]
            {
                Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"),
                Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
            }
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
            ?? Environments.Development;
        var configuration = BuildConfiguration(Directory.GetCurrentDirectory(), environmentName);

        var connectionString =
            configuration.GetConnectionString("EcommerceDatabase");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Development SQL Server connection string is missing.");
        }

        var options =
            new DbContextOptionsBuilder<ApplicationDbContext>();

        options.UseSqlServer(connectionString);

        return new ApplicationDbContext(options.Options);
    }

    internal static IConfigurationRoot BuildConfiguration(
        string contentRoot, string environmentName)
    {
        var builder = new ConfigurationBuilder()
            .SetBasePath(contentRoot)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile(
                $"appsettings.{environmentName}.json",
                optional: !string.Equals(environmentName, Environments.Development,
                    StringComparison.OrdinalIgnoreCase));

        if (string.Equals(environmentName, Environments.Development,
            StringComparison.OrdinalIgnoreCase))
        {
            builder.AddUserSecrets<ApplicationDbContextFactory>(optional: true);
        }

        builder.AddEnvironmentVariables();
        return builder.Build();
    }
}
