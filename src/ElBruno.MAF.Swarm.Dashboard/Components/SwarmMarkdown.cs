using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ElBruno.MAF.Swarm.Dashboard.Components;

// Agent output is untrusted: raw HTML is rendered as text and only safe link schemes are kept.
internal static class SwarmMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().UsePipeTables().Build();
    private static readonly string[] SafeSchemes = ["http", "https", "mailto"];

    public static string ToSafeHtml(string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            link.Url = SafeUrl(link.Url);
            link.GetAttributes().AddPropertyIfNotExist("rel", "noopener noreferrer nofollow");
            link.GetAttributes().AddPropertyIfNotExist("target", "_blank");
        }

        foreach (var link in document.Descendants<AutolinkInline>())
        {
            link.Url = SafeUrl(link.Url) ?? "";
        }

        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.Render(document);
        return writer.ToString();
    }

    /// <summary>The first Markdown heading, used as a document title.</summary>
    public static string? Title(string markdown)
    {
        foreach (var line in markdown.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('#'))
            {
                var title = trimmed.TrimStart('#').Trim();
                if (title.Length > 0)
                {
                    return title;
                }
            }
        }

        return null;
    }

    public static int LineCount(string text) => text.Count(character => character == '\n') + 1;

    /// <summary>
    /// Long, document-like content (an artifact, the final output, or text with a Markdown heading) is shown as a compact preview.
    /// Short questions, answers and other collaboration messages stay inline.
    /// </summary>
    public static bool IsDocument(SwarmMessage message)
    {
        var lines = LineCount(message.Content);
        var isLong = lines >= 4 || message.Content.Length > 280;
        return isLong && (message.Type is SwarmMessageType.Artifact or SwarmMessageType.FinalOutput || Title(message.Content) is not null);
    }

    private static string? SafeUrl(string? url)
    {
        if (string.IsNullOrEmpty(url))
        {
            return url;
        }

        // Browsers ignore whitespace and control characters inside schemes, so check the URL without them.
        var compact = new string([.. url.Where(character => character > ' ')]);
        var colon = compact.IndexOf(':');
        var boundary = compact.IndexOfAny(['/', '?', '#']);
        var hasScheme = colon > 0 && (boundary < 0 || colon < boundary);
        return !hasScheme || SafeSchemes.Contains(compact[..colon], StringComparer.OrdinalIgnoreCase) ? url : "#";
    }
}
