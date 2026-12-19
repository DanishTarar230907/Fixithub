using System.Collections.Concurrent;
using System.Text.Json;
using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FixItHub.Infrastructure.Caching;

public sealed class CacheMetrics : ICacheMetrics
{
    private readonly ConcurrentDictionary<string, long> counters = new();
    public void Increment(string counter) => counters.AddOrUpdate(counter, 1, (_, v) => v + 1);
    public CacheMetricsSnapshot Snapshot() => new(new SortedDictionary<string, long>(counters));
    public void Reset() => counters.Clear();
}

/// <summary>
/// Singleton holder of cache state shared by the decorators and the invalidator.
/// Category catalogue = IMemoryCache (per API instance); Coordinator summary = Redis through IDistributedCache.
/// </summary>
public sealed class ServerCacheInvalidator(IMemoryCache memory, IDistributedCache distributed, ICacheMetrics metrics, ILogger<ServerCacheInvalidator> logger) : IServerCacheInvalidator
{
    public const string CategoriesKeyPrefix = "categories:";
    public static string CategoryKey(bool activeOnly) => CategoriesKeyPrefix + (activeOnly ? "active" : "all");
    /// <summary>Key includes the authorization scope (the role allowed to see it) so a summary is never served across scopes.</summary>
    public const string CoordinatorSummaryKey = "summary:coordinator:all";

    public Task InvalidateCategoriesAsync(CancellationToken ct = default)
    {
        memory.Remove(CategoryKey(true)); memory.Remove(CategoryKey(false));
        metrics.Increment(CacheCounters.CategoryInvalidated);
        return Task.CompletedTask;
    }

    public async Task InvalidateSummaryAsync(CancellationToken ct = default)
    {
        try { await distributed.RemoveAsync(CoordinatorSummaryKey, ct); metrics.Increment(CacheCounters.SummaryInvalidated); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Redis is a performance aid, never a dependency of the business operation that already committed.
            metrics.Increment(CacheCounters.RedisFailure);
            logger.LogWarning(ex, "Redis unavailable while invalidating the coordinator summary; entries expire by TTL.");
        }
    }
}

/// <summary>IMemoryCache decorator for the category catalogue: miss -> database -> populate; mutations invalidate after commit.</summary>
public sealed class CachedCategoryService(ICategoryService inner, IMemoryCache cache, IServerCacheInvalidator invalidator, ICacheMetrics metrics, IOptions<CacheOptions> options, TimeProvider clock) : ICategoryService
{
    private sealed record Entry(IReadOnlyList<CategoryDto> Value, DateTimeOffset ExpiresAt);

    public async Task<IReadOnlyList<CategoryDto>> ListAsync(bool activeOnly, CancellationToken ct)
    {
        var key = ServerCacheInvalidator.CategoryKey(activeOnly);
        // Expiry is checked against the injected clock (and also set natively) so it is deterministic under test.
        if (cache.TryGetValue(key, out Entry? entry) && entry is not null && entry.ExpiresAt > clock.GetUtcNow())
        {
            metrics.Increment(CacheCounters.CategoryHit);
            return entry.Value;
        }
        metrics.Increment(CacheCounters.CategoryMiss);
        metrics.Increment(CacheCounters.CategoryDbCalls);
        var value = await inner.ListAsync(activeOnly, ct);
        var ttl = TimeSpan.FromSeconds(Math.Max(1, options.Value.CategoryCatalogueSeconds));
        cache.Set(key, new Entry(value, clock.GetUtcNow().Add(ttl)), ttl);
        return value;
    }

    public async Task<CategoryDto> CreateAsync(CategoryInput input, CancellationToken ct) { var r = await inner.CreateAsync(input, ct); await AfterCommitAsync(ct); return r; }
    public async Task UpdateAsync(Guid id, CategoryInput input, CancellationToken ct) { await inner.UpdateAsync(id, input, ct); await AfterCommitAsync(ct); }
    public async Task DeleteAsync(Guid id, CancellationToken ct) { await inner.DeleteAsync(id, ct); await AfterCommitAsync(ct); }

