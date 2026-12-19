using FixItHub.Application;
using FixItHub.Domain;
using FixItHub.Infrastructure.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace FixItHub.Tests;

/// <summary>Module 2 (server side): IMemoryCache catalogue, Redis summary, invalidation after commit, Redis fallback.</summary>
public sealed class ServerCacheTests
{
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly MemoryCache memory = new(new MemoryCacheOptions());
    private readonly IDistributedCache redis = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
    private readonly CacheMetrics metrics = new();
    private readonly Mock<ICategoryService> categories = new();
    private readonly Mock<IReportReader> reports = new();
    private static readonly IReadOnlyList<CategoryDto> Catalogue = [new(Guid.NewGuid(), "Plumbing", "Water", true)];
    private static readonly ReportDto Summary = new(new Dictionary<string, int> { ["Submitted"] = 3 }, new Dictionary<string, int>(), new Dictionary<string, int>(), 120);

    private ServerCacheInvalidator Invalidator(IDistributedCache? distributed = null) => new(memory, distributed ?? redis, metrics, NullLogger<ServerCacheInvalidator>.Instance);
    private CachedCategoryService CategoryCache(int seconds = 600) =>
        new(categories.Object, memory, Invalidator(), metrics, Options.Create(new CacheOptions { CategoryCatalogueSeconds = seconds }), clock);
    private CachedReportReader ReportCache(IDistributedCache? distributed = null, int seconds = 60) =>
        new(reports.Object, distributed ?? redis, metrics, Options.Create(new CacheOptions { CoordinatorSummarySeconds = seconds }), NullLogger<CachedReportReader>.Instance);
    private long Count(string counter) => metrics.Snapshot().Counters.GetValueOrDefault(counter);

