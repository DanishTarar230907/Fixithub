using System.Text.Json;
using FixItHub.Application;

namespace MauiApp3.Services;

public sealed class TokenStore : ITokenStore
{
    private const string AccessKey = "fixithub.access-token";
    private const string RefreshKey = "fixithub.refresh-token";
    private const string UserKey = "fixithub.user";
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Raised after tokens are saved or cleared so UI/auth state can refresh.</summary>
    public event Action? Changed;

    public async Task SaveAsync(TokenResponse response)
    {
        await gate.WaitAsync();
        try
        {
            await SecureStorage.SetAsync(AccessKey, response.AccessToken);
            await SecureStorage.SetAsync(RefreshKey, response.RefreshToken);
            await SecureStorage.SetAsync(UserKey, JsonSerializer.Serialize(response));
        }
        finally { gate.Release(); }
        Changed?.Invoke();
    }

    public async Task<TokenResponse?> GetAsync()
    {
        try
        {
            var json = await SecureStorage.GetAsync(UserKey);
            return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<TokenResponse>(json);
        }
        catch (Exception) { await ClearAsync(); return null; }
    }

    public Task<string?> AccessAsync() => SecureStorage.GetAsync(AccessKey);
    public Task<string?> RefreshAsync() => SecureStorage.GetAsync(RefreshKey);

    public async Task ClearAsync()
    {
        await gate.WaitAsync();
        try { SecureStorage.Remove(AccessKey); SecureStorage.Remove(RefreshKey); SecureStorage.Remove(UserKey); }
        finally { gate.Release(); }
        Changed?.Invoke();
    }
}
