using SQLite;

namespace MauiApp3.Services;

public sealed class CachedRequest
{
    [PrimaryKey] public Guid Id { get; set; }
    [Indexed] public Guid OwnerUserId { get; set; }
    public string Title { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime CachedAtUtc { get; set; }
}

public sealed class SyncQueueItem
{
    [PrimaryKey] public Guid OperationId { get; set; } = Guid.NewGuid();
    [Indexed] public Guid OwnerUserId { get; set; }
    public string OperationType { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public int RetryCount { get; set; }
    public string SyncStatus { get; set; } = "Pending";
    public string? LastError { get; set; }
}

/// <summary>Active service categories saved locally so residents can start a request draft while offline.</summary>
public sealed class CachedCategory
{
    [PrimaryKey] public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTime CachedAtUtc { get; set; }
}

public sealed class OfflineStore
{
    private readonly SQLiteAsyncConnection connection;
    public OfflineStore()
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "fixithub.db3");
        connection = new SQLiteAsyncConnection(path);
        connection.CreateTableAsync<CachedRequest>().GetAwaiter().GetResult();
        connection.CreateTableAsync<SyncQueueItem>().GetAwaiter().GetResult();
        connection.CreateTableAsync<CachedCategory>().GetAwaiter().GetResult();
    }
    public Task<List<CachedRequest>> RequestsAsync(Guid userId) => connection.Table<CachedRequest>().Where(x => x.OwnerUserId == userId).ToListAsync();
    /// <summary>Items still waiting to reach the server: new ones (Pending) and ones that failed earlier and can be retried (Failed). Conflicts are kept for review and are not retried.</summary>
    public Task<List<SyncQueueItem>> PendingAsync(Guid userId) => connection.Table<SyncQueueItem>().Where(x => x.OwnerUserId == userId && (x.SyncStatus == "Pending" || x.SyncStatus == "Failed")).ToListAsync();
    public Task<DateTime?> LastCachedAsync(Guid userId) => connection.Table<CachedRequest>().Where(x => x.OwnerUserId == userId).ToListAsync().ContinueWith(t => t.Result.Count == 0 ? (DateTime?)null : t.Result.Max(x => x.CachedAtUtc));

    // "Last synchronized" is stored per user in device preferences so it survives restarts and is never shown to another user.
    private static string LastSyncKey(Guid userId) => $"fixithub.lastsync.{userId}";
    public DateTime? GetLastSync(Guid userId) => DateTime.TryParse(Preferences.Get(LastSyncKey(userId), ""), null, System.Globalization.DateTimeStyles.RoundtripKind, out var value) ? value : null;
    public void MarkSynchronized(Guid userId) => Preferences.Set(LastSyncKey(userId), DateTime.UtcNow.ToString("o"));
    public Task<List<SyncQueueItem>> HistoryAsync(Guid userId) => connection.Table<SyncQueueItem>().Where(x => x.OwnerUserId == userId).OrderByDescending(x => x.CreatedAtUtc).ToListAsync();
    public async Task SaveCategoriesAsync(IEnumerable<FixItHub.Application.CategoryDto> categories)
    {
        var now = DateTime.UtcNow;
        var rows = categories.Select(c => new CachedCategory { Id = c.Id, Name = c.Name, Description = c.Description, CachedAtUtc = now }).ToList();
        await connection.RunInTransactionAsync(db => { db.DeleteAll<CachedCategory>(); db.InsertAll(rows); });
    }
    public async Task<List<FixItHub.Application.CategoryDto>> CategoriesAsync() =>
        (await connection.Table<CachedCategory>().ToListAsync()).OrderBy(x => x.Name).Select(x => new FixItHub.Application.CategoryDto(x.Id, x.Name, x.Description, true)).ToList();
    public Task<int> SaveRequestAsync(CachedRequest request) => connection.InsertOrReplaceAsync(request);
    public Task<int> EnqueueAsync(SyncQueueItem item) => connection.InsertAsync(item);
    public Task<int> MarkAsync(SyncQueueItem item) => connection.UpdateAsync(item);
    /// <summary>
    /// Sign-out cleanup: removes the legacy copied-request rows and the last-sync marker for this user. The pending-operation queue
    /// (drafts, offline work notes) is deliberately KEPT: it is keyed by OwnerUserId, is only ever shown to / replayed for that owner after they sign in again,
    /// and nothing is sent while signed out. Expiring read-cache entries are cleared by IReadCacheInvalidator.
    /// </summary>
    public Task ClearUserAsync(Guid userId) { Preferences.Remove(LastSyncKey(userId)); return connection.ExecuteAsync("DELETE FROM CachedRequest WHERE OwnerUserId = ?", userId); }
}
