using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class DiscussionContent
{
    private const int StorageLimit = 4000;
    private const string RichPrefix = "<!--taskflow-rich-text-v1-->";
    private readonly HtmlSanitizer sanitizer = CreateSanitizer();

    public string DisplayHtml(string stored) => EditorHtml(stored);

    public string EditorHtml(string stored) => stored.StartsWith(RichPrefix, StringComparison.Ordinal)
        ? Clean(stored[RichPrefix.Length..]).InnerHtml
        : EncodeText(stored);

    public string PlainText(string stored)
    {
        if (!stored.StartsWith(RichPrefix, StringComparison.Ordinal)) return stored;
        var text = new StringBuilder();
        AppendPlainText(Clean(stored[RichPrefix.Length..]), text);
        return text.ToString().TrimEnd();
    }

    internal IReadOnlySet<int> MentionIds(string stored) => stored.StartsWith(RichPrefix, StringComparison.Ordinal)
        ? Clean(stored[RichPrefix.Length..]).QuerySelectorAll("span[data-mention-id]")
            .Select(MentionId).Where(id => id > 0).ToHashSet()
        : new HashSet<int>();

    internal async Task<string?> PrepareAsync(string? content, bool isRichText,
        Func<IReadOnlyCollection<int>, Task<Dictionary<int, string>>> resolveNames)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        if (!isRichText)
        {
            var plain = content.Trim();
            var storedPlain = plain.StartsWith(RichPrefix, StringComparison.Ordinal) ? RichPrefix + EncodeText(plain) : plain;
            return storedPlain.Length <= StorageLimit ? storedPlain : null;
        }
        if (content.Length > StorageLimit * 5) return null;

        var fragment = Clean(content);
        if (string.IsNullOrWhiteSpace(fragment.TextContent.Replace("\u200b", ""))) return null;

        var mentions = fragment.QuerySelectorAll("span[data-mention-id]").ToArray();
        if (mentions.Length > 0)
        {
            var ids = mentions.Select(MentionId).Where(id => id > 0).Distinct().ToArray();
            var names = await resolveNames(ids);
            foreach (var mention in mentions)
            {
                if (names.TryGetValue(MentionId(mention), out var name)) mention.TextContent = "@" + name;
                else mention.RemoveAttribute("data-mention-id");
            }
        }

        var stored = RichPrefix + fragment.InnerHtml;
        return stored.Length <= StorageLimit ? stored : null;
    }

    private IElement Clean(string html)
    {
        var fragment = new HtmlParser().ParseDocument(sanitizer.Sanitize(html)).Body!;
        foreach (var link in fragment.QuerySelectorAll("[href]"))
        {
            if (link.LocalName != "a" || !Uri.TryCreate(link.GetAttribute("href"), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                link.RemoveAttribute("href");
        }
        foreach (var mention in fragment.QuerySelectorAll("[data-mention-id]"))
        {
            if (mention.LocalName != "span" || MentionId(mention) <= 0) mention.RemoveAttribute("data-mention-id");
        }
        return fragment;
    }

    private static int MentionId(IElement element) =>
        int.TryParse(element.GetAttribute("data-mention-id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0;

    private static void AppendPlainText(INode node, StringBuilder text)
    {
        if (node is IText literal) text.Append(literal.Data);
        foreach (var child in node.ChildNodes) AppendPlainText(child, text);
        if (node is IElement { LocalName: "p" or "div" or "br" or "li" }) text.AppendLine();
    }

    private static string EncodeText(string text) => string.Join("<br>", text.ReplaceLineEndings("\n")
        .Split('\n').Select(line => HtmlEncoder.Default.Encode(line)));

    private static HtmlSanitizer CreateSanitizer()
    {
        var sanitizer = new HtmlSanitizer();
        sanitizer.AllowedTags.Clear();
        sanitizer.AllowedTags.UnionWith(["p", "div", "br", "b", "strong", "i", "em", "u", "ul", "ol", "li", "a", "code", "span"]);
        sanitizer.AllowedAttributes.Clear();
        sanitizer.AllowedAttributes.UnionWith(["href", "data-mention-id"]);
        sanitizer.AllowedSchemes.Clear();
        sanitizer.AllowedSchemes.UnionWith(["http", "https"]);
        return sanitizer;
    }
}
