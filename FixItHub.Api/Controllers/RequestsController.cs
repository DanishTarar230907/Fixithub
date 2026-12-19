using System.Security.Claims;
using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

[ApiController, Authorize, Route("api/requests")]
public sealed class RequestsController(IRequestReader reader, IRequestWorkflow workflow) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private UserRole Role => Enum.Parse<UserRole>(User.FindFirstValue(ClaimTypes.Role)!);
    [HttpGet] public async Task<IActionResult> List([FromQuery] string? search, [FromQuery] RequestStatus? status, [FromQuery] Guid? categoryId, [FromQuery] Priority? priority, CancellationToken ct) => Ok(await reader.ListAsync(UserId, Role, search, status, categoryId, priority, ct));
    [HttpGet("{id:guid}")] public async Task<IActionResult> Get(Guid id, CancellationToken ct) => (await reader.GetAsync(id, UserId, Role, ct)) is { } result ? Ok(result) : NotFound();
    [Authorize(Roles = "Resident"), HttpPost] public async Task<IActionResult> Create(CreateRequest request, CancellationToken ct) => Ok(await workflow.CreateAsync(UserId, request, ct));
    [Authorize(Roles = "Coordinator"), HttpPost("{id:guid}/assign")] public async Task<IActionResult> Assign(Guid id, AssignRequest request, CancellationToken ct) { await workflow.AssignAsync(id, UserId, request.TechnicianId, ct); return NoContent(); }
    [Authorize(Roles = "Technician"), HttpPost("{id:guid}/start")] public async Task<IActionResult> Start(Guid id, CancellationToken ct) { await workflow.StartAsync(id, UserId, ct); return NoContent(); }
    [Authorize(Roles = "Technician"), HttpPost("{id:guid}/work")] public async Task<IActionResult> Work(Guid id, WorkNoteRequest request, CancellationToken ct) { await workflow.AddWorkAsync(id, UserId, request, ct); return NoContent(); }
    [Authorize(Roles = "Resident"), HttpPost("{id:guid}/cancel")] public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) { await workflow.CancelAsync(id, UserId, ct); return NoContent(); }
}
