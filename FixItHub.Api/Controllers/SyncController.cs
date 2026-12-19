using System.Security.Claims;
using FixItHub.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

[ApiController, Authorize, Route("api/sync")]
public sealed class SyncController(ISyncService sync) : ControllerBase
{
    [HttpPost("operations")]
    public async Task<IActionResult> Replay(OperationEnvelope operation, CancellationToken ct)
    {
        var owner = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var outcome = await sync.ReplayAsync(owner, operation, ct);
        return outcome.Accepted ? Ok(outcome.Body) : Conflict(outcome.Body);
    }
}
