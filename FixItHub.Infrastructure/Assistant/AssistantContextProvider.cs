using System.Text.RegularExpressions;
using FixItHub.Application;
using FixItHub.Domain;
using Microsoft.Extensions.Options;

namespace FixItHub.Infrastructure.Assistant;

/// <summary>
/// Keyword retrieval over application data the signed-in user may view.
/// Method: tokenise the question, drop stop-words, score each permitted request / work note / category / knowledge entry by term overlap
/// (title hits weigh more than body hits), keep the top items within the item-count and character budgets.
/// Permissions are applied inside the repository queries; a request id typed in the question is looked up through the same scoped query.
/// </summary>
public sealed partial class AssistantContextProvider(IAssistantRepository repository, IOptions<AssistantOptions> options) : IAssistantContextProvider
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the","and","for","are","was","what","whats","how","does","did","this","that","with","from","have","has","can","you","your","about","please","tell","show","give","into",
        "when","where","which","who","why","not","any","all","its","our","their","them","they","there","will","would","could","should","been","being","than","then","too","very"
    };
    private static readonly string[] OverviewIntents = ["my request", "my requests", "my jobs", "my job", "assigned", "status", "progress", "summar", "overview", "work done", "recorded work", "so far", "all request", "latest", "recent"];

    [GeneratedRegex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")] private static partial Regex GuidPattern();
    [GeneratedRegex(@"[\p{L}\p{N}]+")] private static partial Regex WordPattern();

    public static string RequestId(Guid id) => $"request:{id}";
    public static string WorkId(Guid id) => $"work:{id}";
    public static string CategoryId(Guid id) => $"category:{id}";
    public static string KnowledgeId(string slug) => $"kb:{slug}";

    public async Task<AssistantContext> BuildAsync(Guid userId, UserRole role, string question, CancellationToken ct)
    {
        var o = options.Value;
        var scored = new List<(int Score, ContextItem Item)>();
        var unavailable = false;

        // 1) Explicit identifiers typed by the user: allowed only through the same permission-scoped lookup. Unknown and forbidden look identical.
        var pinned = new List<PermittedRequest>();
        foreach (var match in GuidPattern().Matches(question).Select(m => Guid.Parse(m.Value)).Distinct())
        {
            var found = await repository.FindPermittedRequestAsync(match, userId, role, ct);
            if (found is null) unavailable = true; else pinned.Add(found);
        }
        if (unavailable) return new AssistantContext([], true); // nothing about the denied id (or anything else) reaches the model

        var terms = WordPattern().Matches(question.ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 3 && !StopWords.Contains(w)).Distinct().ToList();
        var overview = OverviewIntents.Any(i => question.Contains(i, StringComparison.OrdinalIgnoreCase));

        var requests = pinned.Count > 0 ? pinned : (await repository.PermittedRequestsAsync(userId, role, 200, ct)).ToList();
        foreach (var r in requests)
        {
            var score = pinned.Count > 0 ? 100 : Score(terms, titleText: $"{r.Title} {r.Category} {r.Location} {r.Status} {r.Priority}", bodyText: $"{r.Description} {r.CompletionSummary} {r.Technician}");
            if (pinned.Count == 0 && score == 0 && overview) score = 1;
            if (score > 0) scored.Add((score, new ContextItem(RequestId(r.Id), "request", r.Title, Describe(r))));
            if (score == 0) continue;
            foreach (var u in r.Updates)
            {
                var uScore = pinned.Count > 0 ? 50 : Score(terms, "", u.Note) + (score > 1 ? 1 : 0);
                if (overview && uScore == 0) uScore = 1;
                if (uScore > 0) scored.Add((uScore, new ContextItem(WorkId(u.Id), "work", $"Work note on \"{r.Title}\"", $"{u.CreatedAtUtc:yyyy-MM-dd} {u.Author} ({u.MinutesSpent} min): {u.Note}")));
            }
        }

        if (pinned.Count == 0)
        {
            foreach (var c in await repository.ActiveCategoriesAsync(ct))
            {
                var s = Score(terms, c.Name, c.Description);
                if (s > 0) scored.Add((s, new ContextItem(CategoryId(c.Id), "category", c.Name, $"Service category {c.Name}: {c.Description}")));
            }
        }
        foreach (var k in await repository.KnowledgeAsync(ct))
        {
            var s = Score(terms, $"{k.Title} {k.Keywords}", k.Content);
            if (s > 0) scored.Add((s, new ContextItem(KnowledgeId(k.Slug), "knowledge", k.Title, k.Content)));
        }

        // Bound the context: highest score first, N items, M characters, each item truncated.
        var picked = new List<ContextItem>(); var used = 0;
        foreach (var (_, item) in scored.OrderByDescending(x => x.Score).ThenBy(x => x.Item.Id, StringComparer.Ordinal))
        {
            if (picked.Count >= o.MaxContextItems) break;
            var text = item.Text.Length > o.MaxItemCharacters ? item.Text[..o.MaxItemCharacters] + "…" : item.Text;
            if (used + text.Length > o.MaxContextCharacters) continue;
            used += text.Length; picked.Add(item with { Text = text });
        }
        return new AssistantContext(picked, false);
    }

    public async Task<SourceDetailDto?> ResolveSourceAsync(Guid userId, UserRole role, string sourceId, CancellationToken ct)
    {
        var split = sourceId.IndexOf(':');
        if (split <= 0) return null;
        var kind = sourceId[..split]; var key = sourceId[(split + 1)..];
        switch (kind)
        {
            case "request" when Guid.TryParse(key, out var rid):
                return await repository.FindPermittedRequestAsync(rid, userId, role, ct) is { } r ? new SourceDetailDto(sourceId, "request", r.Title, Describe(r), r.Id) : null;
            case "work" when Guid.TryParse(key, out var wid):
                var owner = await repository.FindPermittedRequestByWorkUpdateAsync(wid, userId, role, ct);
                var u = owner?.Updates.FirstOrDefault(x => x.Id == wid);
                return owner is null || u is null ? null : new SourceDetailDto(sourceId, "work", $"Work note on \"{owner.Title}\"", $"{u.CreatedAtUtc:yyyy-MM-dd} {u.Author} ({u.MinutesSpent} min): {u.Note}", owner.Id);
            case "category" when Guid.TryParse(key, out var cid):
                return (await repository.ActiveCategoriesAsync(ct)).FirstOrDefault(x => x.Id == cid) is { } c ? new SourceDetailDto(sourceId, "category", c.Name, c.Description, null) : null;
            case "kb":
                return await repository.FindKnowledgeAsync(key, ct) is { } k ? new SourceDetailDto(sourceId, "knowledge", k.Title, k.Content, null) : null;
            default: return null;
        }
    }

    private static int Score(IReadOnlyList<string> terms, string titleText, string bodyText)
    {
        var score = 0;
        foreach (var t in terms)
        {
            if (titleText.Contains(t, StringComparison.OrdinalIgnoreCase)) score += 3;
            if (bodyText.Contains(t, StringComparison.OrdinalIgnoreCase)) score += 1;
        }
        return score;
    }

    private static string Describe(PermittedRequest r) =>
        $"Title: {r.Title}\nStatus: {r.Status}\nPriority: {r.Priority}\nCategory: {r.Category}\nLocation: {r.Location}\nSubmitted: {r.SubmittedAtUtc:yyyy-MM-dd}\n" +
        $"Technician: {r.Technician ?? "not assigned"}\nDescription: {r.Description}" + (string.IsNullOrWhiteSpace(r.CompletionSummary) ? "" : $"\nCompletion summary: {r.CompletionSummary}") +
        $"\nWork recorded: {r.Updates.Count} note(s), {r.Updates.Sum(u => u.MinutesSpent)} minutes";
}
