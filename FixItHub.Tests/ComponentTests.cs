using Bunit;
using FixItHub.Application;
using FixItHub.Client.Components;
using FixItHub.Client.Services;
using FixItHub.Domain;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace FixItHub.Tests;

/// <summary>Module 4: Razor component tests, run with bUnit outside the MAUI native host. All services are mocked.</summary>
public sealed class RequestListViewTests : BunitContext
{
    private readonly Mock<IRequestReadService> reads = new();
    public RequestListViewTests() { Services.AddSingleton(reads.Object); }

    private static ReadResult<IReadOnlyList<RequestSummaryDto>> Result(DataSource source, bool stale = false, string? notice = null, params RequestSummaryDto[] items) =>
        new(items, source, new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc), stale, notice);

    [Fact]
    public void Shows_a_loading_spinner_until_the_read_completes_then_the_requests()
    {
        var gate = new TaskCompletionSource<ReadResult<IReadOnlyList<RequestSummaryDto>>>();
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), false, It.IsAny<CancellationToken>())).Returns(gate.Task);

        var cut = Render<RequestListView>();
        Assert.NotEmpty(cut.FindAll(".fx-skel"));                   // loading
        Assert.Empty(cut.FindAll("article"));

        gate.SetResult(Result(DataSource.Remote, items: Dto.Summary("Leaking tap")));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".fx-skel")));
        Assert.Contains("Leaking tap", cut.Markup);
        Assert.Contains("Remote", cut.Find(".fx-datasource").TextContent);
    }

    [Fact]
    public void Shows_an_empty_state_when_the_server_has_no_requests()
    {
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(Result(DataSource.Remote));
        var cut = Render<RequestListView>(p => p.Add(c => c.EmptyMessage, "Report your first issue."));
        cut.WaitForAssertion(() => Assert.Contains("No requests yet", cut.Markup));
        Assert.Contains("Report your first issue.", cut.Markup);
    }

    [Fact]
    public void Shows_a_distinct_empty_state_when_offline_and_nothing_is_saved()
    {
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), false, It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ReadResult<IReadOnlyList<RequestSummaryDto>>(null, DataSource.OfflineStale, DateTime.UtcNow, true, "No saved data on this device yet."));
        var cut = Render<RequestListView>();
        cut.WaitForAssertion(() => Assert.Contains("Nothing saved on this device", cut.Markup));
        Assert.Contains("Offline/Stale", cut.Markup);
    }

    [Fact]
    public void Labels_offline_data_with_its_retrieval_timestamp_and_a_stale_marker()
    {
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), false, It.IsAny<CancellationToken>()))
             .ReturnsAsync(Result(DataSource.OfflineStale, stale: true, notice: "The server is unreachable. Showing the saved copy.", Dto.Summary("Saved tap")));

        var cut = Render<RequestListView>();

        cut.WaitForAssertion(() => Assert.Contains("Saved tap", cut.Markup));
        var badge = cut.Find(".fx-datasource");
        Assert.Contains("Offline/Stale", badge.TextContent);
        Assert.Contains("Stale", badge.TextContent);
        Assert.Contains(new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc).ToLocalTime().ToString("g"), badge.TextContent);
        Assert.Contains("Showing the saved copy", cut.Find(".alert").TextContent);
    }

    [Fact]
    public void A_failed_api_response_shows_an_error_stops_the_spinner_and_retry_loads_the_data_once_more()
    {
        reads.SetupSequence(r => r.ListAsync(It.IsAny<RequestQuery>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
             .ThrowsAsync(new RemoteReadException("The server could not complete the request. (HTTP 500)"))
             .ReturnsAsync(Result(DataSource.Remote, items: Dto.Summary("Recovered tap")));

        var cut = Render<RequestListView>();

        cut.WaitForAssertion(() => Assert.Contains("HTTP 500", cut.Find(".alert-danger").TextContent));   // error visible
        Assert.Empty(cut.FindAll(".fx-skel"));                                                             // spinner stopped
        Assert.Empty(cut.FindAll("article"));

        cut.Find("button:contains('Retry')").Click();

        cut.WaitForAssertion(() => Assert.Contains("Recovered tap", cut.Markup));
        Assert.Empty(cut.FindAll(".alert-danger"));
        reads.Verify(r => r.ListAsync(It.IsAny<RequestQuery>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public void An_unexpected_exception_also_stops_the_spinner_and_offers_retry()
    {
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("socket closed"));
        var cut = Render<RequestListView>();
        cut.WaitForAssertion(() => Assert.Contains("Cannot reach the FixItHub server", cut.Find(".alert-danger").TextContent));
        Assert.Empty(cut.FindAll(".fx-skel"));
        Assert.NotEmpty(cut.FindAll("button:contains('Retry')"));
    }

    [Fact]
    public void Refresh_asks_the_read_service_to_bypass_the_client_cache()
    {
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result(DataSource.LocalCache, items: Dto.Summary()));
        var cut = Render<RequestListView>();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".fx-skel")));

        cut.Find("button:contains('Refresh')").Click();

        reads.Verify(r => r.ListAsync(It.IsAny<RequestQuery>(), true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void An_authorization_failure_is_reported_to_the_page_instead_of_showing_data()
    {
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ReadAuthorizationException(forbidden: true));
        bool? forbidden = null;

        var cut = Render<RequestListView>(p => p.Add(c => c.OnAuthorizationFailed, EventCallback.Factory.Create<bool>(this, f => forbidden = f)));

        cut.WaitForAssertion(() => Assert.True(forbidden));
        Assert.Empty(cut.FindAll("article"));
        Assert.Empty(cut.FindAll(".alert"));
    }

    [Fact]
    public void Opening_a_card_raises_the_callback_with_the_request_id()
    {
        var item = Dto.Summary("Click me");
        reads.Setup(r => r.ListAsync(It.IsAny<RequestQuery>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(Result(DataSource.Remote, items: item));
        Guid? opened = null;
        var cut = Render<RequestListView>(p => p.Add(c => c.OnOpen, EventCallback.Factory.Create<Guid>(this, id => opened = id)));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll("article")));
        cut.Find("article").Click();
        Assert.Equal(item.Id, opened);
    }
}

public sealed class DataSourceBadgeTests : BunitContext
{
    [Theory]
    [InlineData(DataSource.Remote, "Remote")]
    [InlineData(DataSource.LocalCache, "Local Cache")]
    [InlineData(DataSource.OfflineStale, "Offline/Stale")]
    public void Renders_the_label_for_each_source(DataSource source, string label)
    {
        var cut = Render<DataSourceBadge>(p => p.Add(c => c.Source, source).Add(c => c.RetrievedAtUtc, DateTime.UtcNow));
        Assert.Contains(label, cut.Markup);
        Assert.Contains("Retrieved", cut.Markup);
    }
}

public sealed class AssistantChatTests : BunitContext
{
    private readonly Mock<IAssistantClient> client = new();
    private static readonly Guid ConversationId = Guid.NewGuid();
    public AssistantChatTests() { Services.AddSingleton(client.Object); }

    private static ChatMessageDto Msg(ChatRole role, string text, params SourceRefDto[] sources) => new(Guid.NewGuid(), role, text, sources, DateTime.UtcNow);

    private IRenderedComponent<AssistantChat> RenderChat(Guid? id = null, Action<ComponentParameterCollectionBuilder<AssistantChat>>? more = null) =>
        Render<AssistantChat>(p => { p.Add(c => c.ConversationId, id); more?.Invoke(p); });

    private static void Type(IRenderedComponent<AssistantChat> cut, string text) => cut.Find("textarea").Input(text);
    private static void Send(IRenderedComponent<AssistantChat> cut) => cut.Find("form").Submit();

    [Fact]
    public void A_successful_exchange_shows_the_answer_as_markdown_with_numbered_source_links()
    {
        var source = new SourceRefDto("request:abc", "request", "Leaking kitchen tap");
        client.Setup(c => c.AskAsync(ConversationId, It.IsAny<AskRequest>(), It.IsAny<CancellationToken>()))
              .ReturnsAsync((Guid _, AskRequest r, CancellationToken _) => new AskResponse(Msg(ChatRole.User, r.Question), Msg(ChatRole.Assistant, "Your tap is **Submitted** [1].\n\n- Technician: not assigned", source), true));
        client.Setup(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ConversationDetailDto(new ConversationDto(ConversationId, "t", DateTime.UtcNow, DateTime.UtcNow), []));
        SourceRefDto? clicked = null;
        var cut = RenderChat(ConversationId, p => p.Add(c => c.OnSourceSelected, EventCallback.Factory.Create<SourceRefDto>(this, s => clicked = s)));

        Type(cut, "What is the status of my tap?");
        Send(cut);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".fx-msg-assistant")));
        Assert.Equal("Submitted", cut.Find(".fx-msg-assistant strong").TextContent);
        Assert.Single(cut.FindAll(".fx-msg-assistant li"));
        Assert.Contains("What is the status of my tap?", cut.Find(".fx-msg-user").TextContent);
        var sourceButton = cut.Find(".fx-source");
        Assert.Contains("[1] Leaking kitchen tap", sourceButton.TextContent);
        sourceButton.Click();
        Assert.Equal("request:abc", clicked!.Id);
        Assert.Equal("", cut.Find("textarea").GetAttribute("value") ?? "");   // input cleared after success
    }

    [Fact]
    public void Persisted_conversation_history_is_loaded_and_displayed_when_reopened()
    {
        client.Setup(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ConversationDetailDto(
            new ConversationDto(ConversationId, "Tap", DateTime.UtcNow, DateTime.UtcNow),
            [Msg(ChatRole.User, "Earlier question"), Msg(ChatRole.Assistant, "Earlier *answer*", new SourceRefDto("kb:kb-cancellation", "knowledge", "Cancelling a request"))]));

        var cut = RenderChat(ConversationId);

        cut.WaitForAssertion(() => Assert.Contains("Earlier question", cut.Markup));
        Assert.Equal("answer", cut.Find(".fx-msg-assistant em").TextContent);
        Assert.Contains("Cancelling a request", cut.Find(".fx-source").TextContent);
        Assert.Empty(cut.FindAll(".fx-skel"));
    }

    [Fact]
    public void Failed_history_loading_shows_an_error_stops_the_spinner_and_can_be_retried()
    {
        client.SetupSequence(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>()))
              .ThrowsAsync(new AssistantException("Cannot reach the FixItHub server."))
              .ReturnsAsync(new ConversationDetailDto(new ConversationDto(ConversationId, "t", DateTime.UtcNow, DateTime.UtcNow), [Msg(ChatRole.User, "Back again")]));

        var cut = RenderChat(ConversationId);

        cut.WaitForAssertion(() => Assert.Contains("Cannot reach", cut.Find(".alert-danger").TextContent));
        Assert.Empty(cut.FindAll(".fx-skel"));
        cut.Find("button:contains('Retry loading')").Click();
        cut.WaitForAssertion(() => Assert.Contains("Back again", cut.Markup));
    }

    [Fact]
    public void A_failed_send_keeps_the_question_recovers_the_controls_and_a_retry_does_not_duplicate_messages()
    {
        client.Setup(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ConversationDetailDto(new ConversationDto(ConversationId, "t", DateTime.UtcNow, DateTime.UtcNow), []));
        var sent = new List<AskRequest>();
        var calls = 0;
        client.Setup(c => c.AskAsync(ConversationId, It.IsAny<AskRequest>(), It.IsAny<CancellationToken>()))
              .Returns((Guid _, AskRequest r, CancellationToken _) =>
              {
                  sent.Add(r);
                  if (++calls == 1) throw new AssistantException("The assistant is temporarily unavailable. Your question was saved; please retry.", 503);
                  return Task.FromResult(new AskResponse(Msg(ChatRole.User, r.Question), Msg(ChatRole.Assistant, "Done [1]", new SourceRefDto("kb:x", "knowledge", "Policy")), true));
              });
        var cut = RenderChat(ConversationId);

        Type(cut, "Can I cancel my request?");
        Send(cut);

        cut.WaitForAssertion(() => Assert.Contains("temporarily unavailable", cut.Find(".alert-danger").TextContent));    // error visible
        Assert.Null(cut.Find("textarea").GetAttribute("disabled"));                                                      // controls recovered
        Assert.Null(cut.Find("button[type=submit]").GetAttribute("disabled"));
        Assert.Equal("Retry", cut.Find("button[type=submit]").TextContent.Trim());
        Assert.Equal("Can I cancel my request?", cut.Find("textarea").GetAttribute("value"));                            // question preserved
        Assert.Empty(cut.FindAll(".fx-msg-assistant"));
        Assert.Single(cut.FindAll(".fx-msg-user"));                                                              // only the pending bubble

        Send(cut); // retry

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".fx-msg-assistant")));
        Assert.Equal(2, sent.Count);
        Assert.Equal(sent[0].ClientMessageId, sent[1].ClientMessageId);                                                  // same turn id => server dedupes
        Assert.Single(cut.FindAll(".fx-msg-user"));                                                              // exactly one question bubble
        Assert.Single(cut.FindAll(".fx-msg-assistant"));
        Assert.Empty(cut.FindAll(".alert-danger"));
    }

    [Fact]
    public void A_timeout_is_shown_as_an_error_and_the_send_button_is_enabled_again()
    {
        client.Setup(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ConversationDetailDto(new ConversationDto(ConversationId, "t", DateTime.UtcNow, DateTime.UtcNow), []));
        client.Setup(c => c.AskAsync(ConversationId, It.IsAny<AskRequest>(), It.IsAny<CancellationToken>())).ThrowsAsync(new AssistantException("The server did not respond in time."));
        var cut = RenderChat(ConversationId);

        Type(cut, "Status?");
        Send(cut);

        cut.WaitForAssertion(() => Assert.Contains("did not respond in time", cut.Find(".alert-danger").TextContent));
        Assert.Empty(cut.FindAll(".fx-typing"));
        Assert.Null(cut.Find("button[type=submit]").GetAttribute("disabled"));
    }

    [Fact]
    public void While_waiting_the_page_shows_a_thinking_indicator_and_blocks_a_second_submission()
    {
        client.Setup(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ConversationDetailDto(new ConversationDto(ConversationId, "t", DateTime.UtcNow, DateTime.UtcNow), []));
        var gate = new TaskCompletionSource<AskResponse>();
        client.Setup(c => c.AskAsync(ConversationId, It.IsAny<AskRequest>(), It.IsAny<CancellationToken>())).Returns(gate.Task);
        var cut = RenderChat(ConversationId);

        Type(cut, "Status?");
        Send(cut);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".fx-typing")));
        Assert.NotNull(cut.Find("button[type=submit]").GetAttribute("disabled"));
        Send(cut); // ignored while sending
        client.Verify(c => c.AskAsync(ConversationId, It.IsAny<AskRequest>(), It.IsAny<CancellationToken>()), Times.Once);

        gate.SetResult(new AskResponse(Msg(ChatRole.User, "Status?"), Msg(ChatRole.Assistant, "Insufficient"), false));
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".fx-typing")));
    }

    [Fact]
    public void The_first_question_creates_a_conversation_and_reports_its_id()
    {
        var created = new ConversationDto(Guid.NewGuid(), "New", DateTime.UtcNow, DateTime.UtcNow);
        client.Setup(c => c.CreateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(created);
        client.Setup(c => c.AskAsync(created.Id, It.IsAny<AskRequest>(), It.IsAny<CancellationToken>()))
              .ReturnsAsync((Guid _, AskRequest r, CancellationToken _) => new AskResponse(Msg(ChatRole.User, r.Question), Msg(ChatRole.Assistant, "Hello"), false));
        Guid? reported = null;
        var cut = RenderChat(null, p => p.Add(c => c.OnConversationChanged, EventCallback.Factory.Create<Guid>(this, id => reported = id)));

        Type(cut, "Hi there");
        Send(cut);

        cut.WaitForAssertion(() => Assert.Equal(created.Id, reported));
        Assert.Contains("Hello", cut.Markup);
    }

    [Fact]
    public void Raw_html_and_unsafe_links_in_an_answer_are_neutralised()
    {
        client.Setup(c => c.GetAsync(ConversationId, It.IsAny<CancellationToken>())).ReturnsAsync(new ConversationDetailDto(
            new ConversationDto(ConversationId, "x", DateTime.UtcNow, DateTime.UtcNow),
            [Msg(ChatRole.Assistant, "<script>alert(1)</script> <img src=x onerror=alert(2)> [click](javascript:alert(3)) [ok](https://example.org)")]));

        var cut = RenderChat(ConversationId);

        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".fx-msg-assistant")));
        Assert.Empty(cut.FindAll("script"));
        Assert.Empty(cut.FindAll("img"));
        var hrefs = cut.FindAll(".fx-msg-assistant a").Select(a => a.GetAttribute("href")).ToList();
        Assert.Contains("#", hrefs);
        Assert.Contains("https://example.org", hrefs);
        Assert.DoesNotContain(hrefs, h => h!.StartsWith("javascript", StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class ConversationListTests : BunitContext
{
    private static readonly ConversationDto A = new(Guid.NewGuid(), "Tap question", DateTime.UtcNow, DateTime.UtcNow);

    [Fact]
    public void Lists_conversations_and_raises_create_and_select_callbacks()
    {
        var created = false; Guid? selected = null;
        var cut = Render<ConversationList>(p => p.Add(c => c.Conversations, [A])
            .Add(c => c.OnCreate, EventCallback.Factory.Create(this, () => created = true))
            .Add(c => c.OnSelect, EventCallback.Factory.Create<Guid>(this, id => selected = id)));

        cut.Find("button:contains('New')").Click();
        cut.Find(".fx-convo-open").Click();

        Assert.True(created);
        Assert.Equal(A.Id, selected);
    }

    [Fact]
    public void Deleting_requires_confirmation_and_cancel_keeps_the_conversation()
    {
        Guid? deleted = null;
        var cut = Render<ConversationList>(p => p.Add(c => c.Conversations, [A]).Add(c => c.OnDelete, EventCallback.Factory.Create<Guid>(this, id => deleted = id)));

        cut.Find("button[aria-label^='Delete conversation']").Click();
        Assert.Contains("permanently removed", cut.Markup);
        cut.Find(".fx-modal button:contains('Cancel')").Click();
        Assert.Null(deleted);

        cut.Find("button[aria-label^='Delete conversation']").Click();
        cut.Find(".fx-modal button:contains('Delete')").Click();
        Assert.Equal(A.Id, deleted);
    }

    [Fact]
    public void Shows_an_empty_hint_when_there_are_no_conversations()
    {
        var cut = Render<ConversationList>();
        Assert.Contains("No conversations yet", cut.Markup);
    }
}

public sealed class SafeMarkdownTests
{
    [Theory]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("JaVaScRiPt:alert(1)", false)]
    [InlineData("java\tscript:alert(1)", false)]
    [InlineData("data:text/html;base64,AAAA", false)]
    [InlineData("vbscript:msgbox(1)", false)]
    [InlineData("file:///c:/windows", false)]
    [InlineData("//evil.example/x", false)]
    [InlineData("https://example.org/a", true)]
    [InlineData("http://example.org", true)]
    [InlineData("mailto:help@example.org", true)]
    public void Only_http_https_and_mailto_links_are_allowed(string url, bool safe) => Assert.Equal(safe, SafeMarkdown.IsSafe(url));

    [Fact]
    public void Lists_emphasis_and_links_render_while_html_and_images_do_not()
    {
        var html = SafeMarkdown.ToHtml("**bold** and *em*\n\n1. one\n2. two\n\n![pic](https://example.org/x.png) <b>raw</b>");
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("<ol>", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("&lt;b&gt;", html);
    }
}
