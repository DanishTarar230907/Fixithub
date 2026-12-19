using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FixItHub.Application;

namespace MauiApp3.Services;

/// <summary>Replays the signed-in user's queue (Pending and Failed items) in creation order; Conflict items are kept for review.</summary>
public sealed class OfflineSyncService(OfflineStore store, TokenStore tokens, HttpClient http, IReadCacheInvalidator invalidator)
{
    public async Task<SyncResult> SyncAsync(CancellationToken cancellationToken = default)
    {
        var session = await tokens.GetAsync();
        if (session is null || !Guid.TryParse(session.UserId, out var ownerId)) return new(0, 0, 0, "Authentication is required to synchronize.");
        var items = await store.PendingAsync(ownerId);
        var synced = 0; var conflicts = 0; var failed = 0;
        foreach (var item in items.OrderBy(x => x.CreatedAtUtc))
        {
            try
            {
                using var response = await http.PostAsJsonAsync("api/sync/operations", new OperationEnvelope(item.OperationId, item.OperationType, JsonSerializer.Deserialize<JsonElement>(item.Payload)), cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    item.SyncStatus = "Synced"; item.LastError = null; await store.MarkAsync(item); synced++; continue;
                }
                item.RetryCount++;
                item.LastError = await response.Content.ReadAsStringAsync(cancellationToken);
                item.SyncStatus = response.StatusCode == HttpStatusCode.Conflict ? "Conflict" : "Failed";
                await store.MarkAsync(item);
                if (response.StatusCode == HttpStatusCode.Conflict) conflicts++; else failed++;
            }
            catch (HttpRequestException ex)
            {
                item.RetryCount++; item.LastError = ex.Message; item.SyncStatus = "Failed"; await store.MarkAsync(item); failed++;
                break;
            }
        }
        if (synced > 0) await invalidator.InvalidateRequestAsync(null, cancellationToken); // replayed operations changed server data
        if (synced > 0 || items.Count == 0) store.MarkSynchronized(ownerId);
        return new(synced, failed, conflicts, null);
    }
}

public sealed record SyncResult(int Synced, int Failed, int Conflicts, string? Error);
