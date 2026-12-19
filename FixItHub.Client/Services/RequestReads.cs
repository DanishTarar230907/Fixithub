using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixItHub.Application;
using Microsoft.Extensions.Options;

namespace FixItHub.Client.Services;

public static class RequestCacheKeys
{
    public const string ListPrefix = "requests:list:";
    public const string DetailPrefix = "requests:detail:";
    /// <summary>Filters are part of the key, so a filtered list never overwrites or masquerades as the full list.</summary>
    public static string List(RequestQuery q) { q = q.Normalised(); return $"{ListPrefix}{q.Search?.ToLowerInvariant()}|{q.Status}|{q.CategoryId}|{q.Priority}"; }
    public static string Detail(Guid id) => $"{DetailPrefix}{id}";
}

internal static class Json { public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web); }

/// <summary>Reads from the ASP.NET Core API and refreshes the persistent client cache on every success.</summary>
public sealed class RemoteApiRequestStrategy(HttpClient http, IClientReadCache cache, TimeProvider clock, IOptions<ReadCacheOptions> options) : IRequestReadStrategy
{
    public string Name => "Remote";

    public async Task<ReadResult<IReadOnlyList<RequestSummaryDto>>> ListAsync(CurrentUser user, RequestQuery query, CancellationToken ct)
    {
        query = query.Normalised();
        var parts = new List<string>();
        if (query.Search is not null) parts.Add("search=" + Uri.EscapeDataString(query.Search));
        if (query.Status is { } s) parts.Add("status=" + s);
        if (query.CategoryId is { } c) parts.Add("categoryId=" + c);
        if (query.Priority is { } p) parts.Add("priority=" + p);
        using var response = await GetAsync(parts.Count == 0 ? "api/requests" : "api/requests?" + string.Join("&", parts), ct);
        var items = await ReadAsync<List<RequestSummaryDto>>(response, ct) ?? [];
        await cache.SetAsync(user.UserId, RequestCacheKeys.List(query), JsonSerializer.Serialize(items, Json.Options), Ttl, ct);
        return new ReadResult<IReadOnlyList<RequestSummaryDto>>(items, DataSource.Remote, clock.GetUtcNow().UtcDateTime, false);
    }

    public async Task<ReadResult<RequestDetailDto>> GetAsync(CurrentUser user, Guid id, CancellationToken ct)
    {
        using var response = await GetAsync($"api/requests/{id}", ct, allowNotFound: true);
        var now = clock.GetUtcNow().UtcDateTime;
        if (response.StatusCode == HttpStatusCode.NotFound) return new ReadResult<RequestDetailDto>(null, DataSource.Remote, now, false, "This request could not be found.");
        var detail = await ReadAsync<RequestDetailDto>(response, ct);
        if (detail is not null) await cache.SetAsync(user.UserId, RequestCacheKeys.Detail(id), JsonSerializer.Serialize(detail, Json.Options), Ttl, ct);
        return new ReadResult<RequestDetailDto>(detail, DataSource.Remote, now, false);
    }

    private TimeSpan Ttl => TimeSpan.FromSeconds(Math.Max(1, options.Value.FreshSeconds));

    private async Task<HttpResponseMessage> GetAsync(string url, CancellationToken ct, bool allowNotFound = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.Value.RemoteTimeoutSeconds)));
        HttpResponseMessage response;
        try { response = await http.GetAsync(url, timeout.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new RemoteReadException("The server did not respond in time.", isTimeout: true); }
        catch (HttpRequestException ex) { throw new RemoteReadException("Cannot reach the FixItHub server.", inner: ex); }
        if (response.StatusCode == HttpStatusCode.Unauthorized) { response.Dispose(); throw new ReadAuthorizationException(false); }
        if (response.StatusCode == HttpStatusCode.Forbidden) { response.Dispose(); throw new ReadAuthorizationException(true); }
        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound) return response;
        if (!response.IsSuccessStatusCode)
        {
            var message = await ApiErrors.DescribeAsync(response, "The server could not complete the request.");
            response.Dispose();
            throw new RemoteReadException(message);
        }
        return response;
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadFromJsonAsync<T>(Json.Options, ct); }
        catch (JsonException ex) { throw new RemoteReadException("The server sent an unexpected response.", inner: ex); }
    }
}

/// <summary>Serves reads from the persistent SQLite client cache, whatever its age; the caller decides how to label it.</summary>
public sealed class LocalSqliteRequestStrategy(IClientReadCache cache, TimeProvider clock) : IRequestReadStrategy
{
    public string Name => "LocalSqlite";

