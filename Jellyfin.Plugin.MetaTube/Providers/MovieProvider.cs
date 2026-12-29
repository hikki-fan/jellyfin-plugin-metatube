using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.MetaTube.Configuration;
using Jellyfin.Plugin.MetaTube.Extensions;
using Jellyfin.Plugin.MetaTube.Helpers;
using Jellyfin.Plugin.MetaTube.Metadata;
using Jellyfin.Plugin.MetaTube.Translation;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Providers;
using MovieInfo = MediaBrowser.Controller.Providers.MovieInfo;
#if __EMBY__
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;

#else
using Jellyfin.Data.Enums;
using Microsoft.Extensions.Logging;
#endif

namespace Jellyfin.Plugin.MetaTube.Providers;

#if __EMBY__
public class MovieProvider : BaseProvider, IRemoteMetadataProvider<Movie, MovieInfo>,
    IRemoteMetadataProviderWithOptions<Movie, MovieInfo>, ICustomMetadataProvider<Movie>, IHasOrder, IHasMetadataFeatures
#else
public class MovieProvider : BaseProvider, IRemoteMetadataProvider<Movie, MovieInfo>, IHasOrder
#endif
{
    private const string AvBase = "AVBASE";
    private const string Gfriends = "Gfriends";
    private const string Rating = "JP-18+";

    private static readonly string[] AvBaseSupportedProviderNames = { "DUGA", "FANZA", "Getchu", "MGS" };

#if __EMBY__
    public MetadataFeatures[] Features => new[]
        { MetadataFeatures.Collections, MetadataFeatures.Adult, MetadataFeatures.RequiredSetup };

    public MovieProvider(ILogManager logManager) : base(logManager.CreateLogger<MovieProvider>())
#else
    public MovieProvider(ILogger<MovieProvider> logger) : base(logger)
#endif
    {
    }

    public Task<MetadataResult<Movie>> GetMetadata(MovieInfo info, CancellationToken cancellationToken)
        => GetMetadata(info, null, cancellationToken);

#if __EMBY__
    Task<MetadataResult<Movie>> IRemoteMetadataProviderWithOptions<Movie, MovieInfo>.GetMetadata(
        RemoteMetadataFetchOptions<MovieInfo> options, CancellationToken cancellationToken)
        => GetMetadata(options.SearchInfo, options.DirectoryService, cancellationToken);

    // Emby runs custom providers after merging local and remote metadata. A nonempty
    // filename saved on a failed lookup otherwise wins over the newly fetched title.
    public Task<ItemUpdateType> FetchAsync(MetadataResult<Movie> itemResult, MetadataRefreshOptions options,
        LibraryOptions libraryOptions, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var item = itemResult.Item;
        if (item == null || string.IsNullOrEmpty(item.Path) || options.DirectoryService == null ||
            !options.DirectoryService.TryGetFromCache(TitleCacheKey(item.Path), out MovieTitle title) ||
            item.IsLocked || item.LockedFields?.Contains(MetadataFields.Name) == true ||
            Configuration.EnableTemplate ||
            !title.CanReplace(item.Name, item.Path, item.GetProviderId(Plugin.ProviderId), item.OriginalTitle))
            return Task.FromResult(default(ItemUpdateType));

        Logger.Info("Restoring MetaTube title after metadata merge for {0}", item.Name);
        item.Name = title.Name;
        return Task.FromResult(ItemUpdateType.MetadataDownload);
    }

    private static string TitleCacheKey(string path) => "MetaTube.MovieTitle:" + path;
#endif

    private async Task<MetadataResult<Movie>> GetMetadata(MovieInfo info, IDirectoryService directoryService,
        CancellationToken cancellationToken)
    {
        var pid = info.GetPid(Plugin.ProviderId);
        if (string.IsNullOrWhiteSpace(pid.Id) || string.IsNullOrWhiteSpace(pid.Provider))
        {
            var searchResults = await GetMovieSearchResults(info, cancellationToken);
            var exactMatchQuery = GetExactMatchQuery(info);
            var selectedResult = JavNumberMatcher.SelectMetadataResult(
                exactMatchQuery, searchResults, r => r.Number);
            if (selectedResult == null)
            {
                Logger.Info("No acceptable movie search result found for: {0}", info.Name);
                return new MetadataResult<Movie>();
            }

            pid.Provider = selectedResult.Provider;
            pid.Id = selectedResult.Id;
        }

        if (string.IsNullOrWhiteSpace(pid.Id) || string.IsNullOrWhiteSpace(pid.Provider))
            return new MetadataResult<Movie>();

        Logger.Info("Get movie info: {0}", pid.ToString());

        var m = await ApiClient.GetMovieInfoAsync(pid.Provider, pid.Id, cancellationToken);

        // Preserve original title.
        var originalTitle = m.Title;

        // Convert to real actor names.
        if (Configuration.EnableRealActorNames)
            await ConvertToRealActorNames(m, cancellationToken);

        // Substitute title.
        if (Configuration.EnableTitleSubstitution)
            m.Title = Configuration.GetTitleSubstitutionTable().Substitute(m.Title);

        // Substitute actors.
        var substitutedActorNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Configuration.EnableActorSubstitution)
        {
            var substitutionTable = Configuration.GetActorSubstitutionTable();
            if (substitutionTable?.Any() == true)
            {
                var updatedActors = new List<string>();
                foreach (var originalActor in m.Actors ?? Enumerable.Empty<string>())
                {
                    if (!substitutionTable.TryGetValue(originalActor, out var replacement))
                    {
                        updatedActors.Add(originalActor);
                    }
                    else if (!string.IsNullOrWhiteSpace(replacement))
                    {
                        updatedActors.Add(replacement);
                        if (!string.Equals(
                                ActorIdentitySelection.NormalizeName(originalActor),
                                ActorIdentitySelection.NormalizeName(replacement),
                                StringComparison.OrdinalIgnoreCase))
                        {
                            substitutedActorNames.Add(ActorIdentitySelection.NormalizeName(replacement));
                        }
                    }
                }

                m.Actors = updatedActors.ToArray();
            }
        }

        // Substitute genres.
        if (Configuration.EnableGenreSubstitution)
            m.Genres = Configuration.GetGenreSubstitutionTable().Substitute(m.Genres).ToArray();

        // Translate movie info.
        if (Configuration.TranslationMode != TranslationMode.Disabled)
            await TranslateMovieInfo(m, info.MetadataLanguage, cancellationToken);

        // Distinct and clean blank list
        m.Genres = m.Genres?.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray() ?? Array.Empty<string>();
        m.Actors = m.Actors?.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray() ?? Array.Empty<string>();
        m.PreviewImages = m.PreviewImages?.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray() ??
                          Array.Empty<string>();

        // Build parameters.
        var displayNumber = m.Number;
#if __EMBY__
        if (!Configuration.EnableTemplate)
            displayNumber = MovieTitle.DisplayNumber(info.Name, info.Path, m.Number);
#endif
        var parameters = new Dictionary<string, string>
        {
            { @"{provider}", m.Provider },
            { @"{id}", m.Id },
            { @"{number}", displayNumber },
            { @"{title}", m.Title },
            { @"{series}", m.Series },
            { @"{maker}", m.Maker },
            { @"{label}", m.Label },
            { @"{director}", m.Director },
            { @"{actors}", m.Actors?.Any() == true ? string.Join(' ', m.Actors) : string.Empty },
            { @"{first_actor}", m.Actors?.FirstOrDefault() },
            { @"{year}", $"{m.ReleaseDate:yyyy}" },
            { @"{month}", $"{m.ReleaseDate:MM}" },
            { @"{date}", $"{m.ReleaseDate:yyyy-MM-dd}" }
        };

        var result = new MetadataResult<Movie>
        {
            Item = new Movie
            {
                Name = RenderTemplate(
                    Configuration.EnableTemplate
                        ? Configuration.NameTemplate
                        : PluginConfiguration.DefaultNameTemplate, parameters),
                Tagline = RenderTemplate(
                    Configuration.EnableTemplate
                        ? Configuration.TaglineTemplate
                        : PluginConfiguration.DefaultTaglineTemplate, parameters),
                OriginalTitle = originalTitle,
                Overview = m.Summary,
                OfficialRating = Rating,
                PremiereDate = m.ReleaseDate.GetValidDateTime(),
                ProductionYear = m.ReleaseDate.GetValidYear(),
                Genres = m.Genres?.Any() == true ? m.Genres : Array.Empty<string>()
            },
            HasMetadata = true
        };

        // Set provider id.
        result.Item.SetPid(Name, m.Provider, m.Id, pid.Position);

        // Set trailer url.
        var trailerUrl = !string.IsNullOrWhiteSpace(m.PreviewVideoUrl)
            ? m.PreviewVideoUrl
            : m.PreviewVideoHlsUrl;
        if (!string.IsNullOrWhiteSpace(trailerUrl))
            result.Item.SetTrailerUrl(trailerUrl);

        // Set community rating.
        if (Configuration.EnableRatings)
            result.Item.CommunityRating = m.Score > 0 ? (float)Math.Round(m.Score * 2, 1) : null;

        // Add collection.
        if (Configuration.EnableCollections && !string.IsNullOrWhiteSpace(m.Series))
        {
            result.Item.AddCollection(m.Series);
            Logger.Info("Add Collection for movie {0} [{1}]", pid.ToString(), m.Series);
        }

        // Add studio.
        if (!string.IsNullOrWhiteSpace(m.Maker))
            result.Item.AddStudio(m.Maker);

        // Add tag (series).
        if (!string.IsNullOrWhiteSpace(m.Series))
            result.Item.AddTag(m.Series);

        // Add tag (maker).
        if (!string.IsNullOrWhiteSpace(m.Maker))
            result.Item.AddTag(m.Maker);

        // Add tag (label).
        if (!string.IsNullOrWhiteSpace(m.Label))
            result.Item.AddTag(m.Label);

        // Add director.
        if (Configuration.EnableDirectors && !string.IsNullOrWhiteSpace(m.Director))
            result.AddPerson(new PersonInfo
            {
                Name = m.Director,
#if __EMBY__
                Type = PersonType.Director
#else
                Type = PersonKind.Director
#endif
            });

        // Add actors.
        foreach (var name in m.Actors ?? Enumerable.Empty<string>())
        {
            var actor = new PersonInfo
            {
                Name = name,
#if __EMBY__
                Type = PersonType.Actor,
#else
                Type = PersonKind.Actor,
#endif
            };
            var allowActorRef = !substitutedActorNames.Contains(ActorIdentitySelection.NormalizeName(name));
            var refResolution = allowActorRef
                ? ActorIdentitySelection.ResolveMovieActorRef(name, m.ActorRefs)
                : new ActorRefResolution(ActorRefMatchStatus.Missing, null);
            await SetActorImageUrl(actor, refResolution, cancellationToken);
            result.AddPerson(actor);
        }

#if __EMBY__
        if (directoryService != null && !Configuration.EnableTemplate && !string.IsNullOrEmpty(info.Path) &&
            string.Equals(pid.Provider, m.Provider, StringComparison.OrdinalIgnoreCase) && pid.Id == m.Id &&
            !string.IsNullOrWhiteSpace(originalTitle) && !string.IsNullOrWhiteSpace(m.Title))
        {
            // Keep only this scan's rendered title, without repeating the lookup or translation.
            var title = new MovieTitle(m.Number, result.Item.GetProviderId(Plugin.ProviderId),
                originalTitle, result.Item.Name);
            directoryService.AddOrUpdateCache(TitleCacheKey(info.Path), title);
        }
#endif
        return result;
    }

    public async Task<IEnumerable<RemoteSearchResult>> GetSearchResults(MovieInfo info,
        CancellationToken cancellationToken)
    {
        var pid = info.GetPid(Plugin.ProviderId);
        var searchResults = await GetMovieSearchResults(info, cancellationToken);

        var results = new List<RemoteSearchResult>();
        if (!searchResults.Any())
        {
            Logger.Warn("Movie not found or has been filtered: {0}", pid.Id);
            return results;
        }

        foreach (var m in searchResults)
        {
            var result = new RemoteSearchResult
            {
                Name = $"[{m.Provider}] {m.Number} {m.Title}",
                SearchProviderName = Name,
                PremiereDate = m.ReleaseDate.GetValidDateTime(),
                ProductionYear = m.ReleaseDate.GetValidYear(),
                ImageUrl = ApiClient.GetPrimaryImageApiUrl(m.Provider, m.Id, m.ThumbUrl, 1.0, true)
            };
            result.SetPid(Name, m.Provider, m.Id, pid.Position);
            results.Add(result);
        }

        return results;
    }

    internal async Task<List<MovieSearchResult>> GetMovieSearchResults(MovieInfo info,
        CancellationToken cancellationToken)
    {
        var pid = info.GetPid(Plugin.ProviderId);

        var searchResults = new List<MovieSearchResult>();
        if (string.IsNullOrWhiteSpace(pid.Id) || string.IsNullOrWhiteSpace(pid.Provider))
        {
#if __EMBY__
            // Emby may interpret a JAV number suffix as a production year. For example,
            // GANA-1928 arrives here as Name=GANA and Year=1928. Try the restored number
            // without fuzzy fallback first, then preserve the original search behavior.
            if (TryRestoreJavNumber(info.Name, info.Year, out var restoredName))
            {
                Logger.Info("Try restored movie number: {0}", restoredName);
                searchResults.AddRange(await ApiClient.SearchMovieAsync(
                    restoredName, pid.Provider, false, cancellationToken));
            }
#endif

            // Search movie by name.
            if (!searchResults.Any())
            {
                Logger.Info("Search for movie: {0}", info.Name);
                searchResults.AddRange(await ApiClient.SearchMovieAsync(info.Name, pid.Provider, cancellationToken));
            }
        }
        else
        {
            // Exact search.
            Logger.Info("Search for movie: {0}", pid.ToString());
            searchResults.Add(await ApiClient.GetMovieInfoAsync(pid.Provider, pid.Id,
                pid.Update != true, cancellationToken));
        }

        var hasCustomProviderFilter = false;
        if (Configuration.EnableMovieProviderFilter)
        {
            if (Configuration.GetMovieProviderFilter() is { } filter &&
                filter.Any()) // Apply only if filter is not empty.
            {
                hasCustomProviderFilter = true;
                // Filter out mismatched results.
                searchResults.RemoveAll(m => !filter.Contains(m.Provider, StringComparer.OrdinalIgnoreCase));
                // Reorder results by stable sort.
                searchResults = searchResults.OrderBy(m =>
                    filter.FindIndex(s => s.Equals(m.Provider, StringComparison.OrdinalIgnoreCase))).ToList();
            }
            else
            {
                Logger.Warn("Movie provider filter enabled but never used");
            }
        }

        // Keep provider priority as the tie-breaker, preferring exact JavDB matches
        // when no custom provider filter overrides order, and preferring exact JAV
        // numbers over fuzzy results from an earlier provider (MGMJ-007 vs MGMJ-070).
        var exactMatchQuery = GetExactMatchQuery(info);
        searchResults = JavNumberMatcher.ExactMatchesFirst(
            searchResults,
            exactMatchQuery,
            result => result.Number,
            result => result.Provider,
            preferExactJavDb: !hasCustomProviderFilter);

        return searchResults;
    }

    private static string GetExactMatchQuery(MovieInfo info)
    {
        var exactMatchQuery = info.Name;
#if __EMBY__
        if (TryRestoreJavNumber(info.Name, info.Year, out var restoredExactMatchQuery))
            exactMatchQuery = restoredExactMatchQuery;
#endif
        return exactMatchQuery;
    }

