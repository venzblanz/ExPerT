using ExPerT.Models;
using Microsoft.EntityFrameworkCore;

namespace ExPerT.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();
    public DbSet<UserFeedback> UserFeedbacks => Set<UserFeedback>();
    public DbSet<SyncMetadata> SyncMetadata => Set<SyncMetadata>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasQueryFilter(u => !u.IsDeleted);
            entity.HasIndex(u => u.Email).IsUnique();
            entity.HasIndex(u => u.SyncId).IsUnique();
            entity.HasIndex(u => u.SyncState);
            entity.Property(u => u.FullName).HasMaxLength(80).IsRequired();
            entity.Property(u => u.Email).HasMaxLength(150).IsRequired();
            entity.Property(u => u.CurrencyCode).HasMaxLength(10).IsRequired();
        });

        modelBuilder.Entity<Category>(entity =>
        {
            entity.HasQueryFilter(c => !c.IsDeleted);
            entity.HasIndex(c => new { c.UserId, c.Name })
                .IsUnique()
                .HasFilter("\"IsDeleted\" = 0");
            entity.HasIndex(c => c.SyncId).IsUnique();
            entity.HasIndex(c => c.SyncState);
            entity.Property(c => c.Name).HasMaxLength(50).IsRequired();
            entity.Property(c => c.ColorHex).HasMaxLength(16).IsRequired();
            entity.Property(c => c.Icon).HasMaxLength(32).IsRequired();
            entity.Property(c => c.BudgetLimit).HasPrecision(18, 2);

            entity.HasOne(c => c.User)
                .WithMany(u => u.Categories)
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Expense>(entity =>
        {
            entity.HasQueryFilter(e => !e.IsDeleted);
            entity.HasIndex(e => new { e.UserId, e.Date });
            entity.HasIndex(e => new { e.UserId, e.CategoryId, e.Date });
            entity.HasIndex(e => e.SyncId).IsUnique();
            entity.HasIndex(e => e.SyncState);
            entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
            entity.Property(e => e.Amount).HasPrecision(18, 2);
            entity.Property(e => e.Notes).HasMaxLength(300);

            entity.HasOne(e => e.User)
                .WithMany(u => u.Expenses)
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // Restrict ensures deleting a category goes through CategoryService reassignment/cleanup.
            entity.HasOne(e => e.Category)
                .WithMany(c => c.Expenses)
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CalendarEvent>(entity =>
        {
            entity.HasIndex(e => new { e.UserId, e.EventDate });
            entity.Property(e => e.Title).HasMaxLength(100).IsRequired();
            entity.Property(e => e.EventType).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Amount).HasPrecision(18, 2);
            entity.Property(e => e.Notes).HasMaxLength(300);

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Category)
                .WithMany()
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<UserFeedback>(entity =>
        {
            entity.HasIndex(f => new { f.UserId, f.CreatedAtUtc });
            entity.Property(f => f.Topic).HasMaxLength(40).IsRequired();
            entity.Property(f => f.Comment).HasMaxLength(1000);

            entity.HasOne(f => f.User)
                .WithMany()
                .HasForeignKey(f => f.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
