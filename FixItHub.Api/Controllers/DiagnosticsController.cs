using FixItHub.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

/// <summary>Cache counters (hits, misses, database calls, Redis failures) used as evidence in the caching demonstration.</summary>
[ApiController, Authorize(Roles = "Coordinator"), Route("api/diagnostics")]
public sealed class DiagnosticsController(ICacheMetrics metrics) : ControllerBase
{
    [HttpGet("cache")] public IActionResult Get() => Ok(metrics.Snapshot().Counters);
    [HttpPost("cache/reset")] public IActionResult Reset() { metrics.Reset(); return NoContent(); }
}
