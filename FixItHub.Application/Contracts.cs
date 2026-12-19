using System.Text.Json;
using FixItHub.Domain;

namespace FixItHub.Application;

public sealed record RegisterRequest
{
    public RegisterRequest() { }
    public RegisterRequest(string email, string password, string displayName) => (Email, Password, DisplayName) = (email, password, displayName);
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string DisplayName { get; set; } = "";
}
public sealed class LoginRequest
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
}
public sealed record TokenResponse(string AccessToken, string RefreshToken, DateTime ExpiresAtUtc, string UserId, string Role, string DisplayName);
public sealed record RefreshRequest(string RefreshToken);
public sealed record CategoryDto(Guid Id, string Name, string Description, bool IsActive);
public sealed record TechnicianDto(Guid Id, string DisplayName, string PhoneNumber, bool IsAvailable, IReadOnlyList<Guid> CategoryIds);
public sealed record RequestSummaryDto(Guid Id, string Title, string Location, string Category, Priority Priority, RequestStatus Status, DateTime SubmittedAtUtc, string? TechnicianName);
public sealed record WorkUpdateDto(Guid Id, Guid RequestId, string AuthorName, string Note, int MinutesSpent, DateTime CreatedAtUtc);
public sealed record RequestDetailDto(Guid Id, string Title, string Description, string Location, CategoryDto Category, Priority Priority, RequestStatus Status, DateTime SubmittedAtUtc, string? ResidentName, string? TechnicianName, IReadOnlyList<WorkUpdateDto> Updates, int TotalMinutes);
public sealed record CreateRequest
{
    public CreateRequest() { }
    public CreateRequest(string title, string description, string location, Guid categoryId, Priority priority) => (Title, Description, Location, CategoryId, Priority) = (title, description, location, categoryId, priority);
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public Guid CategoryId { get; set; }
    public Priority Priority { get; set; }
}
public sealed record AssignRequest(Guid TechnicianId);
public sealed record WorkNoteRequest(string Note, int MinutesSpent, string? CompletionSummary = null);
public sealed record ReportDto(IReadOnlyDictionary<string, int> ByStatus, IReadOnlyDictionary<string, int> ByCategory, IReadOnlyDictionary<string, int> CompletedByTechnician, int TotalMinutes);

public interface IAuthService
{
    Task<TokenResponse?> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken);
    Task<TokenResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<TokenResponse?> RefreshAsync(string token, CancellationToken cancellationToken);
    Task LogoutAsync(string token, CancellationToken cancellationToken);
}

public interface IRequestReader
{
    Task<IReadOnlyList<RequestSummaryDto>> ListAsync(Guid userId, UserRole role, string? search, RequestStatus? status, Guid? categoryId, Priority? priority, CancellationToken cancellationToken);
    Task<RequestDetailDto?> GetAsync(Guid id, Guid userId, UserRole role, CancellationToken cancellationToken);
}

public interface IRequestWorkflow
{
    Task<RequestDetailDto> CreateAsync(Guid residentId, CreateRequest request, CancellationToken cancellationToken);
    Task AssignAsync(Guid requestId, Guid coordinatorId, Guid technicianId, CancellationToken cancellationToken);
    Task StartAsync(Guid requestId, Guid technicianId, CancellationToken cancellationToken);
    Task AddWorkAsync(Guid requestId, Guid technicianId, WorkNoteRequest note, CancellationToken cancellationToken);
    Task CancelAsync(Guid requestId, Guid residentId, CancellationToken cancellationToken);
}


// ---- Management / sync DTOs ----
public sealed record CategoryInput(string Name, string? Description, bool IsActive = true);
public sealed record TechnicianUpdateRequest(string DisplayName, string? PhoneNumber, bool IsAvailable, IReadOnlyList<Guid> CategoryIds);
public sealed record TechnicianCreateRequest(string DisplayName, string Email, string Password, string? PhoneNumber, bool IsAvailable, IReadOnlyList<Guid> CategoryIds);
public sealed record OperationEnvelope(Guid OperationId, string OperationType, JsonElement Payload);
public sealed record QueuedWorkNote(Guid RequestId, string Note, int MinutesSpent, string? CompletionSummary);
/// <summary>Outcome of replaying one queued operation. <see cref="Accepted"/> false means a conflict the client must keep for review.</summary>
public sealed record ReplayOutcome(bool Accepted, JsonElement Body);

