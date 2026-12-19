using FixItHub.Domain;

namespace FixItHub.Client.Components;

public static class UiHelpers
{
    public static string StatusLabel(RequestStatus status) => status == RequestStatus.InProgress ? "In progress" : status.ToString();
    public static string StatusClass(RequestStatus status) => $"st-{status}";
    public static string PriorityClass(Priority priority) => $"pr-{priority}";

    public static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} h ago";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} d ago";
        return utc.ToLocalTime().ToString("d MMM yyyy");
    }
}
