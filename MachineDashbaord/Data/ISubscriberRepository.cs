using MachineDashbaord.Models;
namespace MachineDashbaord.Data;

public interface ISubscriberRepository
{
        Task<List<Subscriber>> GetAllAsync();
        Task<Subscriber?> GetByEmailAsync(string email);
        Task<Subscriber?> GetByIdAsync(int id);
        Task AddAsync(Subscriber subscriber);
        Task UpdateAsync(Subscriber subscriber);
        Task DeleteAsync(Subscriber subscriber);
        Task<int> SaveChangesAsync();
}