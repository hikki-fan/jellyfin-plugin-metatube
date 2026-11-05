using System.Text;
using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Providers;

public static class ActorIdentitySelection
{
    public static ActorSearchResult UniqueJavDb(string name, IEnumerable<ActorSearchResult> results)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        static string Key(string value) => value.Trim().Normalize(NormalizationForm.FormKC);
        var candidates = (results ?? Enumerable.Empty<ActorSearchResult>())
            .Where(result => result != null && result.Provider == "JavDBActor"
                && !string.IsNullOrWhiteSpace(result.Id)
                && !string.IsNullOrWhiteSpace(result.Name)
                && string.Equals(Key(result.Name), Key(name), StringComparison.OrdinalIgnoreCase))
            .GroupBy(result => result.Id, StringComparer.Ordinal).ToArray();
        return candidates.Length == 1 ? candidates[0].First() : null;
    }
}
