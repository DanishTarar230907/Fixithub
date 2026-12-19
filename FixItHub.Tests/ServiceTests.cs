using FixItHub.Application;
using FixItHub.Domain;
using FixItHub.Infrastructure;
using FixItHub.Infrastructure.Repositories;
using MauiApp3.Services;
using FixItHub.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Tests;

public sealed class ServiceTests : IAsyncLifetime
{
    private SqliteConnection connection = null!;
    private FixItHubDbContext db = null!;

    public async Task InitializeAsync()
    {
        connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        db = new FixItHubDbContext(new DbContextOptionsBuilder<FixItHubDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await SeedData.InitializeAsync(db);
    }

    public async Task DisposeAsync() { await db.DisposeAsync(); await connection.DisposeAsync(); }

    [Fact]
    public async Task Seed_creates_identity_roles_user_role_links_and_technician_profiles()
    {
        Assert.Equal(3, await db.Roles.CountAsync());
        Assert.Equal(6, await db.UserRoles.CountAsync());
        Assert.Equal(2, await db.TechnicianProfiles.CountAsync());
        var coordinator = await db.Users.SingleAsync(x => x.Email == "coordinator@fixithub.local");
        Assert.NotNull(coordinator.NormalizedEmail);
        Assert.NotEqual("Pass123!", coordinator.PasswordHash); // stored hashed by Identity's PasswordHasher
    }

    [Fact]
    public async Task A_category_used_by_a_request_cannot_be_deleted_but_an_unused_one_can()
    {
        var service = new CategoryService(new CategoryRepository(db), db);
        var used = await db.Categories.FirstAsync(x => x.Requests.Any());
        var error = await Assert.ThrowsAsync<AppException>(() => service.DeleteAsync(used.Id, default));
        Assert.Equal(409, error.StatusCode);

        var created = await service.CreateAsync(new CategoryInput("Painting", "Walls", true), default);
        await service.DeleteAsync(created.Id, default);
        Assert.False(await db.Categories.AnyAsync(x => x.Id == created.Id));
    }

    [Fact]
    public async Task Category_names_are_unique_ignoring_case()
    {
        var service = new CategoryService(new CategoryRepository(db), db);
        var error = await Assert.ThrowsAsync<AppException>(() => service.CreateAsync(new CategoryInput("plumbing", "dup", true), default));
        Assert.Equal(400, error.StatusCode);
    }

    [Fact]
    public async Task Technician_eligibility_needs_the_skill_and_availability()
    {
        var repository = new TechnicianRepository(db);
        var tech2 = await db.Users.SingleAsync(x => x.Email == "tech2@fixithub.local");
        var plumbing = await db.Categories.SingleAsync(x => x.Name == "Plumbing");
        var electrical = await db.Categories.SingleAsync(x => x.Name == "Electrical");
        Assert.False(await repository.IsEligibleAsync(tech2.Id, plumbing.Id, default)); // tech2 has no plumbing skill
        Assert.True(await repository.IsEligibleAsync(tech2.Id, electrical.Id, default));

        (await db.TechnicianProfiles.SingleAsync(x => x.UserId == tech2.Id)).IsAvailable = false;
        await db.SaveChangesAsync();
        Assert.False(await repository.IsEligibleAsync(tech2.Id, electrical.Id, default));
    }

    [Fact]
    public async Task Technician_search_filters_run_in_the_query()
    {
        var repository = new TechnicianRepository(db);
        var plumbing = await db.Categories.SingleAsync(x => x.Name == "Plumbing");
        Assert.Single(await repository.SearchAsync(null, plumbing.Id, null, default));
        Assert.Single(await repository.SearchAsync("Bil", null, null, default));
        Assert.Equal(2, (await repository.SearchAsync(null, null, true, default)).Count);
        Assert.Empty(await repository.SearchAsync(null, null, false, default));
    }

    [Fact]
    public async Task Updating_technician_skills_adds_and_removes_pairs_without_duplicates()
    {
        var service = new TechnicianService(new TechnicianRepository(db), new CategoryRepository(db), new RefreshTokenRepository(db), null!, db);
        var tech1 = await db.Users.SingleAsync(x => x.Email == "tech1@fixithub.local");
        var plumbing = await db.Categories.SingleAsync(x => x.Name == "Plumbing");
        await service.UpdateAsync(tech1.Id, new TechnicianUpdateRequest("Ayesha", "555", false, [plumbing.Id]), default);
        Assert.Equal([plumbing.Id], await db.TechnicianCategories.Where(x => x.TechnicianId == tech1.Id).Select(x => x.CategoryId).ToListAsync());
        Assert.False((await db.TechnicianProfiles.SingleAsync(x => x.UserId == tech1.Id)).IsAvailable);
    }

    [Fact]
    public async Task Debouncer_only_runs_the_latest_call_and_cancels_the_older_one()
    {
        using var debouncer = new Debouncer();
        var ran = new List<string>();
        var first = debouncer.RunAsync(async ct => { await Task.Delay(50, ct); ran.Add("first"); }, 40);
        await Task.Delay(10);
        var second = debouncer.RunAsync(ct => { ran.Add("second"); return Task.CompletedTask; }, 40);
        await Task.WhenAll(first, second);
        Assert.Equal(["second"], ran);
    }
}
