using FixItHub.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Tests;

public sealed class SeedDataTests
{
    [Fact]
    public async Task SeedCreatesTenRequestsWorkNotesAndKnowledgeWithoutDuplicates()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<FixItHubDbContext>().UseSqlite(connection).Options;
        await using var db = new FixItHubDbContext(options);
        await db.Database.EnsureCreatedAsync();

        await SeedData.InitializeAsync(db);
        await SeedData.InitializeAsync(db); // idempotent

        Assert.Equal(10, await db.Requests.CountAsync());
        Assert.Equal(8, await db.WorkUpdates.CountAsync()); // 5 original + 3 assistant demo notes
        Assert.True(await db.KnowledgeEntries.CountAsync() >= 8);
        Assert.Equal(6, await db.Users.CountAsync());
        Assert.Equal(3, await db.Categories.CountAsync());
        Assert.Equal(5, await db.TechnicianCategories.CountAsync());
        Assert.Contains(await db.WorkUpdates.ToListAsync(), u => u.Note == SeedData.PromptInjectionNote); // prompt-injection test data is present
        Assert.All(await db.WorkUpdates.ToListAsync(), update => Assert.NotEqual(Guid.Empty, update.RequestId));
    }
}
