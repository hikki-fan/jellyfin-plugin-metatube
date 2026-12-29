using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.MetaTube.Helpers;

internal readonly record struct ParsedActorDate(DateTime ExactDate, string YearMonthDisplay)
{
    public static ParsedActorDate Empty => new(default, null);
}

internal static class ActorDateParser
{
    // Exact full date: YYYY-MM-DD (optionally followed by ISO-8601 time/timezone) or YYYY/MM/DD or YYYY年M月D日
    private static readonly Regex ExactIsoDateRegex = new(
        @"^(\d{4})-(\d{1,2})-(\d{1,2})(?:[T\s].*)?$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ExactSlashDateRegex = new(
        @"^(\d{4})/(\d{1,2})/(\d{1,2})$",
        RegexOptions.CultureInvariant);

    private static readonly Regex ExactCjkDateRegex = new(
        @"^(\d{4})年\s*(\d{1,2})月\s*(\d{1,2})日$",
        RegexOptions.CultureInvariant);

    // Year-month only: YYYY-MM, YYYY/MM, YYYY.MM, YYYY年M月
    private static readonly Regex YearMonthRegex = new(
        @"^(\d{4})(?:[-/.](\d{1,2})|年\s*(\d{1,2})月)$",
        RegexOptions.CultureInvariant);

    public static ParsedActorDate Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return ParsedActorDate.Empty;

        var trimmed = raw.Trim();

        if (TryParseExact(trimmed, ExactIsoDateRegex, out var exact) ||
            TryParseExact(trimmed, ExactSlashDateRegex, out exact) ||
            TryParseExact(trimmed, ExactCjkDateRegex, out exact))
        {
            return exact.Year > 1
                ? new ParsedActorDate(exact, null)
                : ParsedActorDate.Empty;
        }

        if (TryParseYearMonth(trimmed, out var yearMonthDisplay))
            return new ParsedActorDate(default, yearMonthDisplay);

        return ParsedActorDate.Empty;
    }

    public static string ParseYearMonthDisplay(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return TryParseYearMonth(raw.Trim(), out var display) ? display : null;
    }

    private static bool TryParseExact(string value, Regex regex, out DateTime date)
    {
        date = default;
        var match = regex.Match(value);
        if (!match.Success)
            return false;

        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
            !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var month) ||
            !int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var day))
            return false;

        if (year <= 1 || year > 9999 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
            return false;

        date = new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc);
        return true;
    }

    private static bool TryParseYearMonth(string value, out string display)
    {
        display = null;
        var match = YearMonthRegex.Match(value);
        if (!match.Success)
            return false;

        var monthText = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
        if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year) ||
            !int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var month))
            return false;

        if (year < 1900 || year > 2100 || month < 1 || month > 12)
            return false;

        display = $"{year}年{month}月";
        return true;
    }
}
