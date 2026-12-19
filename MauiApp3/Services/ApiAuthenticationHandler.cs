using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FixItHub.Application;

namespace MauiApp3.Services;

/// <param name="refreshHandler">Optional transport for the refresh call (tests); defaults to a normal HttpClientHandler.</param>
public sealed class ApiAuthenticationHandler(ITokenStore tokens, Uri apiBaseAddress, HttpMessageHandler? refreshHandler = null) : DelegatingHandler
{
    private readonly SemaphoreSlim refreshGate = new(1, 1);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var isAuthRequest = request.RequestUri?.AbsolutePath.Contains("/api/auth/", StringComparison.OrdinalIgnoreCase) == true;
        var access = await tokens.AccessAsync();
        if (!string.IsNullOrWhiteSpace(access)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized || isAuthRequest || request.Headers.Contains("X-FixItHub-Retry")) return response;

        await refreshGate.WaitAsync(cancellationToken);
        try
        {
            var latestAccess = await tokens.AccessAsync();
            if (!string.IsNullOrWhiteSpace(latestAccess) && !string.Equals(latestAccess, access, StringComparison.Ordinal))
            {
                response.Dispose();
                using var alreadyRefreshedRetry = await CloneAsync(request, cancellationToken);
                alreadyRefreshedRetry.Headers.Add("X-FixItHub-Retry", "true");
                alreadyRefreshedRetry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", latestAccess);
                return await base.SendAsync(alreadyRefreshedRetry, cancellationToken);
            }
            var current = await tokens.GetAsync();
            var refresh = await tokens.RefreshAsync();
            if (current is null || string.IsNullOrWhiteSpace(refresh)) { await tokens.ClearAsync(); return response; }
            using var refreshClient = new HttpClient(refreshHandler ?? new HttpClientHandler(), disposeHandler: refreshHandler is null) { BaseAddress = apiBaseAddress };
            using var refreshResponse = await refreshClient.PostAsJsonAsync("api/auth/refresh", new RefreshRequest(refresh), cancellationToken);
            if (!refreshResponse.IsSuccessStatusCode) { await tokens.ClearAsync(); return response; }
            var renewed = await refreshResponse.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: cancellationToken);
            if (renewed is null) { await tokens.ClearAsync(); return response; }
            await tokens.SaveAsync(renewed);
            response.Dispose();
            using var retry = await CloneAsync(request, cancellationToken);
            retry.Headers.Add("X-FixItHub-Retry", "true");
            retry.Headers.Authorization = new AuthenticationHeaderValue("Bearer", renewed.AccessToken);
            return await base.SendAsync(retry, cancellationToken);
        }
        finally { refreshGate.Release(); }
    }

    private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage source, CancellationToken cancellationToken)
    {
        var clone = new HttpRequestMessage(source.Method, source.RequestUri);
        foreach (var header in source.Headers) clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        if (source.Content is not null) clone.Content = new StreamContent(await source.Content.ReadAsStreamAsync(cancellationToken));
        return clone;
    }
}
