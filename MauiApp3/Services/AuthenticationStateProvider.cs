using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace MauiApp3.Services;

public sealed class FixItHubAuthenticationStateProvider : AuthenticationStateProvider
{
    private static readonly ClaimsPrincipal Anonymous = new(new ClaimsIdentity());
    private readonly TokenStore tokens;

    public FixItHubAuthenticationStateProvider(TokenStore tokens)
    {
        this.tokens = tokens;
        // Any save/clear of tokens (login, logout, failed refresh) re-evaluates the signed-in state.
        tokens.Changed += NotifyChanged;
    }

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var token = await tokens.GetAsync();
        if (token is null) return new AuthenticationState(Anonymous);
        // An expired access token is still a valid session while a refresh token exists; the HTTP handler renews it on the next call.
        if (token.ExpiresAtUtc <= DateTime.UtcNow && string.IsNullOrWhiteSpace(token.RefreshToken)) return new AuthenticationState(Anonymous);
        var identity = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, token.UserId),
            new Claim(ClaimTypes.Name, token.DisplayName),
            new Claim(ClaimTypes.Role, token.Role)
        }, "FixItHub");
        return new AuthenticationState(new ClaimsPrincipal(identity));
    }

    public void NotifyChanged() => NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
}
