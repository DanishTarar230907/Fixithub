using FixItHub.Application;
using FixItHub.Client.Services;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace FixItHub.Tests;

/// <summary>Module 1: remote/local strategy selection, cached fallback, authorization failures and the logging decorator.</summary>
public sealed class StrategyAndDecoratorTests
{
    private static readonly CurrentUser User = new(Guid.NewGuid(), FixItHub.Domain.UserRole.Resident);
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly Mock<INetworkState> network = new();
    private readonly Mock<IRequestReadStrategy> remote = new();
    private readonly Mock<IRequestReadStrategy> local = new();
    private readonly Mock<IClientReadCache> cache = new();
    private readonly Mock<ICurrentUser> current = new();

    public StrategyAndDecoratorTests()
    {
        current.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(User);
        cache.Setup(c => c.GetAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((ReadCacheEntry?)null);
    }

    private IRequestReadService CreateService()
    {
        var selector = new Mock<IRequestReadStrategySelector>();
        selector.Setup(s => s.Select()).Returns(() => network.Object.IsOnline ? remote.Object : local.Object);
        selector.SetupGet(s => s.Local).Returns(local.Object);
        return new RequestReadService(selector.Object, cache.Object, current.Object, network.Object, clock);
    }

    private static ReadResult<IReadOnlyList<RequestSummaryDto>> List(DataSource source, params RequestSummaryDto[] items) =>
        new(items, source, DateTime.UtcNow, false);

    [Fact]
    public async Task Online_reads_use_the_remote_strategy_and_offline_reads_use_the_local_strategy()
    {
        remote.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(List(DataSource.Remote, Dto.Summary("Remote item")));
        local.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(List(DataSource.LocalCache, Dto.Summary("Saved item")));
        var service = CreateService();

        network.SetupGet(n => n.IsOnline).Returns(true);
        var online = await service.ListAsync(new RequestQuery());
        network.SetupGet(n => n.IsOnline).Returns(false);
        var offline = await service.ListAsync(new RequestQuery());

        Assert.Equal(DataSource.Remote, online.Source);
        Assert.Equal("Remote item", online.Data![0].Title);
        Assert.Equal(DataSource.OfflineStale, offline.Source); // same call, different strategy, labelled stale
        Assert.True(offline.IsStale);
        Assert.Equal("Saved item", offline.Data![0].Title);
        remote.Verify(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()), Times.Once);
        local.Verify(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Offline_with_no_saved_data_returns_an_empty_result_with_a_message_instead_of_failing()
    {
        network.SetupGet(n => n.IsOnline).Returns(false);
        local.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ReadResult<IReadOnlyList<RequestSummaryDto>>(null, DataSource.LocalCache, clock.GetUtcNow().UtcDateTime, true, "No saved data on this device yet."));

        var result = await CreateService().ListAsync(new RequestQuery());

        Assert.False(result.HasData);
        Assert.Equal("No saved data on this device yet.", result.Notice);
        remote.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_remote_timeout_falls_back_to_the_saved_copy_with_a_clear_label()
    {
        network.SetupGet(n => n.IsOnline).Returns(true);
        remote.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteReadException("timeout", isTimeout: true));
        local.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(List(DataSource.LocalCache, Dto.Summary("Saved item")));

        var result = await CreateService().ListAsync(new RequestQuery());

        Assert.Equal(DataSource.OfflineStale, result.Source);
        Assert.True(result.IsStale);
        Assert.Contains("did not respond in time", result.Notice);
        Assert.Single(result.Data!);
    }

    [Fact]
    public async Task A_remote_failure_with_nothing_saved_surfaces_the_error_so_the_page_can_offer_retry()
    {
        network.SetupGet(n => n.IsOnline).Returns(true);
        remote.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>())).ThrowsAsync(new RemoteReadException("HTTP 500"));
        local.Setup(s => s.ListAsync(User, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(new ReadResult<IReadOnlyList<RequestSummaryDto>>(null, DataSource.LocalCache, DateTime.UtcNow, true));

        await Assert.ThrowsAsync<RemoteReadException>(() => CreateService().ListAsync(new RequestQuery()));
    }

    [Fact]
    public async Task Authorization_failures_are_rethrown_and_never_answered_from_the_cache()
    {
        network.SetupGet(n => n.IsOnline).Returns(true);
        remote.Setup(s => s.GetAsync(User, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new ReadAuthorizationException(forbidden: true));

        var error = await Assert.ThrowsAsync<ReadAuthorizationException>(() => CreateService().GetAsync(Guid.NewGuid()));

        Assert.True(error.Forbidden);
        local.Verify(s => s.GetAsync(It.IsAny<CurrentUser>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never); // no "successful cached response"
    }

    [Fact]
    public async Task Signed_out_reads_are_treated_as_an_authentication_failure()
    {
        current.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync((CurrentUser?)null);
        await Assert.ThrowsAsync<ReadAuthorizationException>(() => CreateService().ListAsync(new RequestQuery()));
        cache.VerifyNoOtherCalls();
    }

    // ---------- Decorator ----------
    private (LoggingRequestReadService Decorator, InMemoryOperationLog Log, Mock<IRequestReadService> Inner) CreateDecorator()
    {
        var inner = new Mock<IRequestReadService>();
        var log = new InMemoryOperationLog();
        return (new LoggingRequestReadService(inner.Object, log, clock), log, inner);
    }

    [Fact]
    public async Task Decorator_records_source_outcome_and_elapsed_time_and_returns_the_same_result()
    {
        var (decorator, log, inner) = CreateDecorator();
        var expected = List(DataSource.Remote, Dto.Summary());
        inner.Setup(s => s.ListAsync(It.IsAny<RequestQuery>(), false, It.IsAny<CancellationToken>()))
             .Returns(async () => { clock.Advance(TimeSpan.FromMilliseconds(250)); await Task.Yield(); return expected; });

        var actual = await decorator.ListAsync(new RequestQuery());

        Assert.Same(expected, actual);
        var entry = Assert.Single(log.Recent());
        Assert.Equal("ListRequests", entry.Operation);
        Assert.Equal("Remote", entry.Source);
        Assert.Equal(OperationOutcome.Success, entry.Outcome);
        Assert.Equal(TimeSpan.FromMilliseconds(250), entry.Elapsed);
    }

    [Fact]
    public async Task Decorator_records_failures_and_rethrows_the_original_exception()
    {
        var (decorator, log, inner) = CreateDecorator();
        var boom = new RemoteReadException("HTTP 503");
        inner.Setup(s => s.GetAsync(It.IsAny<Guid>(), false, It.IsAny<CancellationToken>())).ThrowsAsync(boom);

        var thrown = await Assert.ThrowsAsync<RemoteReadException>(() => decorator.GetAsync(Guid.NewGuid()));

        Assert.Same(boom, thrown);
        var entry = Assert.Single(log.Recent());
        Assert.Equal(OperationOutcome.Failure, entry.Outcome);
        Assert.Equal("GetRequest", entry.Operation);
        Assert.Contains("HTTP 503", entry.Detail);
    }

    [Fact]
    public async Task Decorator_preserves_cancellation_and_logs_it_as_cancelled()
    {
        var (decorator, log, inner) = CreateDecorator();
        using var cts = new CancellationTokenSource();
        inner.Setup(s => s.ListAsync(It.IsAny<RequestQuery>(), false, It.IsAny<CancellationToken>())).Returns<RequestQuery, bool, CancellationToken>(async (_, _, ct) => { cts.Cancel(); await Task.Delay(Timeout.Infinite, ct); return null!; });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => decorator.ListAsync(new RequestQuery(), false, cts.Token));

        Assert.Equal(OperationOutcome.Cancelled, Assert.Single(log.Recent()).Outcome);
    }

    [Fact]
    public void Operation_log_keeps_only_the_most_recent_entries_newest_first()
    {
        var log = new InMemoryOperationLog(capacity: 3);
        for (var i = 1; i <= 5; i++) log.Record(new OperationLogEntry(DateTime.UtcNow, "Op" + i, "Remote", OperationOutcome.Success, TimeSpan.Zero, null));
        Assert.Equal(["Op5", "Op4", "Op3"], log.Recent().Select(e => e.Operation));
    }

    [Fact]
    public void Switchable_network_state_forces_offline_without_changing_consumers()
    {
        var inner = new Mock<INetworkState>(); inner.SetupGet(n => n.IsOnline).Returns(true);
        var state = new SwitchableNetworkState(inner.Object);
        Assert.True(state.IsOnline);
        state.ForceOffline = true;
        Assert.False(state.IsOnline);
    }
}
