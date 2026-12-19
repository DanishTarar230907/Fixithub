using System.Security.Claims;
using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

/// <summary>FixItHub Assistant API. Every action is scoped to the signed-in user; ownership is rechecked in the service on each call.</summary>
[ApiController, Authorize, Route("api/assistant")]
public sealed class AssistantController(IAssistantService assistant) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private UserRole Role => Enum.Parse<UserRole>(User.FindFirstValue(ClaimTypes.Role)!);

    [HttpGet("conversations")] public async Task<IActionResult> List(CancellationToken ct) => Ok(await assistant.ListConversationsAsync(UserId, ct));
    [HttpPost("conversations")] public async Task<IActionResult> Create(CancellationToken ct) => Ok(await assistant.CreateConversationAsync(UserId, ct));
    [HttpGet("conversations/{id:guid}")] public async Task<IActionResult> Get(Guid id, CancellationToken ct) => Ok(await assistant.GetConversationAsync(UserId, id, ct));
    [HttpDelete("conversations/{id:guid}")] public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await assistant.DeleteConversationAsync(UserId, id, ct); return NoContent(); }
    [HttpPost("conversations/{id:guid}/messages")] public async Task<IActionResult> Ask(Guid id, AskRequest request, CancellationToken ct) => Ok(await assistant.AskAsync(UserId, Role, id, request, ct));
    /// <summary>Follows a citation. Access to the underlying record is checked again at this moment, not when the answer was written.</summary>
    [HttpGet("sources")] public async Task<IActionResult> Source([FromQuery] string id, CancellationToken ct) => Ok(await assistant.GetSourceAsync(UserId, Role, id, ct));
}