    public async Task<ReadResult<IReadOnlyList<RequestSummaryDto>>> ListAsync(CurrentUser user, RequestQuery query, CancellationToken ct)
    {
        query = query.Normalised();
        var exact = await cache.GetAsync(user.UserId, RequestCacheKeys.List(query), ct);
        if (exact is not null) return Wrap(Deserialize<List<RequestSummaryDto>>(exact), exact);
        // A filtered view that was never fetched: filter the saved unfiltered list locally.
        var all = query.HasFilters ? await cache.GetAsync(user.UserId, RequestCacheKeys.List(new RequestQuery()), ct) : null;
        if (all is not null && Deserialize<List<RequestSummaryDto>>(all) is { } source) return Wrap(Filter(source, query), all);
        return new ReadResult<IReadOnlyList<RequestSummaryDto>>(null, DataSource.LocalCache, clock.GetUtcNow().UtcDateTime, true, "No saved data on this device yet.");
    }

    public async Task<ReadResult<RequestDetailDto>> GetAsync(CurrentUser user, Guid id, CancellationToken ct)
    {
        var entry = await cache.GetAsync(user.UserId, RequestCacheKeys.Detail(id), ct);
        if (entry is null) return new ReadResult<RequestDetailDto>(null, DataSource.LocalCache, clock.GetUtcNow().UtcDateTime, true, "This request has not been saved on this device.");
        return new ReadResult<RequestDetailDto>(Deserialize<RequestDetailDto>(entry), DataSource.LocalCache, entry.RetrievedAtUtc, entry.ExpiresAtUtc <= clock.GetUtcNow().UtcDateTime);
    }

    private ReadResult<IReadOnlyList<RequestSummaryDto>> Wrap(IReadOnlyList<RequestSummaryDto>? data, ReadCacheEntry entry) =>
        new(data, DataSource.LocalCache, entry.RetrievedAtUtc, entry.ExpiresAtUtc <= clock.GetUtcNow().UtcDateTime);

    private static T? Deserialize<T>(ReadCacheEntry entry) { try { return JsonSerializer.Deserialize<T>(entry.Payload, Json.Options); } catch (JsonException) { return default; } }

    private static IReadOnlyList<RequestSummaryDto> Filter(IEnumerable<RequestSummaryDto> source, RequestQuery q)
    {
        var items = source;
        if (q.Search is not null) items = items.Where(x => x.Title.Contains(q.Search, StringComparison.OrdinalIgnoreCase) || x.Location.Contains(q.Search, StringComparison.OrdinalIgnoreCase) || x.Category.Contains(q.Search, StringComparison.OrdinalIgnoreCase));
        if (q.Status is { } s) items = items.Where(x => x.Status == s);
        if (q.Priority is { } p) items = items.Where(x => x.Priority == p);
        return items.OrderByDescending(x => x.SubmittedAtUtc).ToList();
    }
}

/// <summary>Selection logic lives here, outside the Razor pages: online -> remote strategy, offline -> local strategy.</summary>
public sealed class NetworkRequestStrategySelector(INetworkState network, RemoteApiRequestStrategy remote, LocalSqliteRequestStrategy local) : IRequestReadStrategySelector
{
    public IRequestReadStrategy Select() => network.IsOnline ? remote : local;
    public IRequestReadStrategy Local => local;
}

/// <summary>
/// Core read service. Order: (1) fresh persistent cache entry satisfies an online repeat read, (2) selected strategy,
/// (3) timeout/transport failure falls back to the saved copy with an explicit stale label, (4) 401/403 are rethrown so the page follows the login / access-denied flow.
/// </summary>
public sealed class RequestReadService(IRequestReadStrategySelector selector, IClientReadCache cache, ICurrentUser currentUser, INetworkState network, TimeProvider clock) : IRequestReadService
{
    public async Task<ReadResult<IReadOnlyList<RequestSummaryDto>>> ListAsync(RequestQuery query, bool forceRefresh = false, CancellationToken ct = default)
    {
        var user = await currentUser.GetAsync(ct) ?? throw new ReadAuthorizationException(false);
        query = query.Normalised();
        if (!forceRefresh && network.IsOnline && await cache.GetAsync(user.UserId, RequestCacheKeys.List(query), ct) is { } entry && entry.ExpiresAtUtc > clock.GetUtcNow().UtcDateTime
            && TryDeserialize<List<RequestSummaryDto>>(entry.Payload) is { } fresh)
            return new ReadResult<IReadOnlyList<RequestSummaryDto>>(fresh, DataSource.LocalCache, entry.RetrievedAtUtc, false);

        var strategy = selector.Select();
        try
        {
            var result = await strategy.ListAsync(user, query, ct);
            return ReferenceEquals(strategy, selector.Local) ? AsOffline(result, "Offline: showing the information saved on this device.") : result;
        }
        catch (RemoteReadException ex)
        {
            var saved = await selector.Local.ListAsync(user, query, ct);
            if (!saved.HasData) throw;
            return AsOffline(saved, ex.IsTimeout ? "The server did not respond in time. Showing the saved copy." : "The server is unreachable. Showing the saved copy.");
        }
    }

