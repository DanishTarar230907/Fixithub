using System.Net.Http.Json;
using System.Text.Json;
using FixItHub.Application;
using FixItHub.Client.Services;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace FixItHub.Tests;

/// <summary>Module 2 (client side): persistent SQLite read cache, freshness, expiry, refresh, owner scoping, invalidation.</summary>
public sealed class ClientCacheTests : IDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"fixithub-cache-{Guid.NewGuid():N}.db3");
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    private readonly CurrentUser alice = new(Guid.NewGuid(), FixItHub.Domain.UserRole.Resident);
    private readonly CurrentUser bob = new(Guid.NewGuid(), FixItHub.Domain.UserRole.Resident);

    public void Dispose() { try { File.Delete(path); } catch { } }
    private SqliteClientReadCache NewCache() => new(path, clock);
    private static string Payload(params RequestSummaryDto[] items) => JsonSerializer.Serialize(items, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private (RequestReadService Service, Mock<IRequestReadStrategy> Remote) CreateService(SqliteClientReadCache cache, CurrentUser user, bool online = true)
    {
        var remote = new Mock<IRequestReadStrategy>();
        remote.Setup(s => s.ListAsync(user, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()))
              .ReturnsAsync(() => new ReadResult<IReadOnlyList<RequestSummaryDto>>([Dto.Summary("From server")], DataSource.Remote, clock.GetUtcNow().UtcDateTime, false));
        var local = new LocalSqliteRequestStrategy(cache, clock);
        var network = new Mock<INetworkState>(); network.SetupGet(n => n.IsOnline).Returns(online);
        var selector = new Mock<IRequestReadStrategySelector>();
        selector.Setup(s => s.Select()).Returns(() => network.Object.IsOnline ? remote.Object : local);
        selector.SetupGet(s => s.Local).Returns(local);
        var currentUser = new Mock<ICurrentUser>(); currentUser.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return (new RequestReadService(selector.Object, cache, currentUser.Object, network.Object, clock), remote);
    }

    [Fact]
    public async Task A_fresh_entry_satisfies_a_repeated_online_read_without_calling_the_strategy()
    {
        var cache = NewCache();
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(Dto.Summary("Cached")), TimeSpan.FromSeconds(60));
        var (service, remote) = CreateService(cache, alice);

        var result = await service.ListAsync(new RequestQuery());

        Assert.Equal(DataSource.LocalCache, result.Source);
        Assert.False(result.IsStale);
        Assert.Equal("Cached", result.Data![0].Title);
        remote.Verify(s => s.ListAsync(It.IsAny<CurrentUser>(), It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task An_expired_entry_is_refreshed_from_the_strategy_while_online_using_a_controlled_clock()
    {
        var cache = NewCache();
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(Dto.Summary("Old")), TimeSpan.FromSeconds(60));
        var (service, remote) = CreateService(cache, alice);

        clock.Advance(TimeSpan.FromSeconds(61)); // no sleeping
        var result = await service.ListAsync(new RequestQuery());

        Assert.Equal(DataSource.Remote, result.Source);
        Assert.Equal("From server", result.Data![0].Title);
        remote.Verify(s => s.ListAsync(alice, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Refresh_bypasses_a_fresh_entry()
    {
        var cache = NewCache();
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(Dto.Summary("Cached")), TimeSpan.FromSeconds(60));
        var (service, remote) = CreateService(cache, alice);

        var result = await service.ListAsync(new RequestQuery(), forceRefresh: true);

        Assert.Equal(DataSource.Remote, result.Source);
        remote.Verify(s => s.ListAsync(alice, It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Offline_reads_show_expired_data_with_its_original_timestamp_and_a_stale_label()
    {
        var cache = NewCache();
        var savedAt = clock.GetUtcNow().UtcDateTime;
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(Dto.Summary("Saved")), TimeSpan.FromSeconds(60));
        clock.Advance(TimeSpan.FromHours(5));
        var (service, _) = CreateService(cache, alice, online: false);

        var result = await service.ListAsync(new RequestQuery());

        Assert.Equal(DataSource.OfflineStale, result.Source);
        Assert.True(result.IsStale);
        Assert.Equal(savedAt, result.RetrievedAtUtc);
        Assert.Equal("Saved", result.Data![0].Title);
    }

    [Fact]
    public async Task Cached_data_survives_an_app_restart_because_it_is_persisted_in_sqlite()
    {
        await NewCache().SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(Dto.Summary("Persisted")), TimeSpan.FromSeconds(60));

        var afterRestart = NewCache(); // a brand-new connection/instance, as after relaunching the app
        var (service, _) = CreateService(afterRestart, alice, online: false);
        var result = await service.ListAsync(new RequestQuery());

        Assert.Equal("Persisted", result.Data![0].Title);
    }

    [Fact]
    public async Task Cached_records_are_scoped_to_the_signed_in_user()
    {
        var cache = NewCache();
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(Dto.Summary("Alice only")), TimeSpan.FromMinutes(1));
        var (bobService, _) = CreateService(cache, bob, online: false);

        var result = await bobService.ListAsync(new RequestQuery());

        Assert.False(result.HasData);
    }

    [Fact]
    public async Task A_filtered_offline_read_is_answered_by_filtering_the_saved_full_list()
    {
        var cache = NewCache();
        var open = Dto.Summary("Open tap"); var done = Dto.Summary("Done desk", FixItHub.Domain.RequestStatus.Completed);
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), Payload(open, done), TimeSpan.FromMinutes(1));
        var (service, _) = CreateService(cache, alice, online: false);

        var result = await service.ListAsync(new RequestQuery(Status: FixItHub.Domain.RequestStatus.Completed));

        Assert.Equal("Done desk", Assert.Single(result.Data!).Title);
    }

    [Fact]
    public async Task Invalidation_after_a_mutation_drops_lists_and_the_changed_detail_but_not_other_details_or_other_users()
    {
        var cache = NewCache();
        var changed = Guid.NewGuid(); var untouched = Guid.NewGuid();
        await cache.SetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()), "[]", TimeSpan.FromMinutes(1));
        await cache.SetAsync(alice.UserId, RequestCacheKeys.Detail(changed), "{}", TimeSpan.FromMinutes(1));
        await cache.SetAsync(alice.UserId, RequestCacheKeys.Detail(untouched), "{}", TimeSpan.FromMinutes(1));
        await cache.SetAsync(bob.UserId, RequestCacheKeys.List(new RequestQuery()), "[]", TimeSpan.FromMinutes(1));
        var currentUser = new Mock<ICurrentUser>(); currentUser.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(alice);

        await new ReadCacheInvalidator(cache, currentUser.Object).InvalidateRequestAsync(changed);

        Assert.Null(await cache.GetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery())));
        Assert.Null(await cache.GetAsync(alice.UserId, RequestCacheKeys.Detail(changed)));
        Assert.NotNull(await cache.GetAsync(alice.UserId, RequestCacheKeys.Detail(untouched)));
        Assert.NotNull(await cache.GetAsync(bob.UserId, RequestCacheKeys.List(new RequestQuery())));
    }

    [Fact]
    public async Task Logout_clears_only_the_signing_out_users_read_cache()
    {
        var cache = NewCache();
        await cache.SetAsync(alice.UserId, "requests:list:x", "[]", TimeSpan.FromMinutes(1));
        await cache.SetAsync(bob.UserId, "requests:list:x", "[]", TimeSpan.FromMinutes(1));
        var currentUser = new Mock<ICurrentUser>(); currentUser.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(alice);

        await new ReadCacheInvalidator(cache, currentUser.Object).ClearForCurrentUserAsync();

        Assert.Null(await cache.GetAsync(alice.UserId, "requests:list:x"));
        Assert.NotNull(await cache.GetAsync(bob.UserId, "requests:list:x"));
    }

    [Fact]
    public async Task A_successful_remote_read_refreshes_the_persistent_cache()
    {
        var cache = NewCache();
        var handler = new StubHandler(_ => StubHandler.Json(new[] { Dto.Summary("Fresh from API") }));
        var strategy = new RemoteApiRequestStrategy(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, cache, clock, Options.Create(new ReadCacheOptions { FreshSeconds = 30 }));

        var result = await strategy.ListAsync(alice, new RequestQuery(), CancellationToken.None);

        Assert.Equal(DataSource.Remote, result.Source);
        var entry = await cache.GetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery()));
        Assert.NotNull(entry);
        Assert.Equal(clock.GetUtcNow().UtcDateTime.AddSeconds(30), entry!.ExpiresAtUtc);
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.Unauthorized, false)]
    [InlineData(System.Net.HttpStatusCode.Forbidden, true)]
    public async Task Remote_401_and_403_become_authorization_exceptions_and_write_nothing_to_the_cache(System.Net.HttpStatusCode status, bool forbidden)
    {
        var cache = NewCache();
        var strategy = new RemoteApiRequestStrategy(new HttpClient(new StubHandler(_ => new HttpResponseMessage(status))) { BaseAddress = new Uri("https://api.test/") }, cache, clock, Options.Create(new ReadCacheOptions()));

        var error = await Assert.ThrowsAsync<ReadAuthorizationException>(() => strategy.ListAsync(alice, new RequestQuery(), CancellationToken.None));

        Assert.Equal(forbidden, error.Forbidden);
        Assert.Null(await cache.GetAsync(alice.UserId, RequestCacheKeys.List(new RequestQuery())));
    }

    [Fact]
    public async Task A_slow_server_is_reported_as_a_timeout_not_as_a_caller_cancellation()
    {
        var handler = new StubHandler(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(); });
        var strategy = new RemoteApiRequestStrategy(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, NewCache(), TimeProvider.System, Options.Create(new ReadCacheOptions { RemoteTimeoutSeconds = 1 }));

        var error = await Assert.ThrowsAsync<RemoteReadException>(() => strategy.ListAsync(alice, new RequestQuery(), CancellationToken.None));

        Assert.True(error.IsTimeout);
    }
}

internal sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : this((r, _) => Task.FromResult(respond(r))) { }
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { Calls++; return respond(request, cancellationToken); }
    public static HttpResponseMessage Json<T>(T value) => new(System.Net.HttpStatusCode.OK) { Content = JsonContent.Create(value) };
}
