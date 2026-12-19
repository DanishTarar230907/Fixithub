using System.Security.Claims;
using System.Text.Json;
using FixItHub.Api.Controllers;
using FixItHub.Application;
using FixItHub.Domain;
using FixItHub.Infrastructure;
using FixItHub.Infrastructure.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Tests;

/// <summary>Real controller + real workflow service + SQLite: idempotent replay, cross-user ids and stale-note conflicts.</summary>
public sealed class SyncControllerTests : IAsyncLifetime
{
    private SqliteConnection connection = null!;
    private FixItHubDbContext db = null!;
    private RequestService workflow = null!;
    private SyncService sync = null!;
    private ApplicationUser resident1 = null!, resident2 = null!, coordinator = null!, technician = null!, otherTechnician = null!;
    private ServiceCategory category = null!;

    public async Task InitializeAsync()
    {
        connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        db = new FixItHubDbContext(new DbContextOptionsBuilder<FixItHubDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await SeedData.InitializeAsync(db);
        var requestRepository = new RequestRepository(db);
        workflow = new RequestService(requestRepository, new CategoryRepository(db), new TechnicianRepository(db), db);
        sync = new SyncService(new ProcessedOperationRepository(db), requestRepository, workflow, db);

        var residents = await db.Users.Where(x => x.Role == UserRole.Resident).OrderBy(x => x.Email).ToListAsync();
        (resident1, resident2) = (residents[0], residents[1]);
        coordinator = await db.Users.FirstAsync(x => x.Role == UserRole.Coordinator);

        // A category with two eligible technicians, so "not the assigned technician" can be tested.
        var categoryId = (await db.TechnicianCategories.GroupBy(x => x.CategoryId).Where(g => g.Count() >= 2).Select(g => g.Key).ToListAsync()).First();
        category = await db.Categories.SingleAsync(x => x.Id == categoryId);
        var eligible = await db.TechnicianCategories.Where(x => x.CategoryId == categoryId).Select(x => x.Technician.User).ToListAsync();
        (technician, otherTechnician) = (eligible[0], eligible[1]);
    }

    public async Task DisposeAsync()
    {
        await db.DisposeAsync();
        await connection.DisposeAsync();
    }

    private SyncController As(ApplicationUser user) => new(sync)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "test"))
            }
        }
    };

    private static OperationEnvelope Op(string type, object payload) => new(Guid.NewGuid(), type, JsonSerializer.SerializeToElement(payload));

    private object Draft(string title) => new { Title = title, Description = "d", Location = "l", CategoryId = category.Id, Priority = 1 };

    /// <summary>A request assigned to <see cref="technician"/> and already started.</summary>
    private async Task<Guid> InProgressRequestAsync()
    {
        var created = await workflow.CreateAsync(resident1.Id, new CreateRequest("Leak", "d", "Block A", category.Id, Priority.Normal), default);
        await workflow.AssignAsync(created.Id, coordinator.Id, technician.Id, default);
        await workflow.StartAsync(created.Id, technician.Id, default);
        return created.Id;
    }

    /// <summary>Shaped like the MAUI client's queued note: both spellings of the id, because the stale check reads "requestId" and the note record binds "RequestId".</summary>
    private static Dictionary<string, object?> Note(Guid requestId, string note, int minutes = 10, string? summary = null) =>
        new() { ["requestId"] = requestId, ["RequestId"] = requestId, ["Note"] = note, ["MinutesSpent"] = minutes, ["CompletionSummary"] = summary };

    [Fact]
    public async Task Replaying_the_same_operation_twice_creates_one_request()
    {
        var op = Op("ResidentRequestDraft", Draft("Offline draft"));
        var before = await db.Requests.CountAsync();

        var first = await As(resident1).Replay(op, default);
        var second = await As(resident1).Replay(op, default);

        Assert.IsType<OkObjectResult>(first);
        Assert.IsType<OkObjectResult>(second);
        Assert.Equal(before + 1, await db.Requests.CountAsync());
        Assert.Equal(1, await db.ProcessedOperations.CountAsync(x => x.OperationId == op.OperationId));
    }

    [Fact]
    public async Task An_operation_id_already_used_by_another_user_is_rejected_without_side_effects()
    {
        var op = Op("ResidentRequestDraft", Draft("Mine"));
        await As(resident1).Replay(op, default);
        var requestsOfResident2 = await db.Requests.CountAsync(x => x.ResidentId == resident2.Id);

        var result = await As(resident2).Replay(op, default);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(requestsOfResident2, await db.Requests.CountAsync(x => x.ResidentId == resident2.Id));
        Assert.Equal(resident1.Id, (await db.ProcessedOperations.SingleAsync(x => x.OperationId == op.OperationId)).OwnerUserId);
    }

    [Fact]
    public async Task A_note_is_applied_when_the_request_is_in_progress_for_that_technician()
    {
        var id = await InProgressRequestAsync();

        var result = await As(technician).Replay(Op("TechnicianWorkNote", Note(id, "Checked the pipe", 20)), default);

        Assert.IsType<OkObjectResult>(result);
        var updates = await db.WorkUpdates.Where(x => x.RequestId == id).ToListAsync();
        Assert.Single(updates);
        Assert.Equal(20, updates[0].MinutesSpent);
    }

    [Fact]
    public async Task A_stale_note_for_a_completed_request_is_a_conflict_and_is_not_applied()
    {
        var id = await InProgressRequestAsync();
        await workflow.AddWorkAsync(id, technician.Id, new WorkNoteRequest("Fixed", 15, "All done"), default); // now Completed
        var updatesBefore = await db.WorkUpdates.CountAsync(x => x.RequestId == id);

        var result = await As(technician).Replay(Op("TechnicianWorkNote", Note(id, "Late note")), default);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(updatesBefore, await db.WorkUpdates.CountAsync(x => x.RequestId == id));
    }

    [Fact]
    public async Task A_note_from_a_technician_who_is_not_assigned_is_a_conflict()
    {
        var id = await InProgressRequestAsync();

        var result = await As(otherTechnician).Replay(Op("TechnicianWorkNote", Note(id, "Not my job")), default);

        Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(0, await db.WorkUpdates.CountAsync(x => x.RequestId == id));
    }

    [Fact]
    public async Task Replaying_a_note_that_completed_the_request_returns_the_recorded_result_and_applies_it_once()
    {
        var id = await InProgressRequestAsync();
        var op = Op("TechnicianWorkNote", Note(id, "Fixed it", 30, "Replaced washer"));

        var first = await As(technician).Replay(op, default);
        var replay = await As(technician).Replay(op, default); // request is Completed now, but this is a replay, not a stale note

        Assert.IsType<OkObjectResult>(first);
        Assert.IsType<OkObjectResult>(replay);
        Assert.Equal(1, await db.WorkUpdates.CountAsync(x => x.RequestId == id));
        Assert.Equal(RequestStatus.Completed, (await db.Requests.AsNoTracking().SingleAsync(x => x.Id == id)).Status);
    }

    [Theory]
    [InlineData("requestId")]
    [InlineData("RequestId")]
    public async Task The_request_id_is_read_whichever_spelling_the_client_uses(string spelling)
    {
        var id = await InProgressRequestAsync();
        var payload = new Dictionary<string, object?> { [spelling] = id, ["Note"] = "Spelling test", ["MinutesSpent"] = 5, ["CompletionSummary"] = null };

        var result = await As(technician).Replay(Op("TechnicianWorkNote", payload), default);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(1, await db.WorkUpdates.CountAsync(x => x.RequestId == id));
    }

    [Fact]
    public async Task A_draft_with_a_wrongly_typed_field_is_a_400_and_writes_nothing()
    {
        var op = Op("ResidentRequestDraft", new { Title = "t", Description = "d", Location = "l", CategoryId = category.Id, Priority = "Low" });
        var before = await db.Requests.CountAsync();

        var ex = await Assert.ThrowsAsync<AppException>(() => As(resident1).Replay(op, default));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(before, await db.Requests.CountAsync());
        Assert.Equal(0, await db.ProcessedOperations.CountAsync(x => x.OperationId == op.OperationId));
    }

    [Fact]
    public async Task A_work_note_with_a_malformed_request_id_is_a_400_and_writes_nothing()
    {
        var op = Op("TechnicianWorkNote", new { RequestId = "not-a-guid", Note = "n", MinutesSpent = 5 });

        var ex = await Assert.ThrowsAsync<AppException>(() => As(technician).Replay(op, default));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(0, await db.ProcessedOperations.CountAsync(x => x.OperationId == op.OperationId));
    }

    [Fact]
    public async Task A_missing_or_non_object_payload_is_a_400()
    {
        var op = new OperationEnvelope(Guid.NewGuid(), "ResidentRequestDraft", default);

        var ex = await Assert.ThrowsAsync<AppException>(() => As(resident1).Replay(op, default));

        Assert.Equal(400, ex.StatusCode);
    }
}