    public async Task<ReadResult<RequestDetailDto>> GetAsync(Guid id, bool forceRefresh = false, CancellationToken ct = default)
    {
        var user = await currentUser.GetAsync(ct) ?? throw new ReadAuthorizationException(false);
        if (!forceRefresh && network.IsOnline && await cache.GetAsync(user.UserId, RequestCacheKeys.Detail(id), ct) is { } entry && entry.ExpiresAtUtc > clock.GetUtcNow().UtcDateTime
            && TryDeserialize<RequestDetailDto>(entry.Payload) is { } fresh)
            return new ReadResult<RequestDetailDto>(fresh, DataSource.LocalCache, entry.RetrievedAtUtc, false);

        var strategy = selector.Select();
        try
        {
            var result = await strategy.GetAsync(user, id, ct);
            return ReferenceEquals(strategy, selector.Local) ? AsOffline(result, "Offline: showing the information saved on this device.") : result;
        }
        catch (RemoteReadException ex)
        {
            var saved = await selector.Local.GetAsync(user, id, ct);
            if (!saved.HasData) throw;
            return AsOffline(saved, ex.IsTimeout ? "The server did not respond in time. Showing the saved copy." : "The server is unreachable. Showing the saved copy.");
        }
    }

    private static ReadResult<T> AsOffline<T>(ReadResult<T> saved, string notice) =>
        saved with { Source = DataSource.OfflineStale, IsStale = true, Notice = saved.HasData ? notice : saved.Notice };

    private static T? TryDeserialize<T>(string json) { try { return JsonSerializer.Deserialize<T>(json, Json.Options); } catch (JsonException) { return default; } }
}

/// <summary>Decorator: records operation, source, outcome and elapsed time; returns, exceptions and cancellation pass through unchanged.</summary>
public sealed class LoggingRequestReadService(IRequestReadService inner, IOperationLog log, TimeProvider clock) : IRequestReadService
{
    public Task<ReadResult<IReadOnlyList<RequestSummaryDto>>> ListAsync(RequestQuery query, bool forceRefresh = false, CancellationToken ct = default) =>
        RunAsync("ListRequests", () => inner.ListAsync(query, forceRefresh, ct), r => r.Source);

    public Task<ReadResult<RequestDetailDto>> GetAsync(Guid id, bool forceRefresh = false, CancellationToken ct = default) =>
        RunAsync("GetRequest", () => inner.GetAsync(id, forceRefresh, ct), r => r.Source);

    private async Task<T> RunAsync<T>(string operation, Func<Task<T>> call, Func<T, DataSource> source)
    {
        var start = clock.GetTimestamp();
        try
        {
            var result = await call();
            log.Record(new OperationLogEntry(clock.GetUtcNow().UtcDateTime, operation, source(result).ToString(), OperationOutcome.Success, clock.GetElapsedTime(start), null));
            return result;
        }
        catch (OperationCanceledException)
        {
            log.Record(new OperationLogEntry(clock.GetUtcNow().UtcDateTime, operation, "n/a", OperationOutcome.Cancelled, clock.GetElapsedTime(start), null));
            throw;
        }
        catch (Exception ex)
        {
            log.Record(new OperationLogEntry(clock.GetUtcNow().UtcDateTime, operation, "n/a", OperationOutcome.Failure, clock.GetElapsedTime(start), ex.GetType().Name + ": " + ex.Message));
            throw;
        }
    }
}

public sealed class InMemoryOperationLog(int capacity = 200) : IOperationLog
{
    private readonly LinkedList<OperationLogEntry> entries = new();
    private readonly object gate = new();
    public void Record(OperationLogEntry entry) { lock (gate) { entries.AddFirst(entry); while (entries.Count > capacity) entries.RemoveLast(); } }
    public IReadOnlyList<OperationLogEntry> Recent(int count = 50) { lock (gate) return entries.Take(count).ToList(); }
}

public sealed class ReadCacheInvalidator(IClientReadCache cache, ICurrentUser currentUser) : IReadCacheInvalidator
{
    public async Task InvalidateRequestAsync(Guid? requestId, CancellationToken ct = default)
    {
        if (await currentUser.GetAsync(ct) is not { } user) return;
        await cache.RemoveByPrefixAsync(user.UserId, RequestCacheKeys.ListPrefix, ct);
        await cache.RemoveByPrefixAsync(user.UserId, requestId is { } id ? RequestCacheKeys.Detail(id) : RequestCacheKeys.DetailPrefix, ct);
    }

    /// <summary>Logout: drop this user's read data only. Pending operations and drafts live in the sync queue and are kept (see README).</summary>
    public async Task ClearForCurrentUserAsync(CancellationToken ct = default)
    {
        if (await currentUser.GetAsync(ct) is { } user) await cache.ClearOwnerAsync(user.UserId, ct);
    }
}
