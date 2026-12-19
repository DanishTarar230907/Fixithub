using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Infrastructure.Repositories;

public sealed class RequestRepository(FixItHubDbContext db) : IRequestRepository
{
    public async Task<IReadOnlyList<RequestSummaryDto>> ListAsync(Guid userId, UserRole role, string? search, RequestStatus? status, Guid? categoryId, Priority? priority, CancellationToken ct)
    {
        // One SQL statement for the whole list: the DTO projection joins Category/Technician, so there is no N+1.
        var query = db.Requests.AsNoTracking().AsQueryable();
        query = role switch { UserRole.Resident => query.Where(x => x.ResidentId == userId), UserRole.Technician => query.Where(x => x.TechnicianId == userId), _ => query };
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Title.Contains(search) || x.Location.Contains(search) || x.Category.Name.Contains(search));
        if (status.HasValue) query = query.Where(x => x.Status == status);
        if (categoryId.HasValue) query = query.Where(x => x.CategoryId == categoryId);
        if (priority.HasValue) query = query.Where(x => x.Priority == priority);
        return await query.OrderByDescending(x => x.SubmittedAtUtc)
            .Select(x => new RequestSummaryDto(x.Id, x.Title, x.Location, x.Category.Name, x.Priority, x.Status, x.SubmittedAtUtc, x.Technician == null ? null : x.Technician.DisplayName))
            .ToListAsync(ct);
    }

    public async Task<RequestDetailDto?> GetDetailAsync(Guid id, Guid userId, UserRole role, CancellationToken ct)
    {
        // Eager loading with Include/ThenInclude: request + category + people + work updates + each update's author.
        var x = await db.Requests.AsNoTracking().Include(x => x.Category).Include(x => x.Resident).Include(x => x.Technician)
            .Include(x => x.WorkUpdates).ThenInclude(x => x.Author).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (x is null || role == UserRole.Resident && x.ResidentId != userId || role == UserRole.Technician && x.TechnicianId != userId) return null;
        var updates = x.WorkUpdates.OrderBy(u => u.CreatedAtUtc).Select(u => new WorkUpdateDto(u.Id, u.RequestId, u.Author.DisplayName, u.Note, u.MinutesSpent, u.CreatedAtUtc)).ToList();
        return new RequestDetailDto(x.Id, x.Title, x.Description, x.Location, new CategoryDto(x.Category.Id, x.Category.Name, x.Category.Description, x.Category.IsActive), x.Priority, x.Status, x.SubmittedAtUtc, x.Resident.DisplayName, x.Technician?.DisplayName, updates, updates.Sum(u => u.MinutesSpent));
    }

    public Task<MaintenanceRequest?> FindAsync(Guid id, CancellationToken ct) => db.Requests.SingleOrDefaultAsync(x => x.Id == id, ct);
    public async Task AddAsync(MaintenanceRequest request, CancellationToken ct) => await db.Requests.AddAsync(request, ct);
    public async Task AddWorkUpdateAsync(WorkUpdate update, CancellationToken ct) => await db.WorkUpdates.AddAsync(update, ct);

    public async Task<ReportDto> BuildReportAsync(CancellationToken ct)
    {
        var status = await db.Requests.AsNoTracking().GroupBy(x => x.Status).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var category = await db.Requests.AsNoTracking().GroupBy(x => x.Category.Name).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var completed = await db.Requests.AsNoTracking().Where(x => x.Status == RequestStatus.Completed && x.TechnicianId != null).GroupBy(x => x.Technician!.DisplayName).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var minutes = await db.WorkUpdates.AsNoTracking().SumAsync(x => (int?)x.MinutesSpent, ct) ?? 0;
        return new ReportDto(status.ToDictionary(x => x.Key.ToString(), x => x.Count), category.ToDictionary(x => x.Key, x => x.Count), completed.ToDictionary(x => x.Key, x => x.Count), minutes);
    }
}

