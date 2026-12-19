using FixItHub.Application;

namespace FixItHub.Client.Services;

/// <summary>Wraps the real network state with a manual "simulate offline" switch, used to demonstrate online/offline reads without leaving Wi-Fi.</summary>
public sealed class SwitchableNetworkState(INetworkState inner) : INetworkState
{
    public bool ForceOffline { get; set; }
    public bool IsOnline => !ForceOffline && inner.IsOnline;
}
