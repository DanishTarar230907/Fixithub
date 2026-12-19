using FixItHub.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

/// <summary>Read-only list of active service categories, available to every signed-in role (residents need it to file a request).</summary>
[ApiController, Authorize, Route("api/categories")]
public sealed class CategoriesController(ICategoryService categories) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(await categories.ListAsync(activeOnly: true, ct));
}
