using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FixItHub.Api;

/// <summary>Reports Redis as Degraded (not Unhealthy): the API keeps serving from the database when Redis is down.</summary>
public sealed class RedisHealthCheck(IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try { await cache.GetAsync("health-probe", ct); return HealthCheckResult.Healthy("Redis reachable"); }
        catch (Exception ex) { return HealthCheckResult.Degraded("Redis unreachable; database fallback active", ex); }
    }
}
