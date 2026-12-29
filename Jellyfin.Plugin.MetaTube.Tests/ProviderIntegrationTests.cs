using System.Net;
using System.Text;
using System.Web;
using Jellyfin.Plugin.MetaTube.Configuration;
using Jellyfin.Plugin.MetaTube.Extensions;
using Jellyfin.Plugin.MetaTube.Providers;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using Xunit;
#if __EMBY__
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Logging;
#else
using Microsoft.Extensions.Logging.Abstractions;
#endif

namespace Jellyfin.Plugin.MetaTube.Tests;

public sealed class ProviderIntegrationTests
{
    private static PluginConfiguration ProductionLikeConfig() => new()
    {
        Server = "http://metatube:8080",
        Token = "test-token",
        EnableRealActorNames = false,
        EnableActorSubstitution = false,
        EnableMovieProviderFilter = false,
        PrimaryImageRatio = -1,
        ActorPrimaryImageRatio = 0,
        DefaultImageQuality = 90
    };

    private static MovieProvider CreateMovieProvider()
    {
#if __EMBY__
        return new MovieProvider(new NullLogManager());
#else
        return new MovieProvider(NullLogger<MovieProvider>.Instance);
#endif
    }

    private static ActorProvider CreateActorProvider()
    {
#if __EMBY__
        return new ActorProvider(new NullLogManager());
#else
        return new ActorProvider(NullLogger<ActorProvider>.Instance);
#endif
    }

    private static ActorImageProvider CreateActorImageProvider()
    {
#if __EMBY__
        return new ActorImageProvider(new NullLogManager());
#else
        return new ActorImageProvider(NullLogger<ActorImageProvider>.Instance);
#endif
    }

    private static MovieImageProvider CreateMovieImageProvider()
    {
#if __EMBY__
        return new MovieImageProvider(new NullLogManager());
#else
        return new MovieImageProvider(NullLogger<MovieImageProvider>.Instance);
#endif
    }

    private static async Task<MetadataResult<Movie>> InvokeMovieEntryPointAsync(
        MovieProvider provider,
        MovieInfo info,
        CancellationToken cancellationToken)
    {
#if __EMBY__
        var withOptions = (IRemoteMetadataProviderWithOptions<Movie, MovieInfo>)provider;
        return await withOptions.GetMetadata(new RemoteMetadataFetchOptions<MovieInfo>
        {
            SearchInfo = info
        }, cancellationToken);
#else
        return await provider.GetMetadata(info, cancellationToken);
#endif
    }

    private static async Task<IReadOnlyList<MediaBrowser.Model.Providers.RemoteImageInfo>> GetRemoteImagesAsync(
        ActorImageProvider provider,
        Person person,
        CancellationToken cancellationToken)
    {
#if __EMBY__
        return (await provider.GetImages(person, new LibraryOptions(), cancellationToken)).ToList();
#else
        return (await provider.GetImages(person, cancellationToken)).ToList();
#endif
    }

    private static async Task<IReadOnlyList<MediaBrowser.Model.Providers.RemoteImageInfo>> GetRemoteImagesAsync(
        MovieImageProvider provider,
        Movie movie,
        CancellationToken cancellationToken)
    {
#if __EMBY__
        return (await provider.GetImages(movie, new LibraryOptions(), cancellationToken)).ToList();
#else
        return (await provider.GetImages(movie, cancellationToken)).ToList();
#endif
    }

