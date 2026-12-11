// The Domain aggregate type shares its name with the Gateway SDK namespace.
using GatewayAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public interface IGatewayRepository
{
    Task<GatewayAggregate?> GetAsync(GatewayId id, CancellationToken cancellationToken = default);
    Task<GatewayAggregate?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<List<GatewayAggregate>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(GatewayAggregate gateway, CancellationToken cancellationToken = default);
    Task UpdateAsync(GatewayAggregate gateway, CancellationToken cancellationToken = default);
    Task DeleteAsync(GatewayId id, CancellationToken cancellationToken = default);
}