// ---- Use-case interfaces (implemented in Infrastructure) ----
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
    /// <summary>Runs several saves as one database transaction; rolls back if <paramref name="work"/> throws.</summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken);
}

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> ListAsync(bool activeOnly, CancellationToken cancellationToken);
    Task<CategoryDto> CreateAsync(CategoryInput input, CancellationToken cancellationToken);
    Task UpdateAsync(Guid id, CategoryInput input, CancellationToken cancellationToken);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public interface ITechnicianService
{
    Task<IReadOnlyList<TechnicianDto>> SearchAsync(string? search, Guid? categoryId, bool? available, CancellationToken cancellationToken);
    Task<TechnicianDto> CreateAsync(TechnicianCreateRequest input, CancellationToken cancellationToken);
    Task UpdateAsync(Guid id, TechnicianUpdateRequest input, CancellationToken cancellationToken);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken);
}

public interface IReportReader { Task<ReportDto> GetAsync(CancellationToken cancellationToken); }

public interface ISyncService { Task<ReplayOutcome> ReplayAsync(Guid ownerUserId, OperationEnvelope operation, CancellationToken cancellationToken); }

// ---- Repositories (data-access abstractions; they never call SaveChanges - the Unit of Work does) ----
public interface IRequestRepository
{
    Task<IReadOnlyList<RequestSummaryDto>> ListAsync(Guid userId, UserRole role, string? search, RequestStatus? status, Guid? categoryId, Priority? priority, CancellationToken cancellationToken);
    Task<RequestDetailDto?> GetDetailAsync(Guid id, Guid userId, UserRole role, CancellationToken cancellationToken);
    Task<MaintenanceRequest?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task AddAsync(MaintenanceRequest request, CancellationToken cancellationToken);
    Task AddWorkUpdateAsync(WorkUpdate update, CancellationToken cancellationToken);
    Task<ReportDto> BuildReportAsync(CancellationToken cancellationToken);
}

public interface ICategoryRepository
{
    Task<IReadOnlyList<CategoryDto>> ListAsync(bool activeOnly, CancellationToken cancellationToken);
    Task<ServiceCategory?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<ServiceCategory?> FindActiveAsync(Guid id, CancellationToken cancellationToken);
    Task<bool> NameExistsAsync(string name, Guid? exceptId, CancellationToken cancellationToken);
    Task<bool> HasRequestsAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ExistingIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken);
    Task AddAsync(ServiceCategory category, CancellationToken cancellationToken);
    void Remove(ServiceCategory category);
}

public interface ITechnicianRepository
{
    Task<IReadOnlyList<TechnicianDto>> SearchAsync(string? search, Guid? categoryId, bool? available, CancellationToken cancellationToken);
    Task<TechnicianDto?> GetDtoAsync(Guid userId, CancellationToken cancellationToken);
    /// <summary>The profile with its skills and user loaded, tracked for update.</summary>
    Task<TechnicianProfile?> FindAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> IsEligibleAsync(Guid userId, Guid categoryId, CancellationToken cancellationToken);
    Task<bool> HasRequestsAsync(Guid userId, CancellationToken cancellationToken);
    Task AddAsync(TechnicianProfile profile, CancellationToken cancellationToken);
    void Remove(TechnicianProfile profile);
}

public interface IRefreshTokenRepository
{
    Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken cancellationToken);
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken);
    Task RemoveForUserAsync(Guid userId, CancellationToken cancellationToken);
}

public interface IProcessedOperationRepository
{
    Task<ProcessedOperation?> FindAsync(Guid operationId, CancellationToken cancellationToken);
    Task AddAsync(ProcessedOperation operation, CancellationToken cancellationToken);
}
