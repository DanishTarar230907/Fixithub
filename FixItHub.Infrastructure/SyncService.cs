using System.Text.Json;
using FixItHub.Application;
using FixItHub.Domain;

namespace FixItHub.Infrastructure;

/// <summary>Idempotent replay of operations queued on a client while it was offline.</summary>
public sealed class SyncService(IProcessedOperationRepository processed, IRequestRepository requests, IRequestWorkflow workflow, IUnitOfWork unitOfWork) : ISyncService
{
    private static bool TryGetRequestId(JsonElement payload, out Guid requestId)
    {
        requestId = Guid.Empty;
        if (payload.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in payload.EnumerateObject())
            if (property.Name.Equals("requestId", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String && Guid.TryParse(property.Value.GetString(), out requestId)) return true;
        return false;
    }

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>Reads a queued payload, turning malformed or missing JSON into a 400 instead of an unhandled 500.</summary>
    private static T ParsePayload<T>(JsonElement payload, string description) where T : class
    {
        if (payload.ValueKind != JsonValueKind.Object) throw new AppException($"Invalid {description}: payload must be a JSON object.");
        try { return payload.Deserialize<T>(JsonSerializerOptions.Web) ?? throw new AppException($"Invalid {description}."); }
        catch (JsonException) { throw new AppException($"Invalid {description}: one or more fields are missing or have the wrong type."); }
    }

    public async Task<ReplayOutcome> ReplayAsync(Guid owner, OperationEnvelope operation, CancellationToken ct)
    {
        // Idempotency comes first: a replay returns the recorded result even if the request has since moved on,
        // and an operation id recorded for a different user is rejected before any work is done (the key is the id alone).
        var existing = await processed.FindAsync(operation.OperationId, ct);
        if (existing is not null)
            return existing.OwnerUserId == owner
                ? new ReplayOutcome(true, JsonSerializer.Deserialize<JsonElement>(existing.ResultJson))
                : new ReplayOutcome(false, Json(new { error = "This operation id has already been used. Generate a new id.", operationId = operation.OperationId }));

        // Validate the payload shape before touching any state, so a malformed operation is a 400 and writes nothing.
        var isDraft = operation.OperationType.Equals("ResidentRequestDraft", StringComparison.OrdinalIgnoreCase);
        var isNote = operation.OperationType.Equals("TechnicianWorkNote", StringComparison.OrdinalIgnoreCase);
        var parsedDraft = isDraft ? ParsePayload<CreateRequest>(operation.Payload, "queued request draft") : null;
        var parsedNote = isNote ? ParsePayload<QueuedWorkNote>(operation.Payload, "queued work note") : null;

        // Revalidate against current server state: a note for a request that was completed or reassigned while offline is stale.
        if (isNote && TryGetRequestId(operation.Payload, out var requestId))
        {
            var request = await requests.FindAsync(requestId, ct);
            if (request is null || request.TechnicianId != owner || request.Status != RequestStatus.InProgress)
                return new ReplayOutcome(false, Json(new { error = "The cached note is stale and was not applied.", operationId = operation.OperationId, payload = operation.Payload }));
        }

        // The business change and the processed-operation record commit in ONE transaction, so a crash can never
        // leave the change applied without the idempotency record (which would allow a duplicate on retry).
        var result = await unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            object resultValue;
            if (parsedDraft is not null)
            {
                var created = await workflow.CreateAsync(owner, parsedDraft, ct);
                resultValue = new { operation.OperationId, accepted = true, requestId = created.Id, receivedAtUtc = DateTime.UtcNow };
            }
            else if (parsedNote is not null)
            {
                await workflow.AddWorkAsync(parsedNote.RequestId, owner, new WorkNoteRequest(parsedNote.Note, parsedNote.MinutesSpent, parsedNote.CompletionSummary), ct);
                resultValue = new { operation.OperationId, accepted = true, requestId = parsedNote.RequestId, receivedAtUtc = DateTime.UtcNow };
            }
            else resultValue = new { operation.OperationId, accepted = true, receivedAtUtc = DateTime.UtcNow };

            var json = JsonSerializer.Serialize(resultValue);
            await processed.AddAsync(new ProcessedOperation { OperationId = operation.OperationId, OwnerUserId = owner, OperationType = operation.OperationType, ResultJson = json }, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return json;
        }, ct);
        return new ReplayOutcome(true, JsonSerializer.Deserialize<JsonElement>(result));
    }
}
