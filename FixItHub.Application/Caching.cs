namespace FixItHub.Application;

/// <summary>Server cache lifetimes (bound from configuration section "Cache"). Defaults are documented in the README.</summary>
public sealed class CacheOptions
{
    public const string Section = "Cache";
    /// <summary>IMemoryCache: service-category catalogue. Rarely changes and is invalidated on every category mutation.</summary>
    public int CategoryCatalogueSeconds { get; set; } = 600;
    /// <summary>Redis: Coordinator summary report. Short because it aggregates fast-changing request data.</summary>
    public int CoordinatorSummarySeconds { get; set; } = 60;
}

/// <summary>Drops cached server data after a database commit.</summary>
public interface IServerCacheInvalidator
{
    Task InvalidateCategoriesAsync(CancellationToken cancellationToken = default);
    Task InvalidateSummaryAsync(CancellationToken cancellationToken = default);
}

public sealed record CacheMetricsSnapshot(IReadOnlyDictionary<string, long> Counters);

/// <summary>Counts cache hits/misses/invalidations/fallbacks and database calls so cache behaviour can be demonstrated.</summary>
public interface ICacheMetrics
{
    void Increment(string counter);
    CacheMetricsSnapshot Snapshot();
    void Reset();
}

public static class CacheCounters
{
    public const string CategoryHit = "categories.hit";
    public const string CategoryMiss = "categories.miss";
    public const string CategoryDbCalls = "categories.db";
    public const string CategoryInvalidated = "categories.invalidated";
    public const string SummaryHit = "summary.hit";
    public const string SummaryMiss = "summary.miss";
    public const string SummaryDbCalls = "summary.db";
    public const string SummaryInvalidated = "summary.invalidated";
    public const string RedisFailure = "redis.failure";
}
