using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.EntityFrameworkCore;

namespace FixItHub.Infrastructure.Assistant;

public sealed class AssistantRepository(FixItHubDbContext db) : IAssistantRepository
{
    public async Task AddConversationAsync(Conversation conversation, CancellationToken ct) => await db.Conversations.AddAsync(conversation, ct);
    public Task<Conversation?> FindOwnedAsync(Guid conversationId, Guid ownerId, CancellationToken ct) =>
        db.Conversations.SingleOrDefaultAsync(x => x.Id == conversationId && x.OwnerUserId == ownerId, ct);
    public async Task<IReadOnlyList<ChatMessage>> MessagesAsync(Guid conversationId, CancellationToken ct) =>
        await db.ChatMessages.AsNoTracking().Where(x => x.ConversationId == conversationId).OrderBy(x => x.CreatedAtUtc).ThenByDescending(x => x.Role).ToListAsync(ct);
    public async Task<IReadOnlyList<Conversation>> ListOwnedAsync(Guid ownerId, CancellationToken ct) =>
        await db.Conversations.AsNoTracking().Where(x => x.OwnerUserId == ownerId).OrderByDescending(x => x.UpdatedAtUtc).ToListAsync(ct);
    public void Remove(Conversation conversation) => db.Conversations.Remove(conversation);
    public async Task AddMessageAsync(ChatMessage message, CancellationToken ct) => await db.ChatMessages.AddAsync(message, ct);
    public async Task<IReadOnlyList<KnowledgeEntry>> KnowledgeAsync(CancellationToken ct) => await db.KnowledgeEntries.AsNoTracking().OrderBy(x => x.Slug).ToListAsync(ct);
    public Task<KnowledgeEntry?> FindKnowledgeAsync(string slug, CancellationToken ct) => db.KnowledgeEntries.AsNoTracking().SingleOrDefaultAsync(x => x.Slug == slug, ct);

    // Role scoping is applied in the query itself, so a record the user may not view is never even loaded.
    private IQueryable<MaintenanceRequest> Scoped(Guid userId, UserRole role) => role switch
    {
        UserRole.Resident => db.Requests.Where(x => x.ResidentId == userId),
        UserRole.Technician => db.Requests.Where(x => x.TechnicianId == userId),
        _ => db.Requests
    };

    private static PermittedRequest Map(MaintenanceRequest x) => new(x.Id, x.Title, x.Description, x.Location, x.Category.Name, x.Priority, x.Status, x.SubmittedAtUtc,
        x.Technician?.DisplayName, x.CompletionSummary,
        x.WorkUpdates.OrderBy(u => u.CreatedAtUtc).Select(u => new PermittedWorkUpdate(u.Id, u.Author.DisplayName, u.Note, u.MinutesSpent, u.CreatedAtUtc)).ToList());

    public async Task<IReadOnlyList<PermittedRequest>> PermittedRequestsAsync(Guid userId, UserRole role, int take, CancellationToken ct)
    {
        var rows = await Scoped(userId, role).AsNoTracking().Include(x => x.Category).Include(x => x.Technician).Include(x => x.WorkUpdates).ThenInclude(u => u.Author)
            .OrderByDescending(x => x.SubmittedAtUtc).Take(take).AsSplitQuery().ToListAsync(ct);
        return rows.Select(Map).ToList();
    }

    public async Task<PermittedRequest?> FindPermittedRequestAsync(Guid requestId, Guid userId, UserRole role, CancellationToken ct)
    {
        var row = await Scoped(userId, role).AsNoTracking().Include(x => x.Category).Include(x => x.Technician).Include(x => x.WorkUpdates).ThenInclude(u => u.Author)
            .AsSplitQuery().SingleOrDefaultAsync(x => x.Id == requestId, ct);
        return row is null ? null : Map(row);
    }

    public async Task<PermittedRequest?> FindPermittedRequestByWorkUpdateAsync(Guid workUpdateId, Guid userId, UserRole role, CancellationToken ct)
    {
        var requestId = await db.WorkUpdates.AsNoTracking().Where(x => x.Id == workUpdateId).Select(x => (Guid?)x.RequestId).SingleOrDefaultAsync(ct);
        return requestId is null ? null : await FindPermittedRequestAsync(requestId.Value, userId, role, ct);
    }

    public Task<bool> RequestExistsAsync(Guid requestId, CancellationToken ct) => db.Requests.AnyAsync(x => x.Id == requestId, ct);
    public async Task<IReadOnlyList<CategoryDto>> ActiveCategoriesAsync(CancellationToken ct) =>
        await db.Categories.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Name).Select(x => new CategoryDto(x.Id, x.Name, x.Description, x.IsActive)).ToListAsync(ct);
}
