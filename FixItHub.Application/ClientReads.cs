using FixItHub.Domain;

namespace FixItHub.Application;

// ============ Module 1: Strategy & Decorator contracts (client side) ============

/// <summary>Where the data in a <see cref="ReadResult{T}"/> came from. Shown by DataSourceBadge.</summary>
public enum DataSource { Remote, LocalCache, OfflineStale }

/// <summary>One DTO contract returned by every read strategy: the data plus provenance, retrieval time and a stale flag.</summary>
public sealed record ReadResult<T>(T? Data, DataSource Source, DateTime RetrievedAtUtc, bool IsStale, string? Notice = null)
{
    public bool HasData => Data is not null;
}

public sealed record RequestQuery(string? Search = null, RequestStatus? Status = null, Guid? CategoryId = null, Priority? Priority = null)
{
    public bool HasFilters => !string.IsNullOrWhiteSpace(Search) || Status.HasValue || CategoryId.HasValue || Priority.HasValue;
    public RequestQuery Normalised() => this with { Search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim() };
}

public sealed record CurrentUser(Guid UserId, UserRole Role);

/// <summary>The signed-in user, used to scope every cached record to its owner.</summary>
public interface ICurrentUser { Task<CurrentUser?> GetAsync(CancellationToken cancellationToken = default); }

/// <summary>Network/API availability, abstracted so tests can switch online/offline without a device.</summary>
public interface INetworkState { bool IsOnline { get; } }

/// <summary>Common request-read abstraction implemented by the remote and local strategies. Both return the same DTO contract.</summary>
public interface IRequestReadStrategy
{
    string Name { get; }
    Task<ReadResult<IReadOnlyList<RequestSummaryDto>>> ListAsync(CurrentUser user, RequestQuery query, CancellationToken cancellationToken);
    Task<ReadResult<RequestDetailDto>> GetAsync(CurrentUser user, Guid id, CancellationToken cancellationToken);
}

/// <summary>Chooses the strategy: remote when the network/API is available, local SQLite otherwise.</summary>
public interface IRequestReadStrategySelector
{
    IRequestReadStrategy Select();
    IRequestReadStrategy Local { get; }
}

/// <summary>What UI components consume. Components never know which strategy served a read.</summary>
public interface IRequestReadService
{
    Task<ReadResult<IReadOnlyList<RequestSummaryDto>>> ListAsync(RequestQuery query, bool forceRefresh = false, CancellationToken cancellationToken = default);
    Task<ReadResult<RequestDetailDto>> GetAsync(Guid id, bool forceRefresh = false, CancellationToken cancellationToken = default);
}

/// <summary>The API answered 401/403. Pages follow the existing login / access-denied flow instead of showing cached data.</summary>
public sealed class ReadAuthorizationException(bool forbidden) : Exception(forbidden ? "You do not have permission to view this." : "Your session is not valid. Please sign in again.")
{
    public bool Forbidden { get; } = forbidden;
}

/// <summary>A remote read failed in a way that is not an authorization problem (network, timeout, 5xx).</summary>
public sealed class RemoteReadException(string message, bool isTimeout = false, Exception? inner = null) : Exception(message, inner)
{
    public bool IsTimeout { get; } = isTimeout;
}

// ============ Decorator diagnostics ============
public enum OperationOutcome { Success, Failure, Cancelled }
public sealed record OperationLogEntry(DateTime AtUtc, string Operation, string Source, OperationOutcome Outcome, TimeSpan Elapsed, string? Detail);
public interface IOperationLog
{
    void Record(OperationLogEntry entry);
    IReadOnlyList<OperationLogEntry> Recent(int count = 50);
}

// ============ Module 2: persistent client read cache ============
public sealed class ReadCacheOptions
{
    /// <summary>How long a cached read may satisfy repeated online reads without calling the API.</summary>
    public int FreshSeconds { get; set; } = 60;
    public int RemoteTimeoutSeconds { get; set; } = 8;
}

public sealed record ReadCacheEntry(Guid OwnerUserId, string CacheKey, string Payload, DateTime RetrievedAtUtc, DateTime ExpiresAtUtc);

/// <summary>Expiring, per-user read cache persisted in SQLite. Drafts and the pending-operation queue are NOT stored here.</summary>
public interface IClientReadCache
{
    Task<ReadCacheEntry?> GetAsync(Guid ownerUserId, string cacheKey, CancellationToken cancellationToken = default);
    Task SetAsync(Guid ownerUserId, string cacheKey, string payload, TimeSpan timeToLive, CancellationToken cancellationToken = default);
    Task RemoveByPrefixAsync(Guid ownerUserId, string keyPrefix, CancellationToken cancellationToken = default);
    Task ClearOwnerAsync(Guid ownerUserId, CancellationToken cancellationToken = default);
}

/// <summary>Called by the UI after a successful create/assign/start/work/cancel so affected list and detail entries are dropped.</summary>
public interface IReadCacheInvalidator
{
    Task InvalidateRequestAsync(Guid? requestId, CancellationToken cancellationToken = default);
    Task ClearForCurrentUserAsync(CancellationToken cancellationToken = default);
}
