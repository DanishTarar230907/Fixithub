using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FixItHub.Infrastructure;

/// <summary>Used only by "dotnet ef" so migration commands do not start the API (and its startup migrate/seed). Override the target with FIXITHUB_CONNECTION.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<FixItHubDbContext>
{
    public FixItHubDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("FIXITHUB_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=fixithub;Username=fixithub;Password=design-time-only";
        return new FixItHubDbContext(new DbContextOptionsBuilder<FixItHubDbContext>().UseNpgsql(connection).Options);
    }
}
