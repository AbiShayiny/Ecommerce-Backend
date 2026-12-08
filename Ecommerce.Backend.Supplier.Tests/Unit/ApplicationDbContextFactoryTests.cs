using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class ApplicationDbContextFactoryTests
{
    [Fact]
    public void DesignTimeConfigurationLoadsUserSecretsAndHonorsEnvironmentOverrides()
    {
        const string targetDatabase = "DesignTimeFactoryValidationOnly";
        const string environmentConnectionVariable = "ConnectionStrings__EcommerceDatabase";
        const string dotnetEnvironmentVariable = "DOTNET_ENVIRONMENT";
        var previousConnection = Environment.GetEnvironmentVariable(environmentConnectionVariable);
        var previousEnvironment = Environment.GetEnvironmentVariable(dotnetEnvironmentVariable);
        var validationConnection =
            $"Server=(localdb)\\MSSQLLocalDB;Database={targetDatabase};Trusted_Connection=True;TrustServerCertificate=True";

        try
        {
            Environment.SetEnvironmentVariable(dotnetEnvironmentVariable, "Development");
            Environment.SetEnvironmentVariable(environmentConnectionVariable, validationConnection);

            var configuration = ApplicationDbContextFactory.BuildConfiguration(
                Directory.GetCurrentDirectory(), "Development");
            using var context = new ApplicationDbContextFactory().CreateDbContext([]);
            var resolvedConnection = new SqlConnectionStringBuilder(
                context.Database.GetConnectionString());

            Assert.Contains(configuration.Providers,
                provider => provider.ToString()!.Contains("secrets.json", StringComparison.Ordinal));
            Assert.Equal(validationConnection, configuration.GetConnectionString("EcommerceDatabase"));
            Assert.Equal(targetDatabase, resolvedConnection.InitialCatalog);
            Assert.Equal("(localdb)\\MSSQLLocalDB", resolvedConnection.DataSource);
        }
        finally
        {
            Environment.SetEnvironmentVariable(environmentConnectionVariable, previousConnection);
            Environment.SetEnvironmentVariable(dotnetEnvironmentVariable, previousEnvironment);
        }
    }
}
