using System.Text;
using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Providers;

public enum ActorRefMatchStatus
{
    Missing,
    Matched,
    Conflict
}

public readonly record struct ActorRefResolution(ActorRefMatchStatus Status, ActorRef Match);

public static class ActorIdentitySelection
{
    internal static string NormalizeName(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().Normalize(NormalizationForm.FormKC);

    /// <summary>
    /// Resolves an actor reference from a movie's optional <c>actor_refs</c> list.
    /// Provider namespaces compare case-insensitively while actor IDs are strictly
    /// case-sensitive. A name matching multiple distinct (Provider, Id) identities
    /// reports <see cref="ActorRefMatchStatus.Conflict"/> so automatic binding stops
    /// instead of falling back to name search.
    /// </summary>
    public static ActorRefResolution ResolveMovieActorRef(string name, IEnumerable<ActorRef> actorRefs)
    {
        var normalizedName = NormalizeName(name);
        if (string.IsNullOrEmpty(normalizedName) || actorRefs == null)
            return new ActorRefResolution(ActorRefMatchStatus.Missing, null);

        var matches = actorRefs
            .Where(r => r != null
                && !string.IsNullOrWhiteSpace(r.Provider)
                && !string.IsNullOrWhiteSpace(r.Id)
                && !string.IsNullOrWhiteSpace(r.Name)
                && string.Equals(NormalizeName(r.Name), normalizedName, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (matches.Length == 0)
            return new ActorRefResolution(ActorRefMatchStatus.Missing, null);

        var identities = matches
            .GroupBy(r => (Provider: r.Provider.Trim().ToUpperInvariant(), Id: r.Id.Trim()))
            .ToArray();

        if (identities.Length > 1)
            return new ActorRefResolution(ActorRefMatchStatus.Conflict, null);

        var group = identities[0].ToArray();
        var canonical = group[0];
        // A FANZA cast ID is evidence for cross-site matching, not an actor API binding.
        if (!string.Equals(canonical.Provider.Trim(), "JavDBActor", StringComparison.OrdinalIgnoreCase))
            return new ActorRefResolution(ActorRefMatchStatus.Missing, null);

        var fallbackImageUrl = group
            .Select(r => r.ImageUrl?.Trim())
            .FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));

        return new ActorRefResolution(ActorRefMatchStatus.Matched, new ActorRef
        {
            Provider = canonical.Provider.Trim(),
            Id = canonical.Id.Trim(),
            Name = canonical.Name.Trim(),
            ImageUrl = fallbackImageUrl
        });
    }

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
        static bool IsJavDb(string provider) => string.Equals(provider, "JavDBActor", StringComparison.OrdinalIgnoreCase);
        static bool IsGfriends(string provider) => string.Equals(provider, "Gfriends", StringComparison.OrdinalIgnoreCase);

        var normalizedName = NormalizeName(name);
        var matches = (results ?? Enumerable.Empty<ActorSearchResult>())
            .Where(result => result != null
                && !string.IsNullOrWhiteSpace(result.Provider)
                && !string.IsNullOrWhiteSpace(result.Id)
                && !string.IsNullOrWhiteSpace(result.Name)
                && string.Equals(NormalizeName(result.Name), normalizedName, StringComparison.OrdinalIgnoreCase)).ToArray();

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
                .GroupBy(result => (Provider: result.Provider.Trim().ToUpperInvariant(), Id: result.Id.Trim()))
                .ToArray();
            if (identities.Length == 0) continue;
            return identities.Length == 1 ? identities[0].First() : null;
        }

        return null;
    }

}
