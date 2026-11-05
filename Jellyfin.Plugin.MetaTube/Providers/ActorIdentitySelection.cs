using System.Text;
using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Providers;

public static class ActorIdentitySelection
{
    public static ActorSearchResult UniqueNameFallback(string name, IEnumerable<ActorSearchResult> results)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        static string Key(string value) => value.Trim().Normalize(NormalizationForm.FormKC);
        // A unique name search cannot establish a movie's JavDB actor identity.
        var matches = (results ?? Enumerable.Empty<ActorSearchResult>())
            .Where(result => result != null && !string.Equals(result.Provider, "JavDBActor", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(result.Provider)
                && !string.IsNullOrWhiteSpace(result.Id)
                && !string.IsNullOrWhiteSpace(result.Name)
                && string.Equals(Key(result.Name), Key(name), StringComparison.OrdinalIgnoreCase)).ToArray();
        var preferred = matches.Where(result => string.Equals(result.Provider, "Gfriends", StringComparison.OrdinalIgnoreCase)).ToArray();
        var candidates = (preferred.Length > 0 ? preferred : matches)
            .GroupBy(result => (result.Provider, result.Id)).ToArray();
        return candidates.Length == 1 ? candidates[0].First() : null;
    }
}
