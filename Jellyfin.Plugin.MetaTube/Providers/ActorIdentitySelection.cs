using System.Text;
using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Providers;

public static class ActorIdentitySelection
{
    /// <summary>
    /// Picks an actor identity from exact normalized name matches.
    /// Source precedence is JavDBActor, then Gfriends, then any other provider.
    /// Within the first tier that has candidates exactly one distinct (Provider, Id)
    /// identity is allowed; provider namespaces compare case-insensitively while
    /// actor ids must match exactly. Ambiguity is never resolved by falling back
    /// to a lower-precedence tier.
    /// </summary>
    public static ActorSearchResult UniqueNameFallback(string name, IEnumerable<ActorSearchResult> results)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        static string Key(string value) => value.Trim().Normalize(NormalizationForm.FormKC);
        static bool IsJavDb(string provider) => string.Equals(provider, "JavDBActor", StringComparison.OrdinalIgnoreCase);
        static bool IsGfriends(string provider) => string.Equals(provider, "Gfriends", StringComparison.OrdinalIgnoreCase);

        var matches = (results ?? Enumerable.Empty<ActorSearchResult>())
            .Where(result => result != null
                && !string.IsNullOrWhiteSpace(result.Provider)
                && !string.IsNullOrWhiteSpace(result.Id)
                && !string.IsNullOrWhiteSpace(result.Name)
                && string.Equals(Key(result.Name), Key(name), StringComparison.OrdinalIgnoreCase)).ToArray();

        var tiers = new[]
        {
            matches.Where(result => IsJavDb(result.Provider)),
            matches.Where(result => IsGfriends(result.Provider)),
            matches.Where(result => !IsJavDb(result.Provider) && !IsGfriends(result.Provider))
        };

        foreach (var tier in tiers)
        {
            // A provider namespace identifies the provider case-insensitively, but the
            // actor id is an opaque, case-sensitive key. Repeated entries for the same
            // identity collapse; distinct ids stay distinct even if only their case differs.
            var identities = tier
                .GroupBy(result => new { Provider = result.Provider.ToUpperInvariant(), result.Id })
                .ToArray();
            if (identities.Length == 0) continue;
            return identities.Length == 1 ? identities[0].First() : null;
        }

        return null;
    }
}
