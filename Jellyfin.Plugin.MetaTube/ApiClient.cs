using System.Collections.Specialized;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Web;
using Jellyfin.Plugin.MetaTube.Configuration;
using Jellyfin.Plugin.MetaTube.Metadata;
#if __EMBY__
using MediaBrowser.Common.Net;
#endif

namespace Jellyfin.Plugin.MetaTube;

public static class ApiClient
{
    private const string ActorInfoApi = "/v1/actors";
    private const string MovieInfoApi = "/v1/movies";
    private const string ActorSearchApi = "/v1/actors/search";
    private const string MovieSearchApi = "/v1/movies/search";
    private const string PrimaryImageApi = "/v1/images/primary";
    private const string ThumbImageApi = "/v1/images/thumb";
    private const string BackdropImageApi = "/v1/images/backdrop";
    private const string TranslateApi = "/v1/translate";

    private static readonly AsyncLocal<TestContext> CurrentTestContext = new();

    internal static PluginConfiguration Configuration =>
        CurrentTestContext.Value?.Configuration ?? Plugin.Instance.Configuration;

    private static HttpClient ActiveHttpClient =>
        CurrentTestContext.Value?.HttpClient ?? DefaultHttpClient;

    private static string ActiveUserAgent =>
        CurrentTestContext.Value != null
            ? $"{Plugin.ProviderName}/test"
            : DefaultUserAgent;

    internal static IDisposable OverrideForTests(PluginConfiguration configuration, HttpMessageHandler handler = null)
    {
        var previous = CurrentTestContext.Value;
        var ownedClient = handler != null ? new HttpClient(handler, disposeHandler: false) : null;
        CurrentTestContext.Value = new TestContext(configuration, ownedClient);
        return new TestContextScope(previous, ownedClient);
    }

    private static string ComposeUrl(string path, NameValueCollection nv)
    {
        var query = HttpUtility.ParseQueryString(string.Empty);
        foreach (string key in nv) query.Add(key, nv.Get(key));

        // Build URL
        var uriBuilder = new UriBuilder(Configuration.Server)
        {
            Path = path,
            Query = query.ToString() ?? string.Empty
        };
        return uriBuilder.ToString();
    }

    private static string ComposeImageApiUrl(string path, string provider, string id, string url = default,
        double ratio = -1, double position = -1, bool auto = false, string badge = default,
        string version = default)
    {
        var nv = new NameValueCollection
        {
            { "url", url },
            { "ratio", ratio.ToString("R", CultureInfo.InvariantCulture) },
            { "pos", position.ToString("R", CultureInfo.InvariantCulture) },
            { "auto", auto.ToString() },
            { "badge", badge },
            { "quality", Configuration.DefaultImageQuality.ToString(CultureInfo.InvariantCulture) }
        };
        if (!string.IsNullOrWhiteSpace(version))
            nv.Add("v", version.Trim());

        return ComposeUrl(Path.Combine(path, provider, id), nv);
    }

    private static string ComposeInfoApiUrl(string path, string provider, string id, bool lazy)
    {
        return ComposeUrl(Path.Combine(path, provider, id), new NameValueCollection
        {
            { "lazy", lazy.ToString() }
        });
    }

    private static string ComposeSearchApiUrl(string path, string q, string provider, bool fallback)
    {
        return ComposeUrl(path, new NameValueCollection
        {
            { "q", q },
            { "provider", provider },
            { "fallback", fallback.ToString() }
        });
    }

    private static string ComposeTranslateApiUrl(string path, string q, string from, string to, string engine,
        NameValueCollection nv = null)
    {
        return ComposeUrl(path, new NameValueCollection
        {
            { "q", q },
            { "from", from },
            { "to", to },
            { "engine", engine },
            nv ?? new NameValueCollection()
        });
    }

    public static string GetPrimaryImageApiUrl(string provider, string id, double position = -1, string badge = default)
    {
        return ComposeImageApiUrl(PrimaryImageApi, provider, id,
            ratio: Configuration.PrimaryImageRatio, position: position, badge: badge);
    }

    public static string GetPrimaryImageApiUrl(string provider, string id, string url, double position = -1,
        bool auto = false, string badge = default)
    {
        return ComposeImageApiUrl(PrimaryImageApi, provider, id, url,
            Configuration.PrimaryImageRatio, position, auto, badge);
    }

    public static string GetActorPrimaryImageApiUrl(string provider, string id, string url, double position = 0.5,
        bool auto = true, string badge = default, string version = default)
    {
        return GetActorPrimaryImageApiUrl(provider, id, url, Configuration.ActorPrimaryImageRatio,
            position, auto, badge, version);
    }

    internal static string GetActorPrimaryImageApiUrl(string provider, string id, string url, double ratio,
        double position = 0.5, bool auto = true, string badge = default, string version = default)
    {
        var effectiveAuto = ratio != 0 && auto;
        return ComposeImageApiUrl(PrimaryImageApi, provider, id, url,
            ratio, position, effectiveAuto, badge, version);
    }

    internal static string ResolveActorImageApiUrl(string provider, string id, string imageUrl,
        double? ratioOverride = null, double position = 0.5, bool auto = true, string version = default)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
            return null;

