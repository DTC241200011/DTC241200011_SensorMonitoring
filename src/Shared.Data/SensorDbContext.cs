using Microsoft.EntityFrameworkCore;

namespace Shared.Data;

public class SensorDbContext(DbContextOptions<SensorDbContext> options) : DbContext(options)
{
    public DbSet<Sensor> Sensors => Set<Sensor>();
    public DbSet<Reading> Readings => Set<Reading>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Reading>()
            .HasOne(r => r.Sensor)
            .WithMany(s => s.Readings)
            .HasForeignKey(r => r.SensorId);

        // Truy vấn "mới nhất" và "theo khoảng thời gian" của từng cảm biến
        modelBuilder.Entity<Reading>()
            .HasIndex(r => new { r.SensorId, r.Timestamp });
    }
}