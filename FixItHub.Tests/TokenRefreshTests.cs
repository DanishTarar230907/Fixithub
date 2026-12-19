using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FixItHub.Application;
using MauiApp3.Services;

namespace FixItHub.Tests;

public sealed class TokenRefreshTests
{
    private static readonly Uri Api = new("http://api.test/");

    private sealed class MemoryTokenStore(TokenResponse? initial) : ITokenStore
    {
        private TokenResponse? current = initial;
        public int Clears;
        public Task SaveAsync(TokenResponse response) { current = response; return Task.CompletedTask; }
        public Task<TokenResponse?> GetAsync() => Task.FromResult(current);
        public Task<string?> AccessAsync() => Task.FromResult(current?.AccessToken);
        public Task<string?> RefreshAsync() => Task.FromResult(current?.RefreshToken);
        public Task ClearAsync() { current = null; Clears++; return Task.CompletedTask; }
    }

    /// <summary>The "server": only the bearer token <c>fresh-access</c> is accepted; everything else is 401.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            var ok = request.Headers.Authorization is { Scheme: "Bearer", Parameter: "fresh-access" };
            return Task.FromResult(new HttpResponseMessage(ok ? HttpStatusCode.OK : HttpStatusCode.Unauthorized));
        }
    }

    private sealed class FakeRefreshEndpoint(bool accept) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(150, ct); // widen the window so concurrent callers really overlap
            if (!accept) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new TokenResponse("fresh-access", "fresh-refresh", DateTime.UtcNow.AddMinutes(15), "u1", "Resident", "Test")) };
        }
    }

    private static TokenResponse Expired() => new("old-access", "old-refresh", DateTime.UtcNow.AddMinutes(-5), "u1", "Resident", "Test");

    private static HttpClient Client(MemoryTokenStore tokens, FakeApi api, FakeRefreshEndpoint refresh) =>
        new(new ApiAuthenticationHandler(tokens, Api, refresh) { InnerHandler = api }) { BaseAddress = Api };

    [Fact]
    public async Task Expired_access_token_is_refreshed_once_and_the_request_retried()
    {
        var tokens = new MemoryTokenStore(Expired()); var api = new FakeApi(); var refresh = new FakeRefreshEndpoint(true);
        using var http = Client(tokens, api, refresh);

        var response = await http.GetAsync("api/requests");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, refresh.Calls);
        Assert.Equal(2, api.Calls); // original 401 + one retry
        Assert.Equal("fresh-access", await tokens.AccessAsync());
        Assert.Equal("fresh-refresh", await tokens.RefreshAsync());
    }

    [Fact]
    public async Task Ten_concurrent_requests_with_an_expired_token_trigger_a_single_refresh()
    {
        var tokens = new MemoryTokenStore(Expired()); var api = new FakeApi(); var refresh = new FakeRefreshEndpoint(true);
        using var http = Client(tokens, api, refresh);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => http.GetAsync("api/requests")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, refresh.Calls);
        Assert.Equal(0, tokens.Clears);
    }

    [Fact]
    public async Task Rejected_refresh_token_clears_the_session_and_surfaces_the_401()
    {
        var tokens = new MemoryTokenStore(Expired()); var api = new FakeApi(); var refresh = new FakeRefreshEndpoint(false);
        using var http = Client(tokens, api, refresh);

        var response = await http.GetAsync("api/requests");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, refresh.Calls);
        Assert.Null(await tokens.GetAsync());
        Assert.Equal(1, tokens.Clears);
    }

    [Fact]
    public async Task Failed_login_is_not_retried_or_refreshed()
    {
        var tokens = new MemoryTokenStore(Expired()); var api = new FakeApi(); var refresh = new FakeRefreshEndpoint(true);
        using var http = Client(tokens, api, refresh);

        var response = await http.PostAsJsonAsync("api/auth/login", new LoginRequest { Email = "a@b.c", Password = "x" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, refresh.Calls);
        Assert.Equal(1, api.Calls);
    }
}