        var trimmed = imageUrl.Trim();
        var ratio = ratioOverride ?? Configuration.ActorPrimaryImageRatio;
        var effectiveAuto = ratio != 0 && auto;

        // If the backend already returned a MetaTube image proxy URL (relative or same-server),
        // preserve its exact path and query/version parameters without double-wrapping it.
        if (TryBuildExistingProxyImageUrl(trimmed, ratio, position, effectiveAuto, version, out var existingProxyUrl))
            return existingProxyUrl;

        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(id))
            return null;

        return GetActorPrimaryImageApiUrl(provider.Trim(), id.Trim(), trimmed, ratio, position, auto, version: version);
    }

    private static bool TryBuildExistingProxyImageUrl(string rawUrl, double ratio, double position, bool auto,
        string version, out string resolvedUrl)
    {
        resolvedUrl = null;
        var server = Configuration.Server;
        if (string.IsNullOrWhiteSpace(server) || !Uri.TryCreate(server, UriKind.Absolute, out var serverUri))
            return false;

        Uri targetUri;
        if (rawUrl.StartsWith("/v1/images/", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(serverUri, rawUrl, out targetUri))
                return false;
        }
        else if (Uri.TryCreate(rawUrl, UriKind.Absolute, out var absoluteUri) &&
                 string.Equals(absoluteUri.Scheme, serverUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(absoluteUri.Host, serverUri.Host, StringComparison.OrdinalIgnoreCase) &&
                 absoluteUri.Port == serverUri.Port &&
                 absoluteUri.AbsolutePath.StartsWith("/v1/images/", StringComparison.OrdinalIgnoreCase))
        {
            targetUri = absoluteUri;
        }
        else
        {
            return false;
        }

        var query = HttpUtility.ParseQueryString(targetUri.Query);
        if (string.IsNullOrEmpty(query.Get("ratio")))
            query.Set("ratio", ratio.ToString("R", CultureInfo.InvariantCulture));
        if (string.IsNullOrEmpty(query.Get("pos")))
            query.Set("pos", position.ToString("R", CultureInfo.InvariantCulture));
        if (string.IsNullOrEmpty(query.Get("auto")))
            query.Set("auto", auto.ToString());
        if (string.IsNullOrEmpty(query.Get("quality")))
            query.Set("quality", Configuration.DefaultImageQuality.ToString(CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(version) && string.IsNullOrEmpty(query.Get("v")))
            query.Set("v", version.Trim());

        var builder = new UriBuilder(targetUri)
        {
            Query = query.ToString() ?? string.Empty
        };
        resolvedUrl = builder.ToString();
        return true;
    }

    public static string GetThumbImageApiUrl(string provider, string id)
    {
        return ComposeImageApiUrl(ThumbImageApi, provider, id);
    }

    public static string GetThumbImageApiUrl(string provider, string id, double position = -1,
        string badge = default)
    {
        return ComposeImageApiUrl(ThumbImageApi, provider, id, position: position, badge: badge);
    }

    public static string GetThumbImageApiUrl(string provider, string id, string url, double position = -1,
        bool auto = false, string badge = default)
    {
        return ComposeImageApiUrl(ThumbImageApi, provider, id, url, position: position, auto: auto, badge: badge);
    }

    public static string GetBackdropImageApiUrl(string provider, string id)
    {
        return ComposeImageApiUrl(BackdropImageApi, provider, id);
    }

    public static string GetBackdropImageApiUrl(string provider, string id, string url, double position = -1,
        bool auto = false)
    {
        return ComposeImageApiUrl(BackdropImageApi, provider, id, url, position: position, auto: auto);
    }

#if __EMBY__
    public static async Task<HttpResponseInfo> GetImageResponse(string url, CancellationToken cancellationToken)
#else
    public static async Task<HttpResponseMessage> GetImageResponse(string url, CancellationToken cancellationToken)
#endif
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("User-Agent", ActiveUserAgent);
        var response = await ActiveHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
#if __EMBY__
        return new HttpResponseInfo
        {
            Content = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            ContentLength = response.Content.Headers.ContentLength,
            ContentType = response.Content.Headers.ContentType?.ToString(),
            StatusCode = response.StatusCode,
            Headers = response.Content.Headers.ToDictionary(kvp => kvp.Key, kvp => string.Join(", ", kvp.Value))
        };
#else
        return response;
#endif
    }

    public static async Task<ActorInfo> GetActorInfoAsync(string provider, string id,
        CancellationToken cancellationToken)
    {
        return await GetActorInfoAsync(provider, id, true /* default */, cancellationToken);
    }

    public static async Task<ActorInfo> GetActorInfoAsync(string provider, string id, bool lazy,
        CancellationToken cancellationToken)
    {
        var apiUrl = ComposeInfoApiUrl(ActorInfoApi, provider, id, lazy);
        var actor = await GetDataAsync<ActorInfo>(apiUrl, true, cancellationToken);
        if ((!string.IsNullOrWhiteSpace(actor.Provider) &&
             !string.Equals(actor.Provider, provider, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(actor.Id) && !string.Equals(actor.Id, id, StringComparison.Ordinal)))
            throw new InvalidDataException("Actor response does not match the requested identity.");
        return actor;
    }

    public static async Task<MovieInfo> GetMovieInfoAsync(string provider, string id,
        CancellationToken cancellationToken)
    {
        return await GetMovieInfoAsync(provider, id, true /* default */, cancellationToken);
    }

    public static async Task<MovieInfo> GetMovieInfoAsync(string provider, string id, bool lazy,
        CancellationToken cancellationToken)
    {
        var apiUrl = ComposeInfoApiUrl(MovieInfoApi, provider, id, lazy);
        return await GetDataAsync<MovieInfo>(apiUrl, true, cancellationToken);
    }

    public static async Task<List<ActorSearchResult>> SearchActorAsync(string q,
        CancellationToken cancellationToken)
    {
        return await SearchActorAsync(q, string.Empty, cancellationToken);
    }

    public static async Task<List<ActorSearchResult>> SearchActorAsync(string q, string provider,
        CancellationToken cancellationToken)
    {
        return await SearchActorAsync(q, provider, true /* default */, cancellationToken);
    }

    public static async Task<List<ActorSearchResult>> SearchActorAsync(string q, string provider,
        bool fallback, CancellationToken cancellationToken)
    {
        var apiUrl = ComposeSearchApiUrl(ActorSearchApi, q, provider, fallback);
        return await GetDataAsync<List<ActorSearchResult>>(apiUrl, true, cancellationToken);
    }

    public static async Task<List<MovieSearchResult>> SearchMovieAsync(string q,
        CancellationToken cancellationToken)
    {
        return await SearchMovieAsync(q, string.Empty, cancellationToken);
    }

    public static async Task<List<MovieSearchResult>> SearchMovieAsync(string q, string provider,
        CancellationToken cancellationToken)
    {
        return await SearchMovieAsync(q, provider, true /* default */, cancellationToken);
    }

    public static async Task<List<MovieSearchResult>> SearchMovieAsync(string q, string provider,
        bool fallback, CancellationToken cancellationToken)
    {
        var apiUrl = ComposeSearchApiUrl(MovieSearchApi, q, provider, fallback);
        return await GetDataAsync<List<MovieSearchResult>>(apiUrl, true, cancellationToken);
    }

    public static async Task<TranslationInfo> TranslateAsync(string q, string from, string to, string engine,
        NameValueCollection nv, CancellationToken cancellationToken)
    {
        var apiUrl = ComposeTranslateApiUrl(TranslateApi, q, from, to, engine, nv);
        return await GetDataAsync<TranslationInfo>(apiUrl, false, cancellationToken);
    }

    private static async Task<T> GetDataAsync<T>(string url, bool requireAuth,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var request = new HttpRequestMessage(HttpMethod.Get, url);

        // Add General Headers.
        request.Headers.Add("Accept", "application/json");
        request.Headers.Add("User-Agent", ActiveUserAgent);

        // Set API Authorization Token.
        if (requireAuth && !string.IsNullOrWhiteSpace(Configuration.Token))
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", Configuration.Token);

        var response = await ActiveHttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);

        // Nullable forgiving reason:
        // Response is unlikely to be null.
        // If it happens to be null, an exception is planed to be thrown either way.
        var apiResponse = (await response.Content!
            .ReadFromJsonAsync<ResponseInfo<T>>(cancellationToken: cancellationToken).ConfigureAwait(false))!;

        // EnsureSuccessStatusCode ignoring reason:
        // When the status is unsuccessful, the API response contains error details.
        if (!response.IsSuccessStatusCode && apiResponse.Error != null)
            throw new Exception($"API request error: {apiResponse.Error.Code} ({apiResponse.Error.Message})");

        // Note: data field must not be null if there are no errors.
        if (apiResponse.Data == null)
            throw new Exception("Response data field is null");

        return apiResponse.Data;
    }

    #region Http

    private static readonly HttpClient DefaultHttpClient;
    private static string DefaultUserAgent => $"{Plugin.ProviderName}/{Plugin.Instance.Version}";

    static ApiClient()
    {
        DefaultHttpClient = new HttpClient(new SocketsHttpHandler
        {
            // Connect Timeout.
            ConnectTimeout = TimeSpan.FromSeconds(30),

            // TCP Keep Alive.
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always,
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(30),

            // Connection Pooling.
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(90)
        });
    }

    private sealed class TestContext
    {
        public TestContext(PluginConfiguration configuration, HttpClient httpClient)
        {
            Configuration = configuration;
            HttpClient = httpClient;
        }

        public PluginConfiguration Configuration { get; }
        public HttpClient HttpClient { get; }
    }

    private sealed class TestContextScope : IDisposable
    {
        private readonly TestContext _previous;
        private readonly HttpClient _ownedClient;
        private bool _disposed;

        public TestContextScope(TestContext previous, HttpClient ownedClient)
        {
            _previous = previous;
            _ownedClient = ownedClient;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            CurrentTestContext.Value = _previous;
            _ownedClient?.Dispose();
        }
    }

    #endregion
}
