using FixItHub.Domain;
using FixItHub.Application;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Infrastructure;

/// <summary>EF Core context built on ASP.NET Core Identity (AspNetUsers/AspNetRoles/...). It is also the Unit of Work.</summary>
public sealed class FixItHubDbContext(DbContextOptions<FixItHubDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IUnitOfWork
{
    public DbSet<TechnicianProfile> TechnicianProfiles => Set<TechnicianProfile>();
    public DbSet<ServiceCategory> Categories => Set<ServiceCategory>();
    public DbSet<TechnicianCategory> TechnicianCategories => Set<TechnicianCategory>();
    public DbSet<MaintenanceRequest> Requests => Set<MaintenanceRequest>();
    public DbSet<WorkUpdate> WorkUpdates => Set<WorkUpdate>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<ProcessedOperation> ProcessedOperations => Set<ProcessedOperation>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<KnowledgeEntry> KnowledgeEntries => Set<KnowledgeEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ServiceCategory>().HasIndex(x => x.Name).IsUnique();
        modelBuilder.Entity<TechnicianProfile>().HasKey(x => x.UserId);
        modelBuilder.Entity<TechnicianProfile>().HasOne(x => x.User).WithOne(x => x.TechnicianProfile).HasForeignKey<TechnicianProfile>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TechnicianCategory>().HasKey(x => new { x.TechnicianId, x.CategoryId });
        modelBuilder.Entity<TechnicianCategory>().HasOne(x => x.Technician).WithMany(x => x.TechnicianCategories).HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<TechnicianCategory>().HasOne(x => x.Category).WithMany(x => x.TechnicianCategories).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MaintenanceRequest>().HasOne(x => x.Resident).WithMany().HasForeignKey(x => x.ResidentId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MaintenanceRequest>().HasOne(x => x.Technician).WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<MaintenanceRequest>().HasOne(x => x.Category).WithMany(x => x.Requests).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ProcessedOperation>().HasKey(x => x.OperationId);
        modelBuilder.Entity<Conversation>().HasIndex(x => new { x.OwnerUserId, x.UpdatedAtUtc });
        modelBuilder.Entity<Conversation>().Property(x => x.Title).HasMaxLength(200);
        modelBuilder.Entity<Conversation>().HasMany(x => x.Messages).WithOne(x => x.Conversation).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ChatMessage>().HasIndex(x => new { x.ConversationId, x.ClientMessageId, x.Role }).IsUnique();
        modelBuilder.Entity<ChatMessage>().Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
        modelBuilder.Entity<KnowledgeEntry>().HasIndex(x => x.Slug).IsUnique();
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        // The Npgsql provider is configured with EnableRetryOnFailure, and EF Core only allows a user-initiated
        // transaction when the whole unit runs through the execution strategy (so it can be retried as one piece).
        var strategy = Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
            var result = await work();
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }
}
