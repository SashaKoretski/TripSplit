using TripSplit.BusinessLogic.Models;

namespace TripSplit.BusinessLogic.Interfaces.Repositories;

public interface ITripLookup
{
    Task<Trip?> GetByIdAsync(Guid id);
}

public interface ITripRepository : ITripLookup
{
    Task<IReadOnlyList<Trip>> GetAllAsync();
    Task<IReadOnlyList<Trip>> GetByUserAsync(Guid userId);
    Task AddAsync(Trip trip);
    Task UpdateAsync(Trip trip);
    Task DeleteAsync(Guid id);
}
