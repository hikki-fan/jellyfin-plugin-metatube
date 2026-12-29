using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.MetaTube.Extensions;
using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Helpers;

internal static class ActorOverviewFormatter
{
    private static readonly Regex ScriptOrStyleBlockRegex = new(
        @"<(script|style)\b[^>]*>[\s\S]*?(?:</\1\s*>|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex HtmlCommentRegex = new(
        @"<!--[\s\S]*?(?:-->|$)",
        RegexOptions.CultureInvariant);

    private static readonly Regex LineBreakTagRegex = new(
        @"<(?:br\s*/?|/?(?:p|div|li|tr|h[1-6]|blockquote|section|article|header|footer|hr)\b[^>]*)>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex AnyHtmlTagRegex = new(
        @"</?[a-zA-Z!/?][^>]*>",
        RegexOptions.CultureInvariant);

    private static readonly Regex InlineWhitespaceRegex = new(
        @"[ \t]+",
        RegexOptions.CultureInvariant);

    public static string Format(ActorInfo actor)
    {
        if (actor == null)
            return string.Empty;

        var cleanName = SanitizePlainText(actor.Name, multiline: false);
        var aliases = actor.Aliases?
            .Select(alias => SanitizePlainText(alias, multiline: false))
            .Where(alias => !string.IsNullOrWhiteSpace(alias) &&
                            !string.Equals(alias, cleanName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? Array.Empty<string>();

        var bloodType = SanitizePlainText(actor.BloodType, multiline: false);
        var bloodTypeDisplay = string.IsNullOrWhiteSpace(bloodType)
            ? string.Empty
            : bloodType.EndsWith("型", StringComparison.Ordinal) ? bloodType : $"{bloodType}型";

        var debutDisplay = actor.DebutDate.GetValidDateTime() is { } exactDebut
            ? exactDebut.ToString("yyyy年M月d日", CultureInfo.InvariantCulture)
            : actor.GetDebutYearMonthDisplay();

        var birthdayDisplay = actor.Birthday.GetValidDateTime() == null
            ? actor.GetBirthdayYearMonthDisplay()
            : null;

        var fields = new List<(string Label, string Value)>
        {
            ("別名", string.Join(", ", aliases)),
            ("生年月日", birthdayDisplay),
            ("3サイズ", SanitizePlainText(actor.Measurements, multiline: false)),
            ("カップサイズ", SanitizePlainText(actor.CupSize, multiline: false)),
            ("身長", actor.Height > 0 ? $"{actor.Height}cm" : string.Empty),
            ("血液型", bloodTypeDisplay),
            ("デビュー", debutDisplay)
        };

        var structuredLines = fields
            .Where(kvp => !string.IsNullOrWhiteSpace(kvp.Value))
            .Select(kvp => $"{kvp.Label}: {kvp.Value}")
            .ToList();

        var summary = SanitizePlainText(actor.Summary, multiline: true);

        if (structuredLines.Count == 0)
            return summary;

        var structuredBlock = string.Join("\n", structuredLines);
        return string.IsNullOrWhiteSpace(summary)
            ? structuredBlock
            : $"{structuredBlock}\n\n{summary}";
    }

    public static string SanitizePlainText(string raw, bool multiline)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var text = raw.Replace("\r\n", "\n").Replace('\r', '\n');

        // Strip markup before HTML entity decoding, then strip again after decoding
        // so double-encoded payloads like "&lt;script&gt;" cannot survive.
        text = StripMarkup(text);
        text = WebUtility.HtmlDecode(text);
        text = StripMarkup(text);

        // Remove any remaining stray angle brackets to guarantee plain text output.
        text = text.Replace("<", string.Empty).Replace(">", string.Empty);

        // Remove control characters except line breaks and tabs; normalize NBSP.
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch == '\u00A0')
            {
                sb.Append(' ');
            }
            else if (ch == '\n' || ch == '\t' || (!char.IsControl(ch) && ch != '\uFEFF'))
            {
                sb.Append(ch);
            }
        }

        text = sb.ToString();

        if (!multiline)
        {
            text = text.Replace('\n', ' ').Replace('\t', ' ');
            return InlineWhitespaceRegex.Replace(text, " ").Trim();
        }

        var lines = text.Split('\n');
        var normalizedLines = new List<string>(lines.Length);
        var previousBlank = false;

        foreach (var line in lines)
        {
            var cleanedLine = InlineWhitespaceRegex.Replace(line.Replace('\t', ' '), " ").Trim();
            if (cleanedLine.Length == 0)
            {
                if (normalizedLines.Count > 0 && !previousBlank)
                {
                    normalizedLines.Add(string.Empty);
                    previousBlank = true;
                }
            }
            else
            {
                normalizedLines.Add(cleanedLine);
                previousBlank = false;
            }
        }

        while (normalizedLines.Count > 0 && normalizedLines[^1].Length == 0)
            normalizedLines.RemoveAt(normalizedLines.Count - 1);

        return string.Join("\n", normalizedLines);
    }

    private static string StripMarkup(string text)
    {
        text = ScriptOrStyleBlockRegex.Replace(text, string.Empty);
        text = HtmlCommentRegex.Replace(text, string.Empty);
        text = LineBreakTagRegex.Replace(text, "\n");
        text = AnyHtmlTagRegex.Replace(text, string.Empty);
        return text;
    }
}
