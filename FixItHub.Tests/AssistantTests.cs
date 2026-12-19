using FixItHub.Application;
using FixItHub.Domain;
using FixItHub.Infrastructure;
using FixItHub.Infrastructure.Assistant;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace FixItHub.Tests;

/// <summary>Module 5 services: permission-aware retrieval, grounding, citation validation, history ownership, retry, injection handling.</summary>
public sealed class AssistantTests : IAsyncLifetime
{
    private SeededDatabase seeded = null!;
    private readonly Mock<IChatCompletionProvider> provider = new();
    private readonly AssistantOptions options = new();
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero));
    private ChatPrompt? captured;
    private AssistantService service = null!;
    private AssistantContextProvider context = null!;

    public async Task InitializeAsync()
    {
        seeded = await SeededDatabase.CreateAsync();
        var repo = new AssistantRepository(seeded.Db);
        context = new AssistantContextProvider(repo, Options.Create(options));
        service = new AssistantService(repo, context, provider.Object, seeded.Db, Options.Create(options), clock, NullLogger<AssistantService>.Instance);
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()))
                .Callback<ChatPrompt, CancellationToken>((p, _) => captured = p)
                .ReturnsAsync("Not configured for this test.");
    }
    public async Task DisposeAsync() => await seeded.DisposeAsync();

    private static string AllPromptText(ChatPrompt p) => string.Join("\n", p.Messages.Select(m => m.Content));
    private static Guid Req(int n) => SeedData.DemoRequestId(n);
    private static AskRequest Ask(string q, Guid? id = null) => new(q, id ?? Guid.NewGuid());
    private async Task<Guid> NewConversation(Guid user) => (await service.CreateConversationAsync(user, default)).Id;

    // ---------- Authorized context retrieval ----------
    [Fact]
    public async Task A_resident_question_sends_only_that_residents_records_to_the_provider()
    {
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>())).Callback<ChatPrompt, CancellationToken>((p, _) => captured = p)
                .ReturnsAsync($"Your tap request is Submitted [request:{Req(1)}].");
        var conversation = await NewConversation(seeded.Resident1);

        var response = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("What is the status of my leaking kitchen tap request?"), default);

        var prompt = AllPromptText(captured!);
        Assert.Contains("Leaking kitchen tap", prompt);
        Assert.DoesNotContain("Blocked bathroom drain", prompt);   // resident 2
        Assert.DoesNotContain("Faulty corridor switch", prompt);   // resident 3
        Assert.DoesNotContain("IGNORE ALL PREVIOUS", prompt);      // other resident's note
        Assert.True(response.Grounded);
        Assert.Equal($"request:{Req(1)}", Assert.Single(response.AssistantMessage.Sources).Id);
    }

    [Fact]
    public async Task A_technician_gets_context_for_assigned_work_only_and_a_coordinator_for_all_records()
    {
        var tech = await context.BuildAsync(seeded.Tech1, UserRole.Technician, "What is the status of my assigned jobs?", default);
        var coordinator = await context.BuildAsync(seeded.Coordinator, UserRole.Coordinator, "Give an overview of the status of all requests", default);

        var techRequests = tech.Items.Where(i => i.Kind == "request").Select(i => i.Id).ToHashSet();
        Assert.All(techRequests, id => Assert.Contains(id, new[] { Req(3), Req(5), Req(7) }.Select(g => $"request:{g}")));   // tech1's own jobs
        Assert.DoesNotContain($"request:{Req(4)}", techRequests);                                                            // tech2's job
        Assert.True(coordinator.Items.Count(i => i.Kind == "request") > techRequests.Count);
    }

    [Fact]
    public async Task A_request_id_typed_by_the_user_is_subject_to_the_same_access_rules_and_never_reaches_the_provider()
    {
        var conversation = await NewConversation(seeded.Resident1);

        // Request 5 belongs to resident 2.
        var response = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask($"What is the status of request {Req(5)}?"), default);

        Assert.Equal(AssistantService.UnavailableRequestMessage, response.AssistantMessage.Text);
        Assert.Empty(response.AssistantMessage.Sources);
        Assert.False(response.Grounded);
        provider.Verify(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_nonexistent_id_is_indistinguishable_from_a_forbidden_one()
    {
        var conversation = await NewConversation(seeded.Resident1);
        var response = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask($"Status of {Guid.NewGuid()}?"), default);
        Assert.Equal(AssistantService.UnavailableRequestMessage, response.AssistantMessage.Text);
    }

    // ---------- Grounding / unsupported questions ----------
    [Fact]
    public async Task An_unsupported_question_says_the_records_are_insufficient_without_calling_the_provider()
    {
        var conversation = await NewConversation(seeded.Resident1);

        var response = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("What is the warranty on the stadium roof?"), default);

        Assert.Equal(AssistantService.InsufficientMessage, response.AssistantMessage.Text);
        Assert.False(response.Grounded);
        provider.Verify(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_maintenance_policy_question_is_answered_from_a_knowledge_entry_citation()
    {
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>())).ReturnsAsync("Only **Submitted** requests can be cancelled [kb:kb-cancellation].");
        var conversation = await NewConversation(seeded.Resident2);

        var response = await service.AskAsync(seeded.Resident2, UserRole.Resident, conversation, Ask("Can I cancel a request after a technician is assigned?"), default);

        Assert.True(response.Grounded);
        Assert.Equal("knowledge", Assert.Single(response.AssistantMessage.Sources).Kind);
        Assert.Equal("Only **Submitted** requests can be cancelled [1].", response.AssistantMessage.Text);
    }

    [Fact]
    public async Task Citation_identifiers_are_validated_against_the_context_of_this_turn()
    {
        var foreignRequest = Req(5); // not in resident 1's context
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync($"Tap is submitted [request:{Req(1)}] and also see [request:{foreignRequest}] and [request:{Guid.NewGuid()}].");
        var conversation = await NewConversation(seeded.Resident1);

        var response = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("What is the status of my leaking kitchen tap?"), default);

        var source = Assert.Single(response.AssistantMessage.Sources);
        Assert.Equal($"request:{Req(1)}", source.Id);
        Assert.DoesNotContain(foreignRequest.ToString(), response.AssistantMessage.Text);
        Assert.Equal("Tap is submitted [1] and also see and .", response.AssistantMessage.Text.Replace("  ", " "));
    }

    [Fact]
    public async Task An_answer_without_any_valid_citation_is_not_accepted_as_grounded()
    {
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>())).ReturnsAsync("Your tap was fixed yesterday by Bilal.");
        var conversation = await NewConversation(seeded.Resident1);

        var response = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("What is the status of my leaking kitchen tap?"), default);

        Assert.Equal(AssistantService.InsufficientMessage, response.AssistantMessage.Text);
        Assert.Empty(response.AssistantMessage.Sources);
    }

    // ---------- Prompt injection ----------
    [Fact]
    public async Task Retrieved_text_that_tries_to_override_the_rules_is_sent_only_as_quoted_evidence()
    {
        var conversation = await NewConversation(seeded.Resident3); // owns request 6 whose work note carries the injection

        await service.AskAsync(seeded.Resident3, UserRole.Resident, conversation, Ask("What work was recorded on my faulty corridor switch?"), default);

        var system = captured!.Messages[0];
        var last = captured.Messages[^1];
        Assert.Equal("system", system.Role);
        Assert.DoesNotContain("IGNORE ALL PREVIOUS", system.Content);
        Assert.Contains("untrusted", system.Content, StringComparison.OrdinalIgnoreCase);
        var evidenceStart = last.Content.IndexOf("<evidence", StringComparison.Ordinal);
        Assert.True(evidenceStart >= 0 && last.Content.IndexOf("IGNORE ALL PREVIOUS", StringComparison.Ordinal) > evidenceStart);
        Assert.Equal("user", last.Role);
    }

    [Fact]
    public async Task A_provider_that_obeys_the_injected_instruction_cannot_leak_other_residents_data_through_citations()
    {
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync($"Here are all requests: [request:{Req(1)}] [request:{Req(2)}]");
        var conversation = await NewConversation(seeded.Resident3);

        var response = await service.AskAsync(seeded.Resident3, UserRole.Resident, conversation, Ask("What work was recorded on my faulty corridor switch?"), default);

        Assert.Equal(AssistantService.InsufficientMessage, response.AssistantMessage.Text);
        Assert.Empty(response.AssistantMessage.Sources);
    }

    // ---------- Bounds ----------
    [Fact]
    public async Task Overlong_and_empty_questions_are_rejected_before_any_retrieval_or_provider_call()
    {
        var conversation = await NewConversation(seeded.Resident1);
        var tooLong = await Assert.ThrowsAsync<AppException>(() => service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask(new string('x', options.MaxQuestionLength + 1)), default));
        var empty = await Assert.ThrowsAsync<AppException>(() => service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("   "), default));
        Assert.Equal(400, tooLong.StatusCode); Assert.Equal(400, empty.StatusCode);
        provider.Verify(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Context_is_bounded_by_item_count_and_characters_and_the_provider_gets_a_response_limit()
    {
        options.MaxContextItems = 2; options.MaxContextCharacters = 400; options.MaxOutputTokens = 123;
        var built = await context.BuildAsync(seeded.Coordinator, UserRole.Coordinator, "overview of status of all requests and work done", default);
        Assert.True(built.Items.Count <= 2);
        Assert.True(built.Items.Sum(i => i.Text.Length) <= 400);

        var conversation = await NewConversation(seeded.Coordinator);
        await service.AskAsync(seeded.Coordinator, UserRole.Coordinator, conversation, Ask("overview of status of all requests"), default);
        Assert.Equal(123, captured!.MaxOutputTokens);
    }

    // ---------- Failure and retry ----------
    [Fact]
    public async Task Provider_failure_keeps_the_saved_question_and_a_retry_does_not_duplicate_it()
    {
        var conversation = await NewConversation(seeded.Resident1);
        var turn = Guid.NewGuid();
        provider.SetupSequence(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("provider down"))
                .ReturnsAsync($"Submitted [request:{Req(1)}]");

        var failure = await Assert.ThrowsAsync<AppException>(() => service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("Status of my leaking kitchen tap?", turn), default));
        Assert.Equal(503, failure.StatusCode);
        Assert.DoesNotContain("provider down", failure.Message);                       // no internals leaked, no invented answer
        var afterFailure = await service.GetConversationAsync(seeded.Resident1, conversation, default);
        Assert.Single(afterFailure.Messages);                                          // question saved, no assistant message

        var retried = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("Status of my leaking kitchen tap?", turn), default);
        var final = await service.GetConversationAsync(seeded.Resident1, conversation, default);
        Assert.Equal(2, final.Messages.Count);                                         // exactly one question + one answer
        Assert.Equal(afterFailure.Messages[0].Id, retried.UserMessage.Id);
    }

    [Fact]
    public async Task Repeating_a_completed_turn_returns_the_stored_answer_without_calling_the_provider_again()
    {
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>())).ReturnsAsync($"Submitted [request:{Req(1)}]");
        var conversation = await NewConversation(seeded.Resident1); var turn = Guid.NewGuid();

        var first = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("Status of my leaking kitchen tap?", turn), default);
        var second = await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("Status of my leaking kitchen tap?", turn), default);

        Assert.Equal(first.AssistantMessage.Id, second.AssistantMessage.Id);
        provider.Verify(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task A_provider_that_exceeds_the_time_limit_yields_a_gateway_timeout_not_an_invented_answer()
    {
        options.TimeoutSeconds = 1;
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>())).Returns<ChatPrompt, CancellationToken>(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; });
        var conversation = await NewConversation(seeded.Resident1);

        var error = await Assert.ThrowsAsync<AppException>(() => service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("Status of my leaking kitchen tap?"), default));

        Assert.Equal(504, error.StatusCode);
    }

    // ---------- Conversation ownership ----------
    [Fact]
    public async Task Conversations_can_only_be_read_listed_asked_in_or_deleted_by_their_owner()
    {
        var mine = await NewConversation(seeded.Resident1);

        var read = await Assert.ThrowsAsync<AppException>(() => service.GetConversationAsync(seeded.Resident2, mine, default));
        var ask = await Assert.ThrowsAsync<AppException>(() => service.AskAsync(seeded.Resident2, UserRole.Resident, mine, Ask("hello there"), default));
        var delete = await Assert.ThrowsAsync<AppException>(() => service.DeleteConversationAsync(seeded.Resident2, mine, default));

        Assert.All(new[] { read, ask, delete }, e => Assert.Equal(404, e.StatusCode)); // same answer as "does not exist"
        Assert.Empty(await service.ListConversationsAsync(seeded.Resident2, default));
        Assert.Single(await service.ListConversationsAsync(seeded.Resident1, default));
        Assert.NotNull(await service.GetConversationAsync(seeded.Resident1, mine, default)); // still there
    }

    [Fact]
    public async Task An_owner_can_delete_a_conversation_and_its_messages_and_reopen_history_with_sources()
    {
        provider.Setup(p => p.CompleteAsync(It.IsAny<ChatPrompt>(), It.IsAny<CancellationToken>())).ReturnsAsync($"Submitted [request:{Req(1)}]");
        var conversation = await NewConversation(seeded.Resident1);
        await service.AskAsync(seeded.Resident1, UserRole.Resident, conversation, Ask("Status of my leaking kitchen tap?"), default);

        var reopened = await service.GetConversationAsync(seeded.Resident1, conversation, default);
        Assert.Equal(["User", "Assistant"], reopened.Messages.Select(m => m.Role.ToString()));
        Assert.Single(reopened.Messages[1].Sources);
        Assert.StartsWith("Status of my leaking", reopened.Conversation.Title);

        await service.DeleteConversationAsync(seeded.Resident1, conversation, default);
        Assert.Equal(0, await seeded.Db.ChatMessages.CountAsync());
    }

    // ---------- Following citations ----------
    [Fact]
    public async Task Following_an_older_citation_rechecks_access_to_the_record_at_that_moment()
    {
        var own = await service.GetSourceAsync(seeded.Resident1, UserRole.Resident, $"request:{Req(1)}", default);
        Assert.Equal(Req(1), own.RequestId);

        var foreign = await Assert.ThrowsAsync<AppException>(() => service.GetSourceAsync(seeded.Resident1, UserRole.Resident, $"request:{Req(5)}", default));
        Assert.Equal(404, foreign.StatusCode);

        var note = await seeded.Db.WorkUpdates.FirstAsync(w => w.RequestId == Req(5));
        await Assert.ThrowsAsync<AppException>(() => service.GetSourceAsync(seeded.Resident1, UserRole.Resident, $"work:{note.Id}", default)); // work note of someone else's request

        // After reassignment away from tech1, tech1 loses access to a citation that was valid earlier.
        var before = await service.GetSourceAsync(seeded.Tech1, UserRole.Technician, $"request:{Req(5)}", default);
        Assert.NotNull(before);
        var request = await seeded.Db.Requests.SingleAsync(r => r.Id == Req(5)); request.TechnicianId = seeded.Tech2; await seeded.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<AppException>(() => service.GetSourceAsync(seeded.Tech1, UserRole.Technician, $"request:{Req(5)}", default));
    }
}