    public ServerCacheTests()
    {
        categories.Setup(c => c.ListAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(Catalogue);
        reports.Setup(r => r.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Summary);
    }

    [Fact]
    public async Task Category_catalogue_miss_populates_the_cache_and_the_next_read_is_a_hit()
    {
        var service = CategoryCache();
        await service.ListAsync(true, default);
        await service.ListAsync(true, default);

        categories.Verify(c => c.ListAsync(true, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(1, Count(CacheCounters.CategoryMiss));
        Assert.Equal(1, Count(CacheCounters.CategoryHit));
        Assert.Equal(1, Count(CacheCounters.CategoryDbCalls));
    }

    [Fact]
    public async Task Category_catalogue_keys_include_the_scope_so_active_only_and_all_do_not_mix()
    {
        var service = CategoryCache();
        await service.ListAsync(true, default);
        await service.ListAsync(false, default);

        categories.Verify(c => c.ListAsync(true, It.IsAny<CancellationToken>()), Times.Once);
        categories.Verify(c => c.ListAsync(false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Category_catalogue_expires_after_the_configured_period()
    {
        var service = CategoryCache(seconds: 300);
        await service.ListAsync(true, default);
        clock.Advance(TimeSpan.FromSeconds(299));
        await service.ListAsync(true, default);   // still fresh
        clock.Advance(TimeSpan.FromSeconds(2));
        await service.ListAsync(true, default);   // expired -> database again

        categories.Verify(c => c.ListAsync(true, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Category_create_update_and_delete_invalidate_the_catalogue_after_the_database_commit()
    {
        var service = CategoryCache();
        var input = new CategoryInput("Painting", "Walls");
        categories.Setup(c => c.CreateAsync(input, It.IsAny<CancellationToken>())).ReturnsAsync(new CategoryDto(Guid.NewGuid(), "Painting", "Walls", true));

        await service.ListAsync(true, default);
        await service.CreateAsync(input, default);
        await service.ListAsync(true, default);          // miss again
        await service.UpdateAsync(Guid.NewGuid(), input, default);
        await service.ListAsync(true, default);          // miss again
        await service.DeleteAsync(Guid.NewGuid(), default);
        await service.ListAsync(true, default);          // miss again

        categories.Verify(c => c.ListAsync(true, It.IsAny<CancellationToken>()), Times.Exactly(4));
        Assert.Equal(3, Count(CacheCounters.CategoryInvalidated));
    }

    [Fact]
    public async Task A_failed_category_mutation_does_not_invalidate_the_cache()
    {
        var service = CategoryCache();
        categories.Setup(c => c.DeleteAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new AppException("in use", 409));
        await service.ListAsync(true, default);

        await Assert.ThrowsAsync<AppException>(() => service.DeleteAsync(Guid.NewGuid(), default));
        await service.ListAsync(true, default);

        categories.Verify(c => c.ListAsync(true, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(0, Count(CacheCounters.CategoryInvalidated));
    }

    [Fact]
    public async Task Coordinator_summary_hits_redis_after_the_first_database_read()
    {
        var reader = ReportCache();
        var first = await reader.GetAsync(default);
        var second = await reader.GetAsync(default);

        reports.Verify(r => r.GetAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(first.TotalMinutes, second.TotalMinutes);
        Assert.Equal(3, second.ByStatus["Submitted"]);
        Assert.Equal(1, Count(CacheCounters.SummaryMiss));
        Assert.Equal(1, Count(CacheCounters.SummaryHit));
    }

    [Fact]
    public async Task Coordinator_summary_is_stored_with_the_configured_expiry()
    {
        var distributed = new Mock<IDistributedCache>();
        distributed.Setup(d => d.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((byte[]?)null);

        await ReportCache(distributed.Object, seconds: 45).GetAsync(default);

        distributed.Verify(d => d.SetAsync(ServerCacheInvalidator.CoordinatorSummaryKey, It.IsAny<byte[]>(),
            It.Is<DistributedCacheEntryOptions>(o => o.AbsoluteExpirationRelativeToNow == TimeSpan.FromSeconds(45)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Redis_failure_falls_back_to_the_database_and_is_reported_in_diagnostics()
    {
        var broken = new Mock<IDistributedCache>();
        broken.Setup(d => d.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("redis down"));
        broken.Setup(d => d.SetAsync(It.IsAny<string>(), It.IsAny<byte[]>(), It.IsAny<DistributedCacheEntryOptions>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("redis down"));

        var result = await ReportCache(broken.Object).GetAsync(default);

        Assert.Equal(3, result.ByStatus["Submitted"]);                 // authorized summary still served
        reports.Verify(r => r.GetAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(1, Count(CacheCounters.RedisFailure));            // failure surfaced
        Assert.Equal(1, Count(CacheCounters.SummaryDbCalls));
    }

    [Fact]
    public async Task Redis_failure_while_invalidating_does_not_fail_the_committed_business_operation()
    {
        var broken = new Mock<IDistributedCache>();
        broken.Setup(d => d.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("redis down"));

        await Invalidator(broken.Object).InvalidateSummaryAsync();

        Assert.Equal(1, Count(CacheCounters.RedisFailure));
    }

    [Fact]
    public async Task Request_mutations_invalidate_the_summary_only_after_the_inner_use_case_has_committed()
    {
        var inner = new Mock<IRequestWorkflow>(MockBehavior.Strict);
        var invalidator = new Mock<IServerCacheInvalidator>(MockBehavior.Strict);
        var sequence = new MockSequence();
        var request = Guid.NewGuid();
        inner.InSequence(sequence).Setup(w => w.AssignAsync(request, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        invalidator.InSequence(sequence).Setup(i => i.InvalidateSummaryAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        inner.InSequence(sequence).Setup(w => w.StartAsync(request, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        invalidator.InSequence(sequence).Setup(i => i.InvalidateSummaryAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var workflow = new InvalidatingRequestWorkflow(inner.Object, invalidator.Object);

        await workflow.AssignAsync(request, Guid.NewGuid(), Guid.NewGuid(), default);
        await workflow.StartAsync(request, Guid.NewGuid(), default);

        invalidator.Verify(i => i.InvalidateSummaryAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task A_rejected_status_change_leaves_the_summary_cache_untouched()
    {
        var inner = new Mock<IRequestWorkflow>();
        inner.Setup(w => w.CancelAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new AppException("Invalid request status transition.", 409));
        var invalidator = new Mock<IServerCacheInvalidator>();

        await Assert.ThrowsAsync<AppException>(() => new InvalidatingRequestWorkflow(inner.Object, invalidator.Object).CancelAsync(Guid.NewGuid(), Guid.NewGuid(), default));

        invalidator.Verify(i => i.InvalidateSummaryAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Replayed_offline_operations_invalidate_after_the_sync_transaction_commits_but_conflicts_do_not()
    {
        var inner = new Mock<ISyncService>();
        var invalidator = new Mock<IServerCacheInvalidator>();
        var op = new OperationEnvelope(Guid.NewGuid(), "TechnicianWorkNote", System.Text.Json.JsonSerializer.SerializeToElement(new { }));
        inner.SetupSequence(s => s.ReplayAsync(It.IsAny<Guid>(), op, It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ReplayOutcome(true, op.Payload)).ReturnsAsync(new ReplayOutcome(false, op.Payload));
        var sync = new InvalidatingSyncService(inner.Object, invalidator.Object);

        await sync.ReplayAsync(Guid.NewGuid(), op, default);
        await sync.ReplayAsync(Guid.NewGuid(), op, default);

        invalidator.Verify(i => i.InvalidateSummaryAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
