// Data/ApplicationDbContext.cs
using MachineDashbaord.Models;
using Microsoft.EntityFrameworkCore;

namespace MachineDashbaord.Data
{
    // 💡 The context must inherit from Entity Framework Core's DbContext
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

        public DbSet<Subscriber> Subscribers { get; set; }

        // REMOVE this:
        // public DbSet<MachineConfig> MachineConfigs { get; set; }

        public DbSet<MachineProgramRun> MachineProgramRuns { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Ensure EF ignores your runtime config type
            modelBuilder.Ignore<MachineDashbaord.Models.MachineConfig>();
        }
    }
}