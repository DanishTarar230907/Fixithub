using Microsoft.AspNetCore.Identity;

namespace FixItHub.Domain;

public enum UserRole { Coordinator, Technician, Resident }
public enum RequestStatus { Submitted, Assigned, InProgress, Completed, Cancelled }
public enum Priority { Low, Normal, High }
public enum SyncStatus { Pending, Synced, Failed, Conflict }

/// <summary>ASP.NET Core Identity user. Identity owns Email, UserName, PhoneNumber and the password hash; the domain adds a display name and role.</summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public ApplicationUser() { Id = Guid.NewGuid(); }
    public string DisplayName { get; set; } = "";
    public UserRole Role { get; set; }
    /// <summary>Only present for users whose role is Technician.</summary>
    public TechnicianProfile? TechnicianProfile { get; set; }
}

/// <summary>Technician-specific data (availability and skills), one-to-one with a Technician user.</summary>
public sealed class TechnicianProfile
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    public bool IsAvailable { get; set; } = true;
    public ICollection<TechnicianCategory> TechnicianCategories { get; set; } = [];
}

public sealed class ServiceCategory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public ICollection<TechnicianCategory> TechnicianCategories { get; set; } = [];
    public ICollection<MaintenanceRequest> Requests { get; set; } = [];
}

public sealed class TechnicianCategory
{
    public Guid TechnicianId { get; set; }
    public TechnicianProfile Technician { get; set; } = null!;
    public Guid CategoryId { get; set; }
    public ServiceCategory Category { get; set; } = null!;
}

public sealed class MaintenanceRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ResidentId { get; set; }
    public ApplicationUser Resident { get; set; } = null!;
    public Guid? TechnicianId { get; set; }
    public ApplicationUser? Technician { get; set; }
    public Guid CategoryId { get; set; }
    public ServiceCategory Category { get; set; } = null!;
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Location { get; set; } = "";
    public Priority Priority { get; set; }
    public RequestStatus Status { get; set; } = RequestStatus.Submitted;
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAtUtc { get; set; }
    public string? CompletionSummary { get; set; }
    public ICollection<WorkUpdate> WorkUpdates { get; set; } = [];
}

public sealed class WorkUpdate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RequestId { get; set; }
    public MaintenanceRequest Request { get; set; } = null!;
    public Guid AuthorId { get; set; }
    public ApplicationUser Author { get; set; } = null!;
    public string Note { get; set; } = "";
    public int MinutesSpent { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class RefreshToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
}

public sealed class ProcessedOperation
{
    public Guid OperationId { get; set; }
    public Guid OwnerUserId { get; set; }
    public string OperationType { get; set; } = "";
    public string ResultJson { get; set; } = "";
    public DateTime ProcessedAtUtc { get; set; } = DateTime.UtcNow;
}

public static class RequestRules
{
    public static bool CanTransition(RequestStatus from, RequestStatus to) =>
        (from, to) switch
        {
            (RequestStatus.Submitted, RequestStatus.Assigned or RequestStatus.Cancelled) => true,
            (RequestStatus.Assigned, RequestStatus.InProgress) => true,
            (RequestStatus.InProgress, RequestStatus.Completed) => true,
            _ => false
        };
}

// ---- Module 5: grounded assistant ----
public enum ChatRole { User, Assistant }

/// <summary>A chat conversation owned by exactly one user. Every history endpoint rechecks <see cref="OwnerUserId"/>.</summary>
public sealed class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerUserId { get; set; }
    public string Title { get; set; } = "New conversation";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    public ICollection<ChatMessage> Messages { get; set; } = [];
}

public sealed class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public Conversation Conversation { get; set; } = null!;
    public ChatRole Role { get; set; }
    public string Text { get; set; } = "";
    /// <summary>JSON array of source references (id, kind, title) that were validated against the context of this turn.</summary>
    public string SourcesJson { get; set; } = "[]";
    /// <summary>Client-generated id of the question this message belongs to; makes a retried question idempotent.</summary>
    public Guid? ClientMessageId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Short maintenance-policy / how-to entry used as a grounding source.</summary>
public sealed class KnowledgeEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Stable, human-readable key used in citations, e.g. "kb-emergency-response".</summary>
    public string Slug { get; set; } = "";
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public string Keywords { get; set; } = "";
}
