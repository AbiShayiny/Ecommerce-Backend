using Ecommerce_Backend.Domain.Entities.Settlement;
using SettlementEntity = Ecommerce_Backend.Domain.Entities.Settlement.Settlement;

namespace Ecommerce_Backend.Application.Repositories.Interfaces.Settlement;

public interface ISettlementWriter
{
    void StagePending(SettlementEntity settlement);
}
