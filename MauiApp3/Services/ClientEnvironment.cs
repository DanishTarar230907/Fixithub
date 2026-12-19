using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace MauiApp3.Services;

/// <summary>
/// Loads the embedded client settings for the selected environment (Development, Docker, Production).
/// Precedence: FIXITHUB_ENVIRONMENT variable (desktop) -> build-time FixItHubEnvironment metadata -> Development.
/// The API address can still be overridden with FIXITHUB_API for a one-off run.
/// </summary>
public static class ClientEnvironment
{
    public static string Name { get; private set; } = "Development";

    public static void AddTo(IConfigurationBuilder configuration)
    {
        var assembly = typeof(ClientEnvironment).Assembly;
        var buildTime = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "FixItHubEnvironment")?.Value;
        Name = Environment.GetEnvironmentVariable("FIXITHUB_ENVIRONMENT") is { Length: > 0 } fromEnv ? fromEnv : buildTime ?? "Development";
        foreach (var resource in new[] { "Config.appsettings.json", $"Config.appsettings.{Name}.json" })
        {
            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null) { if (resource == "Config.appsettings.json") throw new InvalidOperationException("Embedded Config.appsettings.json is missing."); continue; }
            var copy = new MemoryStream(); stream.CopyTo(copy); copy.Position = 0; // the configuration provider reads lazily; keep the bytes alive
            configuration.AddJsonStream(copy);
        }
    }

    public static Uri ResolveApiBaseAddress(IConfiguration configuration)
    {
        var raw = Environment.GetEnvironmentVariable("FIXITHUB_API");
        if (string.IsNullOrWhiteSpace(raw))
            raw = DeviceInfo.Current.Platform == DevicePlatform.Android && !string.IsNullOrWhiteSpace(configuration["Api:AndroidBaseUrl"]) ? configuration["Api:AndroidBaseUrl"] : configuration["Api:BaseUrl"];
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('<')) throw new InvalidOperationException($"Api:BaseUrl is not configured for the '{Name}' environment. Edit MauiApp3/Config/appsettings.{Name}.json.");
        return new Uri(raw.TrimEnd('/') + "/");
    }
}
