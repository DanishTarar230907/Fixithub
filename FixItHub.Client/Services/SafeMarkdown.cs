using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace FixItHub.Client.Services;

/// <summary>Markdown -> HTML for assistant answers. Raw HTML is disabled (escaped), images are not rendered, and only http(s)/mailto links survive.</summary>
public static partial class SafeMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().UseEmphasisExtras().UseAutoLinks().Build();

    [GeneratedRegex(@"^(https?://|mailto:)", RegexOptions.IgnoreCase)] private static partial Regex AllowedScheme();
    [GeneratedRegex(@"[\u0000- \u007F-\u009F]")] private static partial Regex ControlOrSpace();

    public static string ToHtml(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var link in document.Descendants<LinkInline>().ToList())
        {
            link.IsImage = false; // never fetch remote images from model output
            if (!IsSafe(link.Url)) link.Url = "#";
        }
        var html = Markdown.ToHtml(document, Pipeline);
        // External links must not get access to the app window.
        return html.Replace("<a href=", "<a rel=\"noopener noreferrer nofollow\" href=");
    }

    public static bool IsSafe(string? url) => !string.IsNullOrWhiteSpace(url) && AllowedScheme().IsMatch(ControlOrSpace().Replace(url, ""));
}
