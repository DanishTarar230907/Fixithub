using FixItHub.Domain;

namespace FixItHub.Application;

// ---------- Client/server DTO contract for the assistant ----------
public sealed record SourceRefDto(string Id, string Kind, string Title);
public sealed record ChatMessageDto(Guid Id, ChatRole Role, string Text, IReadOnlyList<SourceRefDto> Sources, DateTime CreatedAtUtc);
public sealed record ConversationDto(Guid Id, string Title, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
public sealed record ConversationDetailDto(ConversationDto Conversation, IReadOnlyList<ChatMessageDto> Messages);
public sealed record AskRequest(string Question, Guid ClientMessageId);
/// <summary>Result of one question. <see cref="Grounded"/> is false when the records were insufficient or the answer had no valid citation.</summary>
public sealed record AskResponse(ChatMessageDto UserMessage, ChatMessageDto AssistantMessage, bool Grounded);
public sealed record SourceDetailDto(string Id, string Kind, string Title, string Text, Guid? RequestId);

// ---------- Retrieval ----------
/// <summary>One piece of evidence given to the model. <see cref="Id"/> is the citation identifier.</summary>
public sealed record ContextItem(string Id, string Kind, string Title, string Text);
public sealed record AssistantContext(IReadOnlyList<ContextItem> Items, bool ReferencedUnavailableRequest)
{
    public static AssistantContext Empty { get; } = new([], false);
}

public sealed class AssistantOptions
{
    public int MaxQuestionLength { get; set; } = 500;
    public int MaxContextItems { get; set; } = 8;
    public int MaxContextCharacters { get; set; } = 6000;
    public int MaxItemCharacters { get; set; } = 900;
    public int MaxOutputTokens { get; set; } = 400;
    public int TimeoutSeconds { get; set; } = 25;
    public int HistoryTurns { get; set; } = 4;
}

public sealed record ChatPromptMessage(string Role, string Content);
public sealed record ChatPrompt(IReadOnlyList<ChatPromptMessage> Messages, int MaxOutputTokens);

/// <summary>Provider adapter (OpenAI client / Semantic Kernel). Credentials and model settings live behind this interface on the server.</summary>
public interface IChatCompletionProvider
{
    Task<string> CompleteAsync(ChatPrompt prompt, CancellationToken cancellationToken);
}

/// <summary>Builds bounded, permission-checked context for a question. Role scoping happens here, before any provider call.</summary>
public interface IAssistantContextProvider
{
    Task<AssistantContext> BuildAsync(Guid userId, UserRole role, string question, CancellationToken cancellationToken);
    Task<SourceDetailDto?> ResolveSourceAsync(Guid userId, UserRole role, string sourceId, CancellationToken cancellationToken);
}

public interface IAssistantService
{
    Task<ConversationDto> CreateConversationAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ConversationDto>> ListConversationsAsync(Guid userId, CancellationToken cancellationToken);
    Task<ConversationDetailDto> GetConversationAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken);
    Task DeleteConversationAsync(Guid userId, Guid conversationId, CancellationToken cancellationToken);
    Task<AskResponse> AskAsync(Guid userId, UserRole role, Guid conversationId, AskRequest request, CancellationToken cancellationToken);
    Task<SourceDetailDto> GetSourceAsync(Guid userId, UserRole role, string sourceId, CancellationToken cancellationToken);
}

public interface IAssistantRepository
{
    Task AddConversationAsync(Conversation conversation, CancellationToken ct);
    /// <summary>Only returns the conversation if <paramref name="ownerId"/> owns it.</summary>
    Task<Conversation?> FindOwnedAsync(Guid conversationId, Guid ownerId, CancellationToken ct);
    Task<IReadOnlyList<ChatMessage>> MessagesAsync(Guid conversationId, CancellationToken ct);
    Task<IReadOnlyList<Conversation>> ListOwnedAsync(Guid ownerId, CancellationToken ct);
    void Remove(Conversation conversation);
    Task AddMessageAsync(ChatMessage message, CancellationToken ct);
    Task<IReadOnlyList<KnowledgeEntry>> KnowledgeAsync(CancellationToken ct);
    Task<KnowledgeEntry?> FindKnowledgeAsync(string slug, CancellationToken ct);
    /// <summary>Requests the user may view (role-scoped), with category and work updates, newest first, bounded.</summary>
    Task<IReadOnlyList<PermittedRequest>> PermittedRequestsAsync(Guid userId, UserRole role, int take, CancellationToken ct);
    Task<PermittedRequest?> FindPermittedRequestAsync(Guid requestId, Guid userId, UserRole role, CancellationToken ct);
    /// <summary>The permitted request that contains a work update, or null when the update does not exist or the user may not view its request.</summary>
    Task<PermittedRequest?> FindPermittedRequestByWorkUpdateAsync(Guid workUpdateId, Guid userId, UserRole role, CancellationToken ct);
    Task<bool> RequestExistsAsync(Guid requestId, CancellationToken ct);
    Task<IReadOnlyList<CategoryDto>> ActiveCategoriesAsync(CancellationToken ct);
}

public sealed record PermittedWorkUpdate(Guid Id, string Author, string Note, int MinutesSpent, DateTime CreatedAtUtc);
public sealed record PermittedRequest(Guid Id, string Title, string Description, string Location, string Category, Priority Priority, RequestStatus Status, DateTime SubmittedAtUtc, string? Technician, string? CompletionSummary, IReadOnlyList<PermittedWorkUpdate> Updates);

// ---------- Client-side contracts (implemented by HTTP adapters in the client library) ----------
public interface IAssistantClient
{
    Task<IReadOnlyList<ConversationDto>> ListAsync(CancellationToken ct = default);
    Task<ConversationDto> CreateAsync(CancellationToken ct = default);
    Task<ConversationDetailDto> GetAsync(Guid id, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<AskResponse> AskAsync(Guid conversationId, AskRequest request, CancellationToken ct = default);
    /// <summary>Follows a citation; the server rechecks access to the underlying record at this moment.</summary>
    Task<SourceDetailDto> GetSourceAsync(string sourceId, CancellationToken ct = default);
}
