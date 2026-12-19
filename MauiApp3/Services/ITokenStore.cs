using FixItHub.Application;

namespace MauiApp3.Services;

/// <summary>Session token storage used by the HTTP pipeline; abstracted so refresh behaviour can be tested without the MAUI runtime.</summary>
public interface ITokenStore
{
    Task SaveAsync(TokenResponse response);
    Task<TokenResponse?> GetAsync();
    Task<string?> AccessAsync();
    Task<string?> RefreshAsync();
    Task ClearAsync();
}
