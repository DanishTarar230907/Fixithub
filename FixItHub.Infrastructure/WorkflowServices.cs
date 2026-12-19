using FixItHub.Application;
using FixItHub.Domain;

namespace FixItHub.Infrastructure;

/// <summary>Request use cases. Depends only on repository/Unit-of-Work abstractions, never on DbContext.</summary>
public sealed class RequestService(IRequestRepository requests, ICategoryRepository categories, ITechnicianRepository technicians, IUnitOfWork unitOfWork) : IRequestReader, IRequestWorkflow
{
    public Task<IReadOnlyList<RequestSummaryDto>> ListAsync(Guid userId, UserRole role, string? search, RequestStatus? status, Guid? categoryId, Priority? priority, CancellationToken ct) =>
        requests.ListAsync(userId, role, search, status, categoryId, priority, ct);

    public Task<RequestDetailDto?> GetAsync(Guid id, Guid userId, UserRole role, CancellationToken ct) => requests.GetDetailAsync(id, userId, role, ct);

    public async Task<RequestDetailDto> CreateAsync(Guid residentId, CreateRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Description) || string.IsNullOrWhiteSpace(request.Location)) throw new AppException("Title, description, and location are required.");
        var category = await categories.FindActiveAsync(request.CategoryId, ct) ?? throw new AppException("Category is missing or inactive.", 400);
        var entity = new MaintenanceRequest { ResidentId = residentId, CategoryId = category.Id, Title = request.Title.Trim(), Description = request.Description.Trim(), Location = request.Location.Trim(), Priority = request.Priority };
        await requests.AddAsync(entity, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return (await requests.GetDetailAsync(entity.Id, residentId, UserRole.Resident, ct))!;
    }

    public async Task AssignAsync(Guid requestId, Guid coordinatorId, Guid technicianId, CancellationToken ct)
    {
        var request = await requests.FindAsync(requestId, ct) ?? throw new AppException("Request not found.", 404);
        if (request.Status is not (RequestStatus.Submitted or RequestStatus.Assigned)) throw new AppException("Only submitted or assigned requests can be assigned.", 409);
        if (!await technicians.IsEligibleAsync(technicianId, request.CategoryId, ct)) throw new AppException("Technician is unavailable or does not have the required skill.", 400);
        request.TechnicianId = technicianId; request.Status = RequestStatus.Assigned;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public Task StartAsync(Guid requestId, Guid technicianId, CancellationToken ct) => TransitionAsync(requestId, technicianId, RequestStatus.Assigned, RequestStatus.InProgress, ct);

    public async Task AddWorkAsync(Guid requestId, Guid technicianId, WorkNoteRequest note, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(note.Note) || note.MinutesSpent < 0) throw new AppException("A note and non-negative minutes are required.");
        var request = await requests.FindAsync(requestId, ct) ?? throw new AppException("Request not found.", 404);
        if (request.TechnicianId != technicianId) throw new AppException("Only the assigned technician may update this request.", 403);
        if (request.Status != RequestStatus.InProgress) throw new AppException("Work updates are allowed only while in progress.", 409);
        await requests.AddWorkUpdateAsync(new WorkUpdate { RequestId = requestId, AuthorId = technicianId, Note = note.Note.Trim(), MinutesSpent = note.MinutesSpent }, ct);
        if (!string.IsNullOrWhiteSpace(note.CompletionSummary)) { request.CompletionSummary = note.CompletionSummary.Trim(); request.Status = RequestStatus.Completed; request.CompletedAtUtc = DateTime.UtcNow; }
        // One Unit-of-Work save: the update, summary, timestamp and status change commit together or not at all.
        await unitOfWork.SaveChangesAsync(ct);
    }

    public Task CancelAsync(Guid requestId, Guid residentId, CancellationToken ct) => TransitionAsync(requestId, residentId, RequestStatus.Submitted, RequestStatus.Cancelled, ct, true);

    private async Task TransitionAsync(Guid requestId, Guid actorId, RequestStatus from, RequestStatus to, CancellationToken ct, bool resident = false)
    {
        var request = await requests.FindAsync(requestId, ct) ?? throw new AppException("Request not found.", 404);
        if ((resident && request.ResidentId != actorId) || (!resident && request.TechnicianId != actorId)) throw new AppException("Forbidden.", 403);
        if (request.Status != from || !RequestRules.CanTransition(from, to)) throw new AppException("Invalid request status transition.", 409);
        request.Status = to;
        await unitOfWork.SaveChangesAsync(ct);
    }
}

public sealed class ReportService(IRequestRepository requests) : IReportReader
{
    public Task<ReportDto> GetAsync(CancellationToken ct) => requests.BuildReportAsync(ct);
}