#if __EMBY__
    private static bool TryRestoreJavNumber(string name, int? year, out string restoredName)
    {
        restoredName = string.Empty;
        if (string.IsNullOrWhiteSpace(name) || year is null || year is < 1800 or > 2099)
            return false;

        // Only restore compact identifier-like names. Ordinary movie titles containing
        // spaces or punctuation deliberately continue through the original search path.
        if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9_]{1,15}$",
                RegexOptions.CultureInvariant))
            return false;

        restoredName = $"{name}-{year.Value}";
        return true;
    }
#endif

    private async Task SetActorImageUrl(PersonInfo actor, ActorRefResolution refResolution,
        CancellationToken cancellationToken)
    {
        try
        {
            switch (refResolution.Status)
            {
                case ActorRefMatchStatus.Conflict:
                    Logger.Warn("Conflicting actor_refs for {0}; skipping automatic actor binding", actor.Name);
                    return;

                case ActorRefMatchStatus.Matched:
                    var matchedRef = refResolution.Match;
                    actor.SetPid(Name, matchedRef.Provider, matchedRef.Id);
                    await PopulateActorImageFromProviderAsync(
                        actor, matchedRef.Provider, matchedRef.Id, matchedRef.ImageUrl, cancellationToken);
                    return;
            }

            var results = await ApiClient.SearchActorAsync(actor.Name, cancellationToken);
            if (results?.Any() != true)
            {
                Logger.Warn("Actor not found: {0}", actor.Name);
                return;
            }

            var firstResult = ActorIdentitySelection.UniqueNameFallback(actor.Name, results);
            if (firstResult == null) return;
            actor.SetPid(Name, firstResult.Provider, firstResult.Id);

            var fallbackImage = firstResult.Images?.FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));
            var fallbackProvider = firstResult.Provider;
            var fallbackId = firstResult.Id;

            // Preserve legacy Gfriends fallback when the matched identity is Gfriends.
            foreach (var result in results.Where(result =>
                         string.Equals(result.Provider, Gfriends, StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(result.Id, firstResult.Id, StringComparison.Ordinal) &&
                         result.Images?.Any(url => !string.IsNullOrWhiteSpace(url)) == true))
            {
                fallbackProvider = result.Provider;
                fallbackId = result.Id;
                fallbackImage = result.Images.First(url => !string.IsNullOrWhiteSpace(url));
            }

            await PopulateActorImageFromProviderAsync(
                actor, firstResult.Provider, firstResult.Id, fallbackImage, cancellationToken,
                fallbackProvider, fallbackId);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Logger.Error("Get actor image error: {0} ({1})", actor.Name, e.GetType().Name);
        }
    }

    private async Task PopulateActorImageFromProviderAsync(
        PersonInfo actor,
        string provider,
        string id,
        string fallbackImageUrl,
        CancellationToken cancellationToken,
        string fallbackProvider = null,
        string fallbackId = null)
    {
        try
        {
            var actorInfo = await ApiClient.GetActorInfoAsync(provider, id, cancellationToken);
            var image = ActorImageSelection.BuildAutomaticUrl(actorInfo, provider, id);
            if (image != null)
            {
                actor.ImageUrl = image;
                return;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Logger.Warn("Get actor info for image failed: {0}:{1} ({2})", provider, id, e.GetType().Name);
        }

        if (!string.IsNullOrWhiteSpace(fallbackImageUrl))
        {
            actor.ImageUrl = ApiClient.ResolveActorImageApiUrl(
                fallbackProvider ?? provider,
                fallbackId ?? id,
                fallbackImageUrl);
        }
    }

    private async Task ConvertToRealActorNames(MovieSearchResult m, CancellationToken cancellationToken)
    {
        if (!AvBaseSupportedProviderNames.Contains(m.Provider, StringComparer.OrdinalIgnoreCase)) return;

        try
        {
            var searchResults = await ApiClient.SearchMovieAsync(m.Id, AvBase, cancellationToken);
            if (searchResults?.Any() != true)
            {
                Logger.Warn("Movie not found on AVBASE: {0}", m.Id);
                return;
            }

            foreach (var result in searchResults)
            {
                var similarity = CalculateTitleSimilarity(m, result);

                Logger.Info("Calculate movie title similarity for {0} ({1}) and {2} ({3}): {4:0.00%}",
                    m.Id, m.Provider, result.Id, result.Provider, similarity);

                if (similarity >= 0.8)
                {
                    if (result.Actors?.Any() == true)
                    {
                        m.Actors = result.Actors;
                        m.ActorRefs = null;
                    }

                    return;
                }
            }

            Logger.Warn("No matching movie found on AVBASE for {0}", m.Id);
        }
        catch (Exception e)
        {
            Logger.Error("Convert to real actor names error: {0} ({1})", m.Number, e.Message);
        }
    }

    private static double CalculateTitleSimilarity(MovieSearchResult source, MovieSearchResult target)
    {
        var sourceKey = Normalize(source.Number + source.Title);
        var targetKey = Normalize(target.Number + target.Title);

        if (string.IsNullOrWhiteSpace(sourceKey) || string.IsNullOrWhiteSpace(targetKey))
            return 0.0;

        var distance = Levenshtein.Distance(sourceKey, targetKey);
        var avgLength = (sourceKey.Length + targetKey.Length) / 2.0;
        var similarity = 1.0 - distance / avgLength;

        return Math.Clamp(similarity, 0.0, 1.0);

        string Normalize(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
                return string.Empty;

            s = s.ToLowerInvariant();
            s = Regex.Replace(s, @"[\s\[\]\(\)【】（）]", "");
            return s.Trim();
        }
    }

    private async Task TranslateMovieInfo(Metadata.MovieInfo m, string language, CancellationToken cancellationToken)
    {
        try
        {
            Logger.Info("Translate movie info language: {0} => {1}", m.Number, language);
            await TranslationHelper.TranslateAsync(m, language, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception e)
        {
            Logger.Error("Translate error: {0}", e.Message);
        }
    }

    private static string RenderTemplate(string template, Dictionary<string, string> parameters)
    {
        if (string.IsNullOrWhiteSpace(template))
            return string.Empty;

        var sb = parameters.Where(kvp => template.Contains(kvp.Key))
            .Aggregate(new StringBuilder(template),
                (sb, kvp) => sb.Replace(kvp.Key, kvp.Value));

        return sb.ToString().Trim();
    }
}
