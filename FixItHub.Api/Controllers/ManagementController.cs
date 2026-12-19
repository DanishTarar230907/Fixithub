using FixItHub.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FixItHub.Api.Controllers;

/// <summary>Coordinator-only management endpoints. Controllers only translate HTTP to use-case calls; the rules live in the services.</summary>
[ApiController, Authorize(Roles = "Coordinator"), Route("api/management")]
public sealed class ManagementController(ICategoryService categories, ITechnicianService technicians, IReportReader reports) : ControllerBase
{
    [HttpGet("categories")]
    public async Task<IActionResult> Categories(CancellationToken ct) => Ok(await categories.ListAsync(activeOnly: false, ct));

    [HttpPost("categories")]
    public async Task<IActionResult> AddCategory(CategoryInput input, CancellationToken ct) => Ok(await categories.CreateAsync(input, ct));

    [HttpPut("categories/{id:guid}")]
    public async Task<IActionResult> UpdateCategory(Guid id, CategoryInput input, CancellationToken ct) { await categories.UpdateAsync(id, input, ct); return NoContent(); }

    [HttpDelete("categories/{id:guid}")]
    public async Task<IActionResult> DeleteCategory(Guid id, CancellationToken ct) { await categories.DeleteAsync(id, ct); return NoContent(); }

    [HttpGet("technicians")]
    public async Task<IActionResult> Technicians([FromQuery] string? search, [FromQuery] Guid? categoryId, [FromQuery] bool? available, CancellationToken ct) =>
        Ok(await technicians.SearchAsync(search, categoryId, available, ct));

    [HttpPost("technicians")]
    public async Task<IActionResult> CreateTechnician(TechnicianCreateRequest input, CancellationToken ct) => Ok(await technicians.CreateAsync(input, ct));

    [HttpPut("technicians/{id:guid}")]
    public async Task<IActionResult> UpdateTechnician(Guid id, TechnicianUpdateRequest input, CancellationToken ct) { await technicians.UpdateAsync(id, input, ct); return NoContent(); }

    [HttpDelete("technicians/{id:guid}")]
    public async Task<IActionResult> DeleteTechnician(Guid id, CancellationToken ct) { await technicians.DeleteAsync(id, ct); return NoContent(); }

    [HttpGet("reports")]
    public async Task<IActionResult> Reports(CancellationToken ct) => Ok(await reports.GetAsync(ct));
}
