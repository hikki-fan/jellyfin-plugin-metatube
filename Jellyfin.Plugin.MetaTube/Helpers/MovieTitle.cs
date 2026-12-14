using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.MetaTube.Helpers;

internal sealed record MovieTitle(string Number, string ProviderId, string OriginalTitle, string Name)
{
    private static readonly Regex CatalogueNumber = new(
        @"^(?:[A-Za-z][A-Za-z0-9_-]*[0-9]{2}|[0-9]{6}[-_][0-9]{2,})$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Fc2PpvNumber = new(
        @"^FC2-PPV-([0-9]{5,8})\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex EditionSuffix = new(
        @"-(?:UC|C|U)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex PartSuffix = new(
        @"^[-_ ](?:CD|Part)?[0-9]{1,2}$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static string DisplayNumber(string name, string path, string number)
    {
        // During a full refresh the lookup name can already contain the translated title.
        if (!string.IsNullOrWhiteSpace(path) && JavNumberMatcher.IsWesternSceneNumber(number))
        {
            var file = SubtitleMatcher.RemovePreservedVideoExtension(Path.GetFileName(path));
            var folder = Path.GetFileName(Path.GetDirectoryName(path));
            var fromPath = MatchNumber(IsPart(folder, file) ? folder : file, number);
            if (fromPath != null)
                return fromPath;
        }

        return MatchNumber(name, number) ?? number;
    }

    public static string MatchNumber(string name, string number)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || string.IsNullOrWhiteSpace(number))
            return null;

        var code = EditionSuffix.Replace(name, string.Empty);
        if (JavNumberMatcher.IsWesternSceneNumber(code))
        {
            // Keep the library's searchable YY or YYYY form, after verifying the studio and date.
            return code == SubtitleMatcher.RemovePreservedVideoExtension(code) &&
                   JavNumberMatcher.IsExactMatch(code, number) ? code : null;
        }

        if (!CatalogueNumber.IsMatch(code))
            return null;

        // JavDB omits PPV from FC2 numbers. Keep every digit and all other catalogue separators exact.
        return Fc2PpvNumber.Replace(code, "FC2-$1").Equals(
            Fc2PpvNumber.Replace(number, "FC2-$1"), StringComparison.OrdinalIgnoreCase)
            ? number.ToUpperInvariant()
            : null;
    }

    public bool CanReplace(string currentName, string path, string providerId, string originalTitle)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(ProviderId) || ProviderId != providerId ||
            string.IsNullOrWhiteSpace(OriginalTitle) || OriginalTitle != originalTitle ||
            MatchNumber(currentName, Number) == null)
            return false;

        var fileName = SubtitleMatcher.RemovePreservedVideoExtension(Path.GetFileName(path));
        if (currentName.Equals(fileName, StringComparison.OrdinalIgnoreCase))
            return true;

        var folder = Path.GetFileName(Path.GetDirectoryName(path));
        return currentName.Equals(folder, StringComparison.OrdinalIgnoreCase) && IsPart(folder, fileName);
    }

    private static bool IsPart(string folder, string file) =>
        !string.IsNullOrEmpty(folder) && file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
        PartSuffix.IsMatch(file[folder.Length..]);
}
