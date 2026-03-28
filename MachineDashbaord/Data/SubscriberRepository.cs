using MachineDashbaord.Data;
using MachineDashbaord.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace MachineDashbaord.Data
{
    public class SubscriberRepository : ISubscriberRepository
    {
        private readonly ApplicationDbContext _context;

        public SubscriberRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        // --- READ OPERATIONS (Using AsNoTracking() for thread safety and efficiency) ---

        public async Task<List<Subscriber>> GetAllAsync()
        {
            // AsNoTracking is essential for read-only data binding in Blazor 
            // to avoid state and thread errors during page initialization.
            return await _context.Subscribers
                .AsNoTracking()
                .ToListAsync();
        }

        public async Task<Subscriber?> GetByEmailAsync(string email)
        {
            // FIX: Use ToLower() for case-insensitive comparison (SQLite compatible)
            return await _context.Subscribers
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Email.ToLower() == email.ToLower());
        }

        public async Task<Subscriber?> GetByIdAsync(int id)
        {
            // Fetching a single, untracked entity for later deletion/update logic.
            return await _context.Subscribers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        }

        // --- CUD OPERATIONS (EF must track these changes) ---

        public Task AddAsync(Subscriber subscriber)
        {
            _context.Subscribers.Add(subscriber);
            return Task.CompletedTask;
        }

        public Task UpdateAsync(Subscriber subscriber)
        {
            // Since the incoming entity may have been retrieved with AsNoTracking,
            // we must explicitly attach and mark it as modified.
            _context.Entry(subscriber).State = EntityState.Modified;
            return Task.CompletedTask;
        }

        public async Task DeleteAsync(Subscriber subscriber)
        {
            // 💡 FIX: This handles the Identity Conflict error.
            // 1. Check if the entity is already tracked by a different instance.
            var existingEntry = _context.Entry(subscriber);
            if (existingEntry.State == EntityState.Detached)
            {
                // If it's a detached object (from AsNoTracking or passed from UI),
                // we attach it and mark it for deletion in one step.
                _context.Attach(subscriber).State = EntityState.Deleted;
            }
            else
            {
                // If it's already tracked (e.g., from a fresh Add/GetById),
                // we just tell the tracker to remove it.
                _context.Subscribers.Remove(subscriber);
            }
            await Task.CompletedTask;
        }

        public async Task<int> SaveChangesAsync()
        {
            return await _context.SaveChangesAsync();
        }
    }
}
