using FixItHub.Application;
using FixItHub.Domain;
using FixItHub.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Tests;

/// <summary>Real EF Core context on in-memory SQLite with the demo seed; no containers, network or paid services.</summary>
public sealed class SeededDatabase : IAsyncDisposable
{
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    public FixItHubDbContext Db { get; private set; } = null!;
    public Dictionary<string, Guid> Users { get; } = [];

    public static async Task<SeededDatabase> CreateAsync()
    {
        var s = new SeededDatabase();
        await s.connection.OpenAsync();
        s.Db = new FixItHubDbContext(new DbContextOptionsBuilder<FixItHubDbContext>().UseSqlite(s.connection).Options);
        await s.Db.Database.EnsureCreatedAsync();
        await SeedData.InitializeAsync(s.Db);
        foreach (var u in await s.Db.Users.ToListAsync()) s.Users[u.Email!] = u.Id;
        return s;
    }

    public Guid Resident1 => Users["resident1@fixithub.local"];
    public Guid Resident2 => Users["resident2@fixithub.local"];
    public Guid Resident3 => Users["resident3@fixithub.local"];
    public Guid Tech1 => Users["tech1@fixithub.local"];
    public Guid Tech2 => Users["tech2@fixithub.local"];
    public Guid Coordinator => Users["coordinator@fixithub.local"];

    public async ValueTask DisposeAsync() { await Db.DisposeAsync(); await connection.DisposeAsync(); }
}

internal static class Dto
{
    public static RequestSummaryDto Summary(string title = "Leaking tap", RequestStatus status = RequestStatus.Submitted) =>
        new(Guid.NewGuid(), title, "Block A", "Plumbing", Priority.Normal, status, DateTime.UtcNow.AddDays(-1), null);

    public static RequestDetailDto Detail(Guid? id = null, string title = "Leaking tap") =>
        new(id ?? Guid.NewGuid(), title, "desc", "Block A", new CategoryDto(Guid.NewGuid(), "Plumbing", "Water", true), Priority.Normal, RequestStatus.Submitted, DateTime.UtcNow.AddDays(-1), "Resident 1", null, [], 0);
}
