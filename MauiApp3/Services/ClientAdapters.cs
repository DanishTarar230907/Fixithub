using FixItHub.Application;
using FixItHub.Domain;

namespace MauiApp3.Services;

/// <summary>MAUI Essentials connectivity behind the INetworkState abstraction used by the read strategy selector.</summary>
public sealed class ConnectivityNetworkState(IConnectivity connectivity) : INetworkState
{
    public bool IsOnline => connectivity.NetworkAccess == NetworkAccess.Internet;
}

/// <summary>The signed-in user from secure storage, so cached records are scoped to their owner.</summary>
public sealed class TokenStoreCurrentUser(TokenStore tokens) : ICurrentUser
{
    public async Task<CurrentUser?> GetAsync(CancellationToken cancellationToken = default)
    {
        var session = await tokens.GetAsync();
        return session is not null && Guid.TryParse(session.UserId, out var id) && Enum.TryParse<UserRole>(session.Role, out var role) ? new CurrentUser(id, role) : null;
    }
}
