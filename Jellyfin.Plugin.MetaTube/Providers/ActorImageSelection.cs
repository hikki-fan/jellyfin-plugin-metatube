using Jellyfin.Plugin.MetaTube.Metadata;

namespace Jellyfin.Plugin.MetaTube.Providers;

internal readonly record struct ActorImageCandidate(string Url, int? Width, int? Height);

internal static class ActorImageSelection
{
    /// <summary>
    /// Builds the ordered list of verified actor image candidates shared by automatic
    /// actor avatar selection and the remote image picker. Exact URL strings (including
    /// any cache-busting query or version parameters) are preserved in backend order.
    /// </summary>
    public static IReadOnlyList<ActorImageCandidate> BuildCandidates(
        ActorInfo actorInfo,
        string fallbackProvider = null,
        string fallbackId = null,
        double? ratioOverride = null)
    {
        if (actorInfo == null)
            return Array.Empty<ActorImageCandidate>();

        var provider = !string.IsNullOrWhiteSpace(actorInfo.Provider)
            ? actorInfo.Provider.Trim()
            : fallbackProvider?.Trim();
        var id = !string.IsNullOrWhiteSpace(actorInfo.Id)
            ? actorInfo.Id.Trim()
            : fallbackId?.Trim();

        var metadataByUrl = new Dictionary<string, List<ActorImage>>(StringComparer.Ordinal);
        if (actorInfo.ImageSources != null)
        {
            foreach (var source in actorInfo.ImageSources)
            {
                if (source == null || string.IsNullOrWhiteSpace(source.Url))
                    continue;

                var key = source.Url.Trim();
                if (!metadataByUrl.TryGetValue(key, out var list))
                {
                    list = new List<ActorImage>();
                    metadataByUrl[key] = list;
                }

                list.Add(source);
            }
        }

        var metadataCursor = new Dictionary<string, int>(StringComparer.Ordinal);
        var seenResolvedUrls = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<ActorImageCandidate>();

        void TryAdd(string rawUrl, ActorImage explicitMetadata)
        {
            if (string.IsNullOrWhiteSpace(rawUrl))
                return;

            var trimmedUrl = rawUrl.Trim();
            var metadata = explicitMetadata;
            if (metadata == null && metadataByUrl.TryGetValue(trimmedUrl, out var list) && list.Count > 0)
            {
                metadataCursor.TryGetValue(trimmedUrl, out var index);
                metadata = index < list.Count ? list[index] : list[^1];
                metadataCursor[trimmedUrl] = index + 1;
            }

            var version = metadata?.GetCacheVersion();
            var resolvedUrl = ApiClient.ResolveActorImageApiUrl(
                provider, id, trimmedUrl, ratioOverride: ratioOverride, version: version);
            if (string.IsNullOrWhiteSpace(resolvedUrl) || !seenResolvedUrls.Add(resolvedUrl))
                return;

            candidates.Add(new ActorImageCandidate(
                resolvedUrl,
                metadata is { Width: > 0 } ? metadata.Width : null,
                metadata is { Height: > 0 } ? metadata.Height : null));
        }

        if (actorInfo.Images != null)
        {
            foreach (var imageUrl in actorInfo.Images)
                TryAdd(imageUrl, explicitMetadata: null);
        }

        // Include any verified images present only in image_sources (or carrying a distinct
        // cache version for the same URL) without disturbing the primary ordering.
        if (actorInfo.ImageSources != null)
        {
            foreach (var source in actorInfo.ImageSources)
            {
                if (source == null || string.IsNullOrWhiteSpace(source.Url))
                    continue;
                TryAdd(source.Url, source);
            }
        }

        return candidates;
    }

    public static string BuildAutomaticUrl(ActorInfo info, string provider, string id)
    {
        // Versioned lists come from the ranking pipeline. Let the server retry the
        // next verified portrait if the top image becomes unavailable.
        var first = info?.ImageSources?.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first?.Version)
            && !string.IsNullOrWhiteSpace(first.Url)
            && first.Url == info.Images?.FirstOrDefault())
            return ApiClient.GetActorPrimaryImageApiUrl(provider, id, null, version: first.Version);

        return BuildFirstCandidateUrl(info, provider, id);
    }

    public static string BuildFirstCandidateUrl(
        ActorSearchResult actorResult,
        string fallbackProvider = null,
        string fallbackId = null,
        double? ratioOverride = null)
    {
        if (actorResult is ActorInfo actorInfo)
        {
            var candidates = BuildCandidates(actorInfo, fallbackProvider, fallbackId, ratioOverride);
            return candidates.Count > 0 ? candidates[0].Url : null;
        }

        if (actorResult == null)
            return null;

        var provider = !string.IsNullOrWhiteSpace(actorResult.Provider)
            ? actorResult.Provider.Trim()
            : fallbackProvider?.Trim();
        var id = !string.IsNullOrWhiteSpace(actorResult.Id)
            ? actorResult.Id.Trim()
            : fallbackId?.Trim();

        var firstUrl = actorResult.Images?.FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
        return string.IsNullOrWhiteSpace(firstUrl)
            ? null
            : ApiClient.ResolveActorImageApiUrl(provider, id, firstUrl, ratioOverride: ratioOverride);
    }
}
