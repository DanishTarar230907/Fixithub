namespace MauiApp3.Services;

public sealed record DiagnosticsInfo(string AppName, string AppVersion, string Platform, string OsVersion, string DeviceModel, string Idiom, string Network, string ApiAddress, string DataFolder);

/// <summary>Platform information (device, OS, connectivity) used by the native About/Diagnostics page and the web UI.</summary>
public interface IPlatformInfoService
{
    DiagnosticsInfo Snapshot();
    NetworkAccess NetworkAccess { get; }
}

public sealed class PlatformInfoService(IConnectivity connectivity, Uri apiBaseAddress) : IPlatformInfoService
{
    public NetworkAccess NetworkAccess => connectivity.NetworkAccess;

    public DiagnosticsInfo Snapshot() => new(
        AppInfo.Current.Name, $"{AppInfo.Current.VersionString} (build {AppInfo.Current.BuildString})",
        DeviceInfo.Current.Platform.ToString(), DeviceInfo.Current.VersionString,
        $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim(), DeviceInfo.Current.Idiom.ToString(),
        $"{connectivity.NetworkAccess} via {(connectivity.ConnectionProfiles.Any() ? string.Join(", ", connectivity.ConnectionProfiles) : "no connection")}",
        apiBaseAddress.ToString(), FileSystem.AppDataDirectory);
}

/// <summary>Lets Razor components open the native (XAML) About page and come back to the hybrid view.</summary>
public interface INativeNavigation
{
    Task OpenAboutAsync();
}

public sealed class ShellNativeNavigation : INativeNavigation
{
    public Task OpenAboutAsync() => MainThread.InvokeOnMainThreadAsync(() => Shell.Current.GoToAsync(AboutRoute));
    public const string AboutRoute = "about";
}