public sealed class CategoryRepository(FixItHubDbContext db) : ICategoryRepository
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(bool activeOnly, CancellationToken ct) =>
        await db.Categories.AsNoTracking().Where(x => !activeOnly || x.IsActive).OrderBy(x => x.Name).Select(x => new CategoryDto(x.Id, x.Name, x.Description, x.IsActive)).ToListAsync(ct);
    public Task<ServiceCategory?> FindAsync(Guid id, CancellationToken ct) => db.Categories.SingleOrDefaultAsync(x => x.Id == id, ct);
    public Task<ServiceCategory?> FindActiveAsync(Guid id, CancellationToken ct) => db.Categories.SingleOrDefaultAsync(x => x.Id == id && x.IsActive, ct);
    public Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken ct) =>
        db.Categories.AnyAsync(x => x.Name.ToLower() == name.ToLower() && (exceptId == null || x.Id != exceptId), ct);
    public Task<bool> HasRequestsAsync(Guid id, CancellationToken ct) => db.Requests.AnyAsync(x => x.CategoryId == id, ct);
    public async Task<IReadOnlyList<Guid>> ExistingIdsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var wanted = ids.Distinct().ToList();
        return await db.Categories.Where(x => wanted.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct);
    }
    public async Task AddAsync(ServiceCategory category, CancellationToken ct) => await db.Categories.AddAsync(category, ct);
    public void Remove(ServiceCategory category) => db.Categories.Remove(category);
}

public sealed class TechnicianRepository(FixItHubDbContext db) : ITechnicianRepository
{
    public async Task<IReadOnlyList<TechnicianDto>> SearchAsync(string? search, Guid? categoryId, bool? available, CancellationToken ct)
    {
        var query = db.TechnicianProfiles.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.User.DisplayName.Contains(search));
        if (categoryId.HasValue) query = query.Where(x => x.TechnicianCategories.Any(c => c.CategoryId == categoryId));
        if (available.HasValue) query = query.Where(x => x.IsAvailable == available.Value);
        return await query.OrderBy(x => x.User.DisplayName)
            .Select(x => new TechnicianDto(x.UserId, x.User.DisplayName, x.User.PhoneNumber ?? "", x.IsAvailable, x.TechnicianCategories.Select(c => c.CategoryId).ToList()))
            .ToListAsync(ct);
    }

    public Task<TechnicianDto?> GetDtoAsync(Guid userId, CancellationToken ct) =>
        db.TechnicianProfiles.AsNoTracking().Where(x => x.UserId == userId)
            .Select(x => new TechnicianDto(x.UserId, x.User.DisplayName, x.User.PhoneNumber ?? "", x.IsAvailable, x.TechnicianCategories.Select(c => c.CategoryId).ToList()))
            .SingleOrDefaultAsync(ct);

    public Task<TechnicianProfile?> FindAsync(Guid userId, CancellationToken ct) =>
        db.TechnicianProfiles.Include(x => x.User).Include(x => x.TechnicianCategories).SingleOrDefaultAsync(x => x.UserId == userId, ct);

    public Task<bool> IsEligibleAsync(Guid userId, Guid categoryId, CancellationToken ct) =>
        db.TechnicianProfiles.AnyAsync(t => t.UserId == userId && t.IsAvailable && t.User.Role == UserRole.Technician && t.TechnicianCategories.Any(c => c.CategoryId == categoryId), ct);

    public Task<bool> HasRequestsAsync(Guid userId, CancellationToken ct) => db.Requests.AnyAsync(x => x.TechnicianId == userId, ct);
    public async Task AddAsync(TechnicianProfile profile, CancellationToken ct) => await db.TechnicianProfiles.AddAsync(profile, ct);
    public void Remove(TechnicianProfile profile) => db.TechnicianProfiles.Remove(profile);
}

public sealed class RefreshTokenRepository(FixItHubDbContext db) : IRefreshTokenRepository
{
    public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct) => db.RefreshTokens.Include(x => x.User).SingleOrDefaultAsync(x => x.TokenHash == tokenHash, ct);
    public async Task AddAsync(RefreshToken token, CancellationToken ct) => await db.RefreshTokens.AddAsync(token, ct);
    public async Task RemoveForUserAsync(Guid userId, CancellationToken ct) => db.RefreshTokens.RemoveRange(await db.RefreshTokens.Where(x => x.UserId == userId).ToListAsync(ct));
}

public sealed class ProcessedOperationRepository(FixItHubDbContext db) : IProcessedOperationRepository
{
    public Task<ProcessedOperation?> FindAsync(Guid operationId, CancellationToken ct) => db.ProcessedOperations.AsNoTracking().SingleOrDefaultAsync(x => x.OperationId == operationId, ct);
    public async Task AddAsync(ProcessedOperation operation, CancellationToken ct) => await db.ProcessedOperations.AddAsync(operation, ct);
}