    [Fact]
    public async Task MovieProvider_NewMovie_PrefersExactJavDbAndBindsActorRefDirectlyWithoutNameSearch()
    {
        var requestedPaths = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            var pathAndQuery = req.RequestUri!.PathAndQuery;
            requestedPaths.Add(pathAndQuery);

            if (req.RequestUri.AbsolutePath == "/v1/movies/search")
            {
                return JsonResponse("""
                    {
                      "data": [
                        {
                          "provider": "FANZA",
                          "id": "1stars00778",
                          "number": "STARS-778",
                          "title": "FANZA Title",
                          "release_date": "2023-03-09T00:00:00Z"
                        },
                        {
                          "provider": "JavDB",
                          "id": "jdb778",
                          "number": "STARS-778",
                          "title": "JavDB Title",
                          "release_date": "2023-03-09T00:00:00Z"
                        }
                      ]
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/movies/JavDB/jdb778")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDB",
                        "id": "jdb778",
                        "number": "STARS-778",
                        "title": "JavDB Canonical Title",
                        "maker": "SOD Create",
                        "series": "STARS Series",
                        "genres": ["単体作品"],
                        "actors": ["神木麗"],
                        "actor_refs": [
                          {"provider":"JavDBActor","id":"65v5Q","name":"神木麗"}
                        ],
                        "score": 4.5,
                        "release_date": "2023-03-09T00:00:00Z"
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/JavDBActor/65v5Q")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDBActor",
                        "id": "65v5Q",
                        "name": "神木麗",
                        "birthday": "1999-12-20T00:00:00Z",
                        "debut_date": "0001-01-01T00:00:00Z",
                        "summary": "2022年4月デビュー。",
                        "images": [
                          "https://sod.example/kamiki.jpg",
                          "https://bitfan.example/kamiki.jpg",
                          "https://javdb.example/kamiki.jpg"
                        ],
                        "image_sources": [
                          {"source":"SOD","url":"https://sod.example/kamiki.jpg","width":1200,"height":1600},
                          {"source":"Bitfan","url":"https://bitfan.example/kamiki.jpg","width":1000,"height":1400},
                          {"source":"JavDBActor","url":"https://javdb.example/kamiki.jpg","width":400,"height":400}
                        ]
                      }
                    }
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {pathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var movieProvider = CreateMovieProvider();
            var result = await InvokeMovieEntryPointAsync(
                movieProvider,
                new MovieInfo { Name = "STARS-778" },
                CancellationToken.None);

            Assert.True(result.HasMetadata);
            Assert.Equal("JavDB:jdb778", result.Item.GetProviderId(Plugin.ProviderId));
            Assert.Equal("JavDB Canonical Title", result.Item.OriginalTitle);
            Assert.Single(result.People);

            var actor = result.People[0];
            Assert.Equal("神木麗", actor.Name);
            Assert.Equal("JavDBActor:65v5Q", actor.GetProviderId(Plugin.ProviderId));
            Assert.DoesNotContain(requestedPaths, p => p.StartsWith("/v1/actors/search", StringComparison.Ordinal));

            // Automatic actor image URL must exactly match the first remote candidate from ActorImageProvider.
            var person = new Person { Name = "神木麗" };
            person.SetPid(Plugin.ProviderName, "JavDBActor", "65v5Q");
            var remoteImages = await GetRemoteImagesAsync(CreateActorImageProvider(), person, CancellationToken.None);

            Assert.Equal(3, remoteImages.Count);
            Assert.Equal(remoteImages[0].Url, actor.ImageUrl);
            Assert.Equal(1200, remoteImages[0].Width);
            Assert.Equal(1600, remoteImages[0].Height);

            var imageQuery = HttpUtility.ParseQueryString(new Uri(actor.ImageUrl).Query);
            Assert.Equal("0", imageQuery["ratio"]);
            Assert.Equal("False", imageQuery["auto"]);
        }
    }

    [Fact]
    public async Task MovieProvider_ExistingBinding_PreservesOriginalProviderAndId()
    {
        var requestedPaths = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            requestedPaths.Add(req.RequestUri!.AbsolutePath);

            if (req.RequestUri.AbsolutePath == "/v1/movies/FANZA/1stars00778")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "FANZA",
                        "id": "1stars00778",
                        "number": "STARS-778",
                        "title": "Existing FANZA Movie",
                        "actors": ["神木麗"],
                        "actor_refs": [{"provider":"FANZA","name":"神木麗","id":"1076785"}],
                        "release_date": "2023-03-09T00:00:00Z"
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/search")
                return JsonResponse("""{"data":[{"provider":"JavDBActor","id":"65v5Q","name":"神木麗"}]}""");
            if (req.RequestUri.AbsolutePath == "/v1/actors/JavDBActor/65v5Q")
                return JsonResponse("""{"data":{"provider":"JavDBActor","id":"65v5Q","name":"神木麗","images":[]}}""");
            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var info = new MovieInfo { Name = "STARS-778" };
            info.SetPid(Plugin.ProviderName, "FANZA", "1stars00778");

            var result = await InvokeMovieEntryPointAsync(CreateMovieProvider(), info, CancellationToken.None);

            Assert.True(result.HasMetadata);
            Assert.Equal("FANZA:1stars00778", result.Item.GetProviderId(Plugin.ProviderId));
            Assert.DoesNotContain("/v1/movies/search", requestedPaths);
            Assert.Equal("JavDBActor:65v5Q", Assert.Single(result.People).GetProviderId(Plugin.ProviderId));
            Assert.DoesNotContain("/v1/actors/FANZA/1076785", requestedPaths);
        }
    }

    [Fact]
    public async Task ActorProvider_RejectsMismatchedResponseIdentity()
    {
        var handler = new StubHttpMessageHandler(_ => JsonResponse(
            """{"data":{"provider":"JavDBActor","id":"65v5q","name":"Other","images":[]}}"""));
        using var scope = ApiClient.OverrideForTests(ProductionLikeConfig(), handler);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ApiClient.GetActorInfoAsync("JavDBActor", "65v5Q", CancellationToken.None));
    }

    [Fact]
    public async Task MovieProvider_MultiActorCast_BindsDirectMatchStopsOnConflictAndFallsBackWhenRefMissing()
    {
        var searchedActors = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/movies/JavDB/multi1")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDB",
                        "id": "multi1",
                        "number": "TEST-001",
                        "title": "Multi Cast",
                        "actors": ["神木麗", "同名衝突", "旧方式女優"],
                        "actor_refs": [
                          {"provider":"JavDBActor","id":"65v5Q","name":"神木麗"},
                          {"provider":"JavDBActor","id":"AbCd","name":"同名衝突"},
                          {"provider":"JavDBActor","id":"abcd","name":"同名衝突"}
                        ],
                        "release_date": "2024-01-01T00:00:00Z"
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/JavDBActor/65v5Q")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDBActor",
                        "id": "65v5Q",
                        "name": "神木麗",
                        "images": ["https://sod.example/65v5Q.jpg"]
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/search")
            {
                var q = HttpUtility.ParseQueryString(req.RequestUri.Query)["q"];
                searchedActors.Add(q);
                if (q == "旧方式女優")
                {
                    return JsonResponse("""
                        {
                          "data": [
                            {
                              "provider": "Gfriends",
                              "id": "legacy-actor",
                              "name": "旧方式女優",
                              "images": ["https://gfriends.example/legacy.jpg"]
                            }
                          ]
                        }
                        """);
                }

                throw new InvalidOperationException($"Unexpected actor search for: {q}");
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/Gfriends/legacy-actor")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "Gfriends",
                        "id": "legacy-actor",
                        "name": "旧方式女優",
                        "images": ["https://gfriends.example/legacy.jpg"]
                      }
                    }
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var info = new MovieInfo { Name = "TEST-001" };
            info.SetPid(Plugin.ProviderName, "JavDB", "multi1");

            var result = await InvokeMovieEntryPointAsync(CreateMovieProvider(), info, CancellationToken.None);

            Assert.Equal(3, result.People.Count);

            var direct = result.People.Single(p => p.Name == "神木麗");
            Assert.Equal("JavDBActor:65v5Q", direct.GetProviderId(Plugin.ProviderId));
            Assert.False(string.IsNullOrWhiteSpace(direct.ImageUrl));

            var conflict = result.People.Single(p => p.Name == "同名衝突");
            Assert.True(string.IsNullOrWhiteSpace(conflict.GetProviderId(Plugin.ProviderId)));
            Assert.True(string.IsNullOrWhiteSpace(conflict.ImageUrl));

            var fallback = result.People.Single(p => p.Name == "旧方式女優");
            Assert.Equal("Gfriends:legacy-actor", fallback.GetProviderId(Plugin.ProviderId));
            Assert.False(string.IsNullOrWhiteSpace(fallback.ImageUrl));

            Assert.Equal(new[] { "旧方式女優" }, searchedActors);
        }
    }

    [Fact]
    public async Task ActorProvider_PreservesLegacyBindingsAndRendersSafePlainTextWithPartialDateSafety()
    {
        var requestedPaths = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            requestedPaths.Add(req.RequestUri!.AbsolutePath);

            if (req.RequestUri.AbsolutePath == "/v1/actors/AV-LEAGUE/1001")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "AV-LEAGUE",
                        "id": "1001",
                        "name": "神木麗",
                        "birthday": "1999-12-20T00:00:00Z",
                        "debut_date": "2022-04",
                        "height": 169,
                        "summary": "2022年4月デビュー。<script>bad()</script><b>SOD</b>"
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/Gfriends/gf-id")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "Gfriends",
                        "id": "gf-id",
                        "name": "旧女優",
                        "birthday": "1998-05",
                        "debut_date": "0001-01-01T00:00:00Z",
                        "images": ["https://gfriends.example/gf.jpg"]
                      }
                    }
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var actorProvider = CreateActorProvider();

            // Legacy AV-LEAGUE binding stays on AV-LEAGUE and renders safe plain text + year-month debut.
            var avLeagueLookup = new PersonLookupInfo { Name = "神木麗" };
            avLeagueLookup.SetPid(Plugin.ProviderName, "AV-LEAGUE", "1001");
            var avLeagueResult = await actorProvider.GetMetadata(avLeagueLookup, CancellationToken.None);

            Assert.True(avLeagueResult.HasMetadata);
            Assert.Equal("AV-LEAGUE:1001", avLeagueResult.Item.GetProviderId(Plugin.ProviderId));
            Assert.Equal(new DateTime(1999, 12, 20, 0, 0, 0, DateTimeKind.Utc), avLeagueResult.Item.PremiereDate);
            Assert.Equal(1999, avLeagueResult.Item.ProductionYear);
            Assert.Contains("デビュー: 2022年4月", avLeagueResult.Item.Overview);
            Assert.DoesNotContain("2022年4月1日", avLeagueResult.Item.Overview);
            Assert.Contains("2022年4月デビュー。SOD", avLeagueResult.Item.Overview);
            Assert.DoesNotContain("<", avLeagueResult.Item.Overview);

            // Legacy Gfriends binding stays on Gfriends and does not fabricate PremiereDate from year-month birthday.
            var gfriendsLookup = new PersonLookupInfo { Name = "旧女優" };
            gfriendsLookup.SetPid(Plugin.ProviderName, "Gfriends", "gf-id");
            var gfriendsResult = await actorProvider.GetMetadata(gfriendsLookup, CancellationToken.None);

            Assert.True(gfriendsResult.HasMetadata);
            Assert.Equal("Gfriends:gf-id", gfriendsResult.Item.GetProviderId(Plugin.ProviderId));
            Assert.Null(gfriendsResult.Item.PremiereDate);
            Assert.Null(gfriendsResult.Item.ProductionYear);
            Assert.Contains("生年月日: 1998年5月", gfriendsResult.Item.Overview);
            Assert.DoesNotContain("1998年5月1日", gfriendsResult.Item.Overview);
            Assert.DoesNotContain("/v1/actors/search", requestedPaths);
        }
    }

    [Fact]
    public async Task MovieImageProvider_KeepsMovieRatioIndependentFromActorImageRatio()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/movies/JavDB/jdb778")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDB",
                        "id": "jdb778",
                        "number": "STARS-778",
                        "title": "Sample",
                        "cover_url": "https://img.example/cover.jpg",
                        "preview_images": ["https://img.example/p1.jpg"]
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/JavDBActor/65v5Q")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDBActor",
                        "id": "65v5Q",
                        "name": "神木麗",
                        "images": ["https://sod.example/kamiki.jpg"]
                      }
                    }
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        var config = ProductionLikeConfig();
        config.PrimaryImageRatio = 0.72;
        config.ActorPrimaryImageRatio = 0;

        using (ApiClient.OverrideForTests(config, handler))
        {
            var movie = new Movie { Name = "STARS-778", Path = "/movies/STARS-778/STARS-778.mp4" };
            movie.SetPid(Plugin.ProviderName, "JavDB", "jdb778");
            var movieImages = await GetRemoteImagesAsync(CreateMovieImageProvider(), movie, CancellationToken.None);

            var primaryMovieImage = movieImages.First(img => img.Type == MediaBrowser.Model.Entities.ImageType.Primary);
            Assert.Equal("0.72", HttpUtility.ParseQueryString(new Uri(primaryMovieImage.Url).Query)["ratio"]);

            var person = new Person { Name = "神木麗" };
            person.SetPid(Plugin.ProviderName, "JavDBActor", "65v5Q");
            var actorImages = await GetRemoteImagesAsync(CreateActorImageProvider(), person, CancellationToken.None);

            Assert.Single(actorImages);
            var actorQuery = HttpUtility.ParseQueryString(new Uri(actorImages[0].Url).Query);
            Assert.Equal("0", actorQuery["ratio"]);
            Assert.Equal("False", actorQuery["auto"]);
        }
    }

    [Fact]
    public async Task ActorProvider_GetSearchResults_UsesActorImageRatio()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/actors/search")
            {
                return JsonResponse("""
                    {
                      "data": [
                        {
                          "provider": "JavDBActor",
                          "id": "65v5Q",
                          "name": "神木麗",
                          "images": ["https://sod.example/kamiki.jpg"]
                        }
                      ]
                    }
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var results = (await CreateActorProvider().GetSearchResults(
                new PersonLookupInfo { Name = "神木麗" }, CancellationToken.None)).ToList();

            Assert.Single(results);
            var query = HttpUtility.ParseQueryString(new Uri(results[0].ImageUrl).Query);
            Assert.Equal("0", query["ratio"]);
            Assert.Equal("False", query["auto"]);
        }
    }

    [Fact]
    public async Task MovieProvider_LegacyApiWithoutActorRefs_FallsBackToExactSelectionAndAvoidsAmbiguousBind()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/movies/JavDB/legacy1")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDB",
                        "id": "legacy1",
                        "number": "OLD-001",
                        "title": "Legacy Movie",
                        "actors": ["唯一女優", "同名女優"],
                        "release_date": "2022-05-01T00:00:00Z"
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/search")
            {
                var q = HttpUtility.ParseQueryString(req.RequestUri.Query)["q"];
                if (q == "唯一女優")
                {
                    return JsonResponse("""
                        {
                          "data": [
                            {"provider":"JavDBActor","id":"uN1q","name":"唯一女優","images":["https://img.example/u1.jpg"]}
                          ]
                        }
                        """);
                }

                if (q == "同名女優")
                {
                    return JsonResponse("""
                        {
                          "data": [
                            {"provider":"JavDBActor","id":"dup1","name":"同名女優","images":["https://img.example/d1.jpg"]},
                            {"provider":"JavDBActor","id":"dup2","name":"同名女優","images":["https://img.example/d2.jpg"]}
                          ]
                        }
                        """);
                }
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/JavDBActor/uN1q")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDBActor",
                        "id": "uN1q",
                        "name": "唯一女優",
                        "images": ["https://img.example/u1-hq.jpg", "https://img.example/u1.jpg"]
                      }
                    }
                    """);
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var info = new MovieInfo { Name = "OLD-001" };
            info.SetPid(Plugin.ProviderName, "JavDB", "legacy1");

            var result = await InvokeMovieEntryPointAsync(CreateMovieProvider(), info, CancellationToken.None);

            var unique = result.People.Single(p => p.Name == "唯一女優");
            Assert.Equal("JavDBActor:uN1q", unique.GetProviderId(Plugin.ProviderId));
            var uniqueQuery = HttpUtility.ParseQueryString(new Uri(unique.ImageUrl).Query);
            Assert.Equal("https://img.example/u1-hq.jpg", uniqueQuery["url"]);
            Assert.Equal("0", uniqueQuery["ratio"]);

            var ambiguous = result.People.Single(p => p.Name == "同名女優");
            Assert.True(string.IsNullOrWhiteSpace(ambiguous.GetProviderId(Plugin.ProviderId)));
            Assert.True(string.IsNullOrWhiteSpace(ambiguous.ImageUrl));
        }
    }

    [Fact]
    public async Task MovieProvider_ActorRefDirectBind_KeepsIdAndUsesRefImageFallbackWhenActorInfoFails()
    {
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/movies/JavDB/fail1")
            {
                return JsonResponse("""
                    {
                      "data": {
                        "provider": "JavDB",
                        "id": "fail1",
                        "number": "STARS-818",
                        "title": "Sample 818",
                        "actors": ["神木麗"],
                        "actor_refs": [
                          {"provider":"JavDBActor","id":"65v5Q","name":"神木麗","image_url":"https://javdb.example/65v5Q.jpg"}
                        ],
                        "release_date": "2023-04-06T00:00:00Z"
                      }
                    }
                    """);
            }

            if (req.RequestUri.AbsolutePath == "/v1/actors/JavDBActor/65v5Q")
            {
                return new HttpResponseMessage(HttpStatusCode.BadGateway)
                {
                    Content = new StringContent("""{"error":{"code":502,"message":"upstream timeout"}}""",
                        Encoding.UTF8, "application/json")
                };
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var info = new MovieInfo { Name = "STARS-818" };
            info.SetPid(Plugin.ProviderName, "JavDB", "fail1");

            var result = await InvokeMovieEntryPointAsync(CreateMovieProvider(), info, CancellationToken.None);

            Assert.True(result.HasMetadata);
            var actor = Assert.Single(result.People);
            Assert.Equal("JavDBActor:65v5Q", actor.GetProviderId(Plugin.ProviderId));
            var query = HttpUtility.ParseQueryString(new Uri(actor.ImageUrl).Query);
            Assert.Equal("https://javdb.example/65v5Q.jpg", query["url"]);
            Assert.Equal("0", query["ratio"]);
        }
    }

    [Fact]
    public async Task ActorImageProvider_RetainsAllVerifiedImagesAndUpdatesCacheKeyOnSameImageVersionBump()
    {
        var version = 1;
        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/v1/actors/JavDBActor/65v5Q")
            {
                var payload = version == 1
                    ? """
                      {
                        "data": {
                          "provider": "JavDBActor",
                          "id": "65v5Q",
                          "name": "神木麗",
                          "images": [
                            "https://sod.example/kamiki.jpg?v=1",
                            "https://bitfan.example/kamiki.jpg",
                            "https://funstar.example/kamiki.jpg",
                            "https://fanza.example/kamiki.jpg",
                            "https://gfriends.example/kamiki.jpg",
                            "https://javdb.example/kamiki.jpg"
                          ],
                          "image_sources": [
                            {"source":"SOD","url":"https://sod.example/kamiki.jpg?v=1","width":1200,"height":1600},
                            {"source":"Bitfan","url":"https://bitfan.example/kamiki.jpg","width":1000,"height":1400,"version":"etag-1"}
                          ]
                        }
                      }
                      """
                    : """
                      {
                        "data": {
                          "provider": "JavDBActor",
                          "id": "65v5Q",
                          "name": "神木麗",
                          "images": [
                            "https://sod.example/kamiki.jpg?v=2",
                            "https://bitfan.example/kamiki.jpg",
                            "https://funstar.example/kamiki.jpg",
                            "https://fanza.example/kamiki.jpg",
                            "https://gfriends.example/kamiki.jpg",
                            "https://javdb.example/kamiki.jpg"
                          ],
                          "image_sources": [
                            {"source":"SOD","url":"https://sod.example/kamiki.jpg?v=2","width":1200,"height":1600},
                            {"source":"Bitfan","url":"https://bitfan.example/kamiki.jpg","width":1000,"height":1400,"version":"etag-2"}
                          ]
                        }
                      }
                      """;
                return JsonResponse(payload);
            }

            throw new InvalidOperationException($"Unexpected request: {req.RequestUri.PathAndQuery}");
        });

        using (ApiClient.OverrideForTests(ProductionLikeConfig(), handler))
        {
            var person = new Person { Name = "神木麗" };
            person.SetPid(Plugin.ProviderName, "JavDBActor", "65v5Q");
            var provider = CreateActorImageProvider();

            var firstRun = await GetRemoteImagesAsync(provider, person, CancellationToken.None);
            version = 2;
            var secondRun = await GetRemoteImagesAsync(provider, person, CancellationToken.None);

            Assert.Equal(6, firstRun.Count);
            Assert.Equal(6, secondRun.Count);
            Assert.NotEqual(firstRun[0].Url, secondRun[0].Url);
            Assert.NotEqual(firstRun[1].Url, secondRun[1].Url);
            Assert.Equal(firstRun[2].Url, secondRun[2].Url);
            Assert.Equal("etag-1", HttpUtility.ParseQueryString(new Uri(firstRun[1].Url).Query)["v"]);
            Assert.Equal("etag-2", HttpUtility.ParseQueryString(new Uri(secondRun[1].Url).Query)["v"]);
        }
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }

#if __EMBY__
    private sealed class NullLogManager : ILogManager
    {
        public event EventHandler LoggerLoaded { add { } remove { } }
        public LogSeverity LogSeverity { get; set; } = LogSeverity.Info;
        public string LogFilePath => string.Empty;
        public string ExceptionMessagePrefix { get; set; } = string.Empty;
        public ILogger GetLogger(string name) => new NullLogger();
        public Task ReloadLogger(LogSeverity level, CancellationToken cancellationToken) => Task.CompletedTask;
        public void Flush() { }
        public void AddConsoleOutput() { }
        public void RemoveConsoleOutput() { }
    }

    private sealed class NullLogger : ILogger
    {
        public void Info(string message, params object[] paramList) { }
        public void Error(string message, params object[] paramList) { }
        public void Warn(string message, params object[] paramList) { }
        public void Debug(string message, params object[] paramList) { }
        public void Fatal(string message, params object[] paramList) { }
        public void FatalException(string message, Exception exception, params object[] paramList) { }
        public void LogMultiline(string message, LogSeverity severity, StringBuilder additionalContent) { }
        public void ErrorException(string message, Exception exception, params object[] paramList) { }
        public void Log(LogSeverity severity, string message, params object[] paramList) { }
        public void Log(LogSeverity severity, ReadOnlyMemory<char> message) { }
        public void Info(ReadOnlyMemory<char> message) { }
        public void Error(ReadOnlyMemory<char> message) { }
        public void Warn(ReadOnlyMemory<char> message) { }
        public void Debug(ReadOnlyMemory<char> message) { }
    }
#endif
}
