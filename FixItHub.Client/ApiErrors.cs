using System.Net;
using System.Text.Json;

namespace FixItHub.Client;

/// <summary>Turns failed API responses and exceptions into short messages that are safe to show to a person.</summary>
public static class ApiErrors
{
    public static async Task<string> DescribeAsync(HttpResponseMessage response, string fallback = "Something went wrong.")
    {
        var body = "";
        try { body = (await response.Content.ReadAsStringAsync()).Trim(); } catch { }
        var parsed = TryExtract(body);
        if (!string.IsNullOrWhiteSpace(parsed)) return parsed!;
        return ForStatus(response.StatusCode, fallback);
    }

    public static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } code } => ForStatus(code, "The server rejected the request."),
        HttpRequestException or TaskCanceledException => "Cannot reach the FixItHub server. Check that the API is running.",
        JsonException => "The server sent an unexpected response.",
        _ => ex.Message
    };

    /// <summary>True when the failure means the server could not be reached at all (so offline fallbacks apply).</summary>
    public static bool IsOffline(Exception ex) => ex is HttpRequestException { StatusCode: null } or TaskCanceledException;

    private static string ForStatus(HttpStatusCode code, string fallback) => code switch
    {
        HttpStatusCode.Unauthorized => "Your session is not valid. Please sign in again.",
        HttpStatusCode.Forbidden => "You do not have permission to do that.",
        HttpStatusCode.NotFound => "The item could not be found.",
        HttpStatusCode.Conflict => "That change conflicts with the current state of the record.",
        _ => $"{fallback} (HTTP {(int)code})"
    };

    private static string? TryExtract(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        if (body.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                foreach (var name in new[] { "error", "detail", "title" })
                    if (doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString();
                if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                    foreach (var prop in errors.EnumerateObject())
                        foreach (var msg in prop.Value.EnumerateArray()) return msg.GetString();
            }
            catch { }
            return null;
        }
        return body.Length <= 200 && !body.StartsWith('<') ? body.Trim('"') : null;
    }
}
