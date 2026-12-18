using Ecommerce_Backend.Application.Repositories.Interfaces.Bidding;
using Ecommerce_Backend.Domain.Entities.Bidding;
using Ecommerce_Backend.Infrastructure.Configurations.Bidding;
using Ecommerce_Backend.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Ecommerce_Backend.Application.Repositories.Implementations.Bidding;

public sealed class BiddingSettingsRepository(ApplicationDbContext dbContext) : IBiddingSettingsRepository
{
    public Task<ReverseBiddingSettingsVersion> GetCurrentAsync(CancellationToken cancellationToken) =>
        dbContext.Set<ReverseBiddingSettingsVersion>().AsNoTracking()
            .OrderByDescending(version => version.Id).FirstAsync(cancellationToken);

    public Task<ReverseBiddingSettingsVersion?> GetVersionAsync(long versionId, CancellationToken cancellationToken) =>
        dbContext.Set<ReverseBiddingSettingsVersion>().AsNoTracking()
            .SingleOrDefaultAsync(version => version.Id == versionId, cancellationToken);

    public async Task<bool> TryAppendAsync(ReverseBiddingSettingsVersion version, CancellationToken cancellationToken)
    {
        dbContext.Set<ReverseBiddingSettingsVersion>().Add(version);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is SqlException { Number: 2601 or 2627 } sql &&
            sql.Message.Contains($"'{ReverseBiddingSettingsVersionConfiguration.SuccessorIndex}'", StringComparison.Ordinal))
        {
            dbContext.Entry(version).State = EntityState.Detached;
            return false;
        }
    }
}
