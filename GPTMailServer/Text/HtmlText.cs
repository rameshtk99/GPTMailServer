using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace GPTMailServer.Text
{
    /// <summary>Small helpers for turning mail HTML into safe HTML, plain text and list snippets.</summary>
    public static partial class HtmlText
    {
        private static readonly HtmlParser Parser = new();

        /// <summary>Cleans HTML written in the compose window before it is stored or sent: no scripts, event handlers or forms.</summary>
        public static string SanitizeComposeHtml(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return string.Empty;
            }

            var sanitizer = new HtmlSanitizer();
            sanitizer.AllowedSchemes.Add("mailto");
            sanitizer.AllowedSchemes.Add("cid");
            sanitizer.AllowedSchemes.Add("data");
            sanitizer.AllowedAttributes.Add("class");
            sanitizer.AllowDataAttributes = false;
            return sanitizer.Sanitize(html);
        }

        /// <summary>Cleans HTML from a received message for display. The result is also shown in a sandboxed frame.</summary>
        public static string SanitizeReceivedHtml(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return string.Empty;
            }

            var sanitizer = new HtmlSanitizer();
            sanitizer.AllowedSchemes.Add("mailto");
            sanitizer.AllowedSchemes.Add("cid");
            sanitizer.AllowedSchemes.Add("data");
            sanitizer.AllowedTags.Add("style");
            sanitizer.AllowedTags.Add("center");
            sanitizer.AllowedTags.Add("font");
            sanitizer.AllowedAttributes.Add("class");
            sanitizer.AllowedAttributes.Add("bgcolor");
            sanitizer.AllowedAttributes.Add("color");
            sanitizer.AllowedAttributes.Add("face");
            sanitizer.AllowedAttributes.Add("size");
            sanitizer.AllowedAttributes.Add("background");
            sanitizer.AllowedAtRules.Add(AngleSharp.Css.Dom.CssRuleType.Media);
            sanitizer.AllowedAtRules.Add(AngleSharp.Css.Dom.CssRuleType.FontFace);
            sanitizer.AllowedAttributes.Add("target");
            sanitizer.PostProcessNode += (_, e) =>
            {
                // Links open in a new tab and never tell the sender's site where they came from.
                if (e.Node is IElement { LocalName: "a" } link && link.HasAttribute("href"))
                {
                    link.SetAttribute("target", "_blank");
                    link.SetAttribute("rel", "noopener noreferrer");
                }
            };
            return sanitizer.Sanitize(html);
        }

        /// <summary>Converts HTML to readable plain text (for the text/plain part and for search).</summary>
        public static string ToPlainText(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return string.Empty;
            }

            var document = Parser.ParseDocument(html);
            var sb = new StringBuilder();
            if (document.Body != null)
            {
                AppendText(document.Body, sb);
            }

            var text = MultipleBlankLines().Replace(sb.ToString(), "\n\n");
            return text.Trim();
        }

        /// <summary>A one-line preview for the message list.</summary>
        public static string ToSnippet(string? textOrHtml, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(textOrHtml))
            {
                return string.Empty;
            }

            var text = textOrHtml.Contains('<') ? ToPlainText(textOrHtml) : textOrHtml;
            text = Whitespace().Replace(text, " ").Trim();
            return text.Length <= maxLength ? text : text[..maxLength];
        }

        /// <summary>Turns plain text into simple HTML (for replies, forwards and text-only messages).</summary>
        public static string TextToHtml(string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var encoded = WebUtility.HtmlEncode(text).Replace("\r\n", "\n");
            return "<div>" + encoded.Replace("\n", "<br>") + "</div>";
        }

        private static void AppendText(INode node, StringBuilder sb)
        {
            foreach (var child in node.ChildNodes)
            {
                switch (child)
                {
                    case IText text:
                        sb.Append(Whitespace().Replace(text.Data, " "));
                        break;
                    case IElement element:
                        var tag = element.LocalName;
                        if (tag is "script" or "style" or "head" or "title")
                        {
                            break;
                        }

                        if (tag == "br")
                        {
                            sb.Append('\n');
                            break;
                        }

                        var block = tag is "p" or "div" or "li" or "tr" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                            or "blockquote" or "pre" or "table" or "ul" or "ol" or "hr";
                        if (block && sb.Length > 0 && sb[^1] != '\n')
                        {
                            sb.Append('\n');
                        }

                        if (tag == "li")
                        {
                            sb.Append("- ");
                        }

                        AppendText(element, sb);

                        if (tag == "a")
                        {
                            var href = element.GetAttribute("href");
                            if (!string.IsNullOrEmpty(href) && href.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                                && !element.TextContent.Contains(href, StringComparison.OrdinalIgnoreCase))
                            {
                                sb.Append(" (").Append(href).Append(')');
                            }
                        }

                        if (block)
                        {
                            sb.Append('\n');
                        }

                        break;
                }
            }
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex Whitespace();

        [GeneratedRegex(@"\n[ \t]*\n(\s*\n)+")]
        private static partial Regex MultipleBlankLines();
    }
}