    private async Task AfterCommitAsync(CancellationToken ct)
    {
        await invalidator.InvalidateCategoriesAsync(ct);
        await invalidator.InvalidateSummaryAsync(ct); // reports group by category name
    }
}

/// <summary>Redis decorator for the Coordinator summary. If Redis fails, the authorized summary is read from the database and the failure is reported.</summary>
public sealed class CachedReportReader(IReportReader inner, IDistributedCache cache, ICacheMetrics metrics, IOptions<CacheOptions> options, ILogger<CachedReportReader> logger) : IReportReader
{
    public async Task<ReportDto> GetAsync(CancellationToken ct)
    {
        try
        {
            var bytes = await cache.GetAsync(ServerCacheInvalidator.CoordinatorSummaryKey, ct);
            if (bytes is not null && JsonSerializer.Deserialize<ReportDto>(bytes) is { } cached)
            {
                metrics.Increment(CacheCounters.SummaryHit);
                return cached;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { ReportFailure(ex); return await FromDatabaseAsync(ct); }

        metrics.Increment(CacheCounters.SummaryMiss);
        var fresh = await FromDatabaseAsync(ct);
        try
        {
            await cache.SetAsync(ServerCacheInvalidator.CoordinatorSummaryKey, JsonSerializer.SerializeToUtf8Bytes(fresh),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(Math.Max(1, options.Value.CoordinatorSummarySeconds)) }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { ReportFailure(ex); }
        return fresh;
    }

    private Task<ReportDto> FromDatabaseAsync(CancellationToken ct) { metrics.Increment(CacheCounters.SummaryDbCalls); return inner.GetAsync(ct); }

    private void ReportFailure(Exception ex)
    {
        metrics.Increment(CacheCounters.RedisFailure);
        logger.LogWarning(ex, "Redis unavailable; serving the coordinator summary from the database.");
    }
}

/// <summary>Invalidates dependent summaries after each committed request mutation.</summary>
public sealed class InvalidatingRequestWorkflow(IRequestWorkflow inner, IServerCacheInvalidator invalidator) : IRequestWorkflow
{
    public async Task<RequestDetailDto> CreateAsync(Guid residentId, CreateRequest request, CancellationToken ct) { var r = await inner.CreateAsync(residentId, request, ct); await invalidator.InvalidateSummaryAsync(ct); return r; }
    public async Task AssignAsync(Guid requestId, Guid coordinatorId, Guid technicianId, CancellationToken ct) { await inner.AssignAsync(requestId, coordinatorId, technicianId, ct); await invalidator.InvalidateSummaryAsync(ct); }
    public async Task StartAsync(Guid requestId, Guid technicianId, CancellationToken ct) { await inner.StartAsync(requestId, technicianId, ct); await invalidator.InvalidateSummaryAsync(ct); }
    public async Task AddWorkAsync(Guid requestId, Guid technicianId, WorkNoteRequest note, CancellationToken ct) { await inner.AddWorkAsync(requestId, technicianId, note, ct); await invalidator.InvalidateSummaryAsync(ct); }
    public async Task CancelAsync(Guid requestId, Guid residentId, CancellationToken ct) { await inner.CancelAsync(requestId, residentId, ct); await invalidator.InvalidateSummaryAsync(ct); }
}

/// <summary>Queued offline operations run inside a transaction; invalidate once more after that transaction has committed.</summary>
public sealed class InvalidatingSyncService(ISyncService inner, IServerCacheInvalidator invalidator) : ISyncService
{
    public async Task<ReplayOutcome> ReplayAsync(Guid ownerUserId, OperationEnvelope operation, CancellationToken ct)
    {
        var outcome = await inner.ReplayAsync(ownerUserId, operation, ct);
        if (outcome.Accepted) await invalidator.InvalidateSummaryAsync(ct);
        return outcome;
    }
}
