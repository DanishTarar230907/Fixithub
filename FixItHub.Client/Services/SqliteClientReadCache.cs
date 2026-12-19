using FixItHub.Application;
using SQLite;

namespace FixItHub.Client.Services;

/// <summary>Row of the persistent client read cache. Primary key = owner + cache key so users never see each other's entries.</summary>
public sealed class ReadCacheRow
{
    [PrimaryKey] public string Id { get; set; } = "";
    [Indexed] public string OwnerUserId { get; set; } = "";
    public string CacheKey { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime RetrievedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}

/// <summary>SQLite-backed <see cref="IClientReadCache"/>. Survives app restarts; separate table from the pending-operation queue and drafts.</summary>
public sealed class SqliteClientReadCache(string databasePath, TimeProvider clock) : IClientReadCache
{
    private readonly SQLiteAsyncConnection connection = new(databasePath);
    private readonly SemaphoreSlim initGate = new(1, 1);
    private bool initialised;

    private static string RowId(Guid owner, string key) => $"{owner:N}|{key}";

    private async Task<SQLiteAsyncConnection> OpenAsync()
    {
        if (initialised) return connection;
        await initGate.WaitAsync();
        try { if (!initialised) { await connection.CreateTableAsync<ReadCacheRow>(); initialised = true; } }
        finally { initGate.Release(); }
        return connection;
    }

    public async Task<ReadCacheEntry?> GetAsync(Guid ownerUserId, string cacheKey, CancellationToken ct = default)
    {
        var db = await OpenAsync();
        var row = await db.FindAsync<ReadCacheRow>(RowId(ownerUserId, cacheKey));
        return row is null ? null : new ReadCacheEntry(ownerUserId, row.CacheKey, row.Payload, DateTime.SpecifyKind(row.RetrievedAtUtc, DateTimeKind.Utc), DateTime.SpecifyKind(row.ExpiresAtUtc, DateTimeKind.Utc));
    }

    public async Task SetAsync(Guid ownerUserId, string cacheKey, string payload, TimeSpan timeToLive, CancellationToken ct = default)
    {
        var db = await OpenAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        await db.InsertOrReplaceAsync(new ReadCacheRow { Id = RowId(ownerUserId, cacheKey), OwnerUserId = ownerUserId.ToString("N"), CacheKey = cacheKey, Payload = payload, RetrievedAtUtc = now, ExpiresAtUtc = now.Add(timeToLive) });
    }

    public async Task RemoveByPrefixAsync(Guid ownerUserId, string keyPrefix, CancellationToken ct = default)
    {
        var db = await OpenAsync();
        var owner = ownerUserId.ToString("N");
        var rows = await db.Table<ReadCacheRow>().Where(x => x.OwnerUserId == owner).ToListAsync();
        foreach (var row in rows.Where(r => r.CacheKey.StartsWith(keyPrefix, StringComparison.Ordinal))) await db.DeleteAsync(row);
    }

    public async Task ClearOwnerAsync(Guid ownerUserId, CancellationToken ct = default)
    {
        var db = await OpenAsync();
        await db.ExecuteAsync("DELETE FROM ReadCacheRow WHERE OwnerUserId = ?", ownerUserId.ToString("N"));
    }
}
