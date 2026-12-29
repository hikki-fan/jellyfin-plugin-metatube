using System.Text.Json;
using System.Web;
using Jellyfin.Plugin.MetaTube.Configuration;
using Jellyfin.Plugin.MetaTube.Extensions;
using Jellyfin.Plugin.MetaTube.Helpers;
using Jellyfin.Plugin.MetaTube.Metadata;
using Jellyfin.Plugin.MetaTube.Providers;
using Xunit;

namespace Jellyfin.Plugin.MetaTube.Tests;

public sealed class ActorMetadataAndImageTests
{
    private static PluginConfiguration CreateConfig(
        double primaryImageRatio = -1,
        double actorPrimaryImageRatio = 0,
        int quality = 90) =>
        new()
        {
            Server = "http://metatube:8080",
            PrimaryImageRatio = primaryImageRatio,
            ActorPrimaryImageRatio = actorPrimaryImageRatio,
            DefaultImageQuality = quality,
            EnableRealActorNames = false,
            EnableActorSubstitution = false
        };

    [Fact]
    public void MovieInfo_DeserializesOptionalActorRefsAndPreservesLegacyCompatibility()
    {
        const string newJson = """
            {
              "provider": "JavDB",
              "id": "abc12",
              "number": "STARS-778",
              "title": "Sample",
              "actors": ["神木麗"],
              "actor_refs": [
                {"provider":"JavDBActor","id":"65v5Q","name":"神木麗"}
              ]
            }
            """;

        var modern = JsonSerializer.Deserialize<MovieInfo>(newJson);
        Assert.NotNull(modern);
        Assert.Equal(new[] { "神木麗" }, modern.Actors);
        Assert.NotNull(modern.ActorRefs);
        Assert.Single(modern.ActorRefs);
        Assert.Equal("JavDBActor", modern.ActorRefs[0].Provider);
        Assert.Equal("65v5Q", modern.ActorRefs[0].Id);
        Assert.Equal("神木麗", modern.ActorRefs[0].Name);

        const string legacyJson = """
            {
              "provider": "JavDB",
              "id": "abc12",
              "number": "STARS-778",
              "title": "Sample",
              "actors": ["神木麗"]
            }
            """;

        var legacy = JsonSerializer.Deserialize<MovieInfo>(legacyJson);
        Assert.NotNull(legacy);
        Assert.Equal(new[] { "神木麗" }, legacy.Actors);
        Assert.Null(legacy.ActorRefs);
    }

    [Theory]
    [InlineData("2022-04", "2022年4月")]
    [InlineData("2022/04", "2022年4月")]
    [InlineData("2022.4", "2022年4月")]
    [InlineData("2022年4月", "2022年4月")]
    public void ActorInfo_YearMonthDebutDoesNotFabricateExactDate(string rawDebut, string expectedDisplay)
    {
        var json = $$"""
            {
              "provider": "JavDBActor",
              "id": "65v5Q",
              "name": "神木麗",
              "birthday": "1999-12-20T00:00:00Z",
              "debut_date": "{{rawDebut}}"
            }
            """;

        var actor = JsonSerializer.Deserialize<ActorInfo>(json);
        Assert.NotNull(actor);
        Assert.Equal(new DateTime(1999, 12, 20, 0, 0, 0, DateTimeKind.Utc), actor.Birthday.GetValidDateTime());
        Assert.Null(actor.DebutDate.GetValidDateTime());
        Assert.Equal(expectedDisplay, actor.GetDebutYearMonthDisplay());

        var overview = ActorOverviewFormatter.Format(actor);
        Assert.Contains($"デビュー: {expectedDisplay}", overview);
        Assert.DoesNotContain("2022年4月1日", overview);
    }

    [Fact]
    public void ActorInfo_YearMonthBirthdayDoesNotFabricateExactDate()
    {
        const string json = """
            {
              "provider": "JavDBActor",
              "id": "65v5Q",
              "name": "神木麗",
              "birthday": "1999-12",
              "debut_date": "0001-01-01T00:00:00Z",
              "debut_month": "2022-04"
            }
            """;

        var actor = JsonSerializer.Deserialize<ActorInfo>(json);
        Assert.NotNull(actor);
        Assert.Null(actor.Birthday.GetValidDateTime());
        Assert.Null(actor.Birthday.GetValidYear());
        Assert.Null(actor.DebutDate.GetValidDateTime());

        var overview = ActorOverviewFormatter.Format(actor);
        Assert.Contains("生年月日: 1999年12月", overview);
        Assert.Contains("デビュー: 2022年4月", overview);
        Assert.DoesNotContain("1999年12月1日", overview);
        Assert.DoesNotContain("2022年4月1日", overview);
    }

    [Fact]
    public void ActorInfo_NullEmptyAndYearOnlyDatesDoNotThrowOrFabricateExactDates()
    {
        const string json = """
            {
              "provider": "JavDBActor",
              "id": "65v5Q",
              "name": "神木麗",
              "birthday": null,
              "debut_date": "2022"
            }
            """;

        var actor = JsonSerializer.Deserialize<ActorInfo>(json);
        Assert.NotNull(actor);
        Assert.Null(actor.Birthday.GetValidDateTime());
        Assert.Null(actor.DebutDate.GetValidDateTime());
        Assert.Equal(string.Empty, ActorOverviewFormatter.Format(actor));
    }

    [Fact]
    public void ActorOverviewFormatter_ProducesSafePlainTextWithoutHtmlTags()
    {
        var actor = new ActorInfo
        {
            Name = "神木麗",
            Aliases = new[] { "神木麗", "Rei Kamiki", "<b>Alias</b>" },
            Height = 169,
            BloodType = "O",
            Measurements = "B95-W60-H85",
            CupSize = "G",
            Summary = "2022年4月<b>SODクリエイト</b>専属デビュー。<br/>趣味: 音楽 &amp; 映画。<script>alert(1)</script>&lt;img src=x onerror=alert(1)&gt;<p>公式サイト確認済み。</p>"
        };

        var overview = ActorOverviewFormatter.Format(actor);

        Assert.DoesNotContain("<", overview);
        Assert.DoesNotContain(">", overview);
        Assert.DoesNotContain("<br>", overview, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert(1)", overview, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("別名: Rei Kamiki, Alias", overview);
        Assert.Contains("身長: 169cm", overview);
        Assert.Contains("血液型: O型", overview);
        Assert.Contains("2022年4月SODクリエイト専属デビュー。", overview);
        Assert.Contains("趣味: 音楽 & 映画。", overview);
        Assert.Contains("公式サイト確認済み。", overview);
    }

    [Fact]
    public void ActorImageUrls_UseIndependentRatioDefaultZeroWhilePreservingMovieRatio()
    {
        var config = CreateConfig(primaryImageRatio: -1, actorPrimaryImageRatio: 0);
        Assert.Equal(0, new PluginConfiguration().ActorPrimaryImageRatio);
        Assert.Equal(-1, new PluginConfiguration().PrimaryImageRatio);

        using (ApiClient.OverrideForTests(config))
        {
            var movieUrl = ApiClient.GetPrimaryImageApiUrl("JavDB", "DE6Xa");
            var actorUrl = ApiClient.GetActorPrimaryImageApiUrl("JavDBActor", "65v5Q", "https://img.example/1.jpg");

            var movieQuery = HttpUtility.ParseQueryString(new Uri(movieUrl).Query);
            var actorQuery = HttpUtility.ParseQueryString(new Uri(actorUrl).Query);

            Assert.Equal("-1", movieQuery["ratio"]);
            Assert.Equal("0", actorQuery["ratio"]);
            Assert.Equal("0.5", actorQuery["pos"]);
            Assert.Equal("False", actorQuery["auto"]);
            Assert.Equal("https://img.example/1.jpg", actorQuery["url"]);
        }

        var customActorConfig = CreateConfig(primaryImageRatio: 0.7, actorPrimaryImageRatio: 0.6667);
        using (ApiClient.OverrideForTests(customActorConfig))
        {
            var movieUrl = ApiClient.GetPrimaryImageApiUrl("JavDB", "DE6Xa");
            var actorUrl = ApiClient.GetActorPrimaryImageApiUrl("JavDBActor", "65v5Q", "https://img.example/1.jpg");

            var movieQuery = HttpUtility.ParseQueryString(new Uri(movieUrl).Query);
            var actorQuery = HttpUtility.ParseQueryString(new Uri(actorUrl).Query);

            Assert.Equal("0.7", movieQuery["ratio"]);
            Assert.Equal("0.6667", actorQuery["ratio"]);
            Assert.Equal("True", actorQuery["auto"]);
        }
    }

    [Fact]
    public void VersionedAutomaticPortraitCanFailOverWhilePickerRequestsExactImage()
    {
        using var scope = ApiClient.OverrideForTests(CreateConfig(primaryImageRatio: -1, actorPrimaryImageRatio: 0));
        var primary = new ActorImage { Source = "SOD", Url = "https://sod.example/primary.jpg", Version = "hash-1" };
        var actor = new ActorInfo
        {
            Provider = "JavDBActor",
            Id = "65v5Q",
            Images = new[] { primary.Url, "https://img.example/second.jpg" },
            ImageSources = new[] { primary }
        };

        var automatic = new Uri(ActorImageSelection.BuildAutomaticUrl(actor, actor.Provider, actor.Id));
        var query = HttpUtility.ParseQueryString(automatic.Query);
        Assert.EndsWith("/JavDBActor/65v5Q", automatic.AbsolutePath);
        Assert.True(string.IsNullOrEmpty(query["url"]));
        Assert.Equal("hash-1", query["v"]);
        Assert.Equal("0", query["ratio"]);
        var chosen = new Uri(ActorImageSelection.BuildCandidates(actor)[0].Url);
        Assert.Equal(primary.Url, HttpUtility.ParseQueryString(chosen.Query)["url"]);

        actor.ImageSources = null;
        Assert.Equal(ActorImageSelection.BuildCandidates(actor)[0].Url,
            ActorImageSelection.BuildAutomaticUrl(actor, actor.Provider, actor.Id));
    }

    [Fact]
    public void ActorImageSelection_PreservesAllVerifiedImagesAndVersionedCacheKeys()
    {
        var config = CreateConfig(primaryImageRatio: -1, actorPrimaryImageRatio: 0);
        using (ApiClient.OverrideForTests(config))
        {
            var actorV1 = new ActorInfo
            {
                Provider = "JavDBActor",
                Id = "65v5Q",
                Name = "神木麗",
                Images = new[]
                {
                    "https://sod.example/kamiki.jpg?v=1",
                    "https://bitfan.example/kamiki.jpg",
                    "https://funstar.example/kamiki.jpg",
                    "https://fanza.example/kamiki.jpg",
                    "https://gfriends.example/kamiki.jpg",
                    "https://javdb.example/kamiki.jpg"
                },
                ImageSources = new[]
                {
                    new ActorImage { Source = "SOD", Url = "https://sod.example/kamiki.jpg?v=1", Width = 1200, Height = 1600 },
                    new ActorImage { Source = "Bitfan", Url = "https://bitfan.example/kamiki.jpg", Width = 1000, Height = 1400, Version = "hash-v1" },
                    new ActorImage { Source = "Funstar", Url = "https://funstar.example/kamiki.jpg", Width = 900, Height = 1200 },
                    new ActorImage { Source = "FANZA", Url = "https://fanza.example/kamiki.jpg", Width = 600, Height = 800 },
                    new ActorImage { Source = "Gfriends", Url = "https://gfriends.example/kamiki.jpg", Width = 800, Height = 800 },
                    new ActorImage { Source = "JavDBActor", Url = "https://javdb.example/kamiki.jpg", Width = 400, Height = 400 }
                }
            };

            var candidatesV1 = ActorImageSelection.BuildCandidates(actorV1);
            Assert.Equal(6, candidatesV1.Count);
            Assert.Equal(1200, candidatesV1[0].Width);
            Assert.Equal(1600, candidatesV1[0].Height);
            Assert.Equal("hash-v1", HttpUtility.ParseQueryString(new Uri(candidatesV1[1].Url).Query)["v"]);

            // Updated same-image versions must produce distinct cache keys.
            var actorV2 = new ActorInfo
            {
                Provider = "JavDBActor",
                Id = "65v5Q",
                Name = "神木麗",
                Images = new[]
                {
                    "https://sod.example/kamiki.jpg?v=2",
                    "https://bitfan.example/kamiki.jpg"
                },
                ImageSources = new[]
                {
                    new ActorImage { Source = "SOD", Url = "https://sod.example/kamiki.jpg?v=2", Width = 1200, Height = 1600 },
                    new ActorImage { Source = "Bitfan", Url = "https://bitfan.example/kamiki.jpg", Width = 1000, Height = 1400, Version = "hash-v2" }
                }
            };

            var candidatesV2 = ActorImageSelection.BuildCandidates(actorV2);
            Assert.Equal(2, candidatesV2.Count);
            Assert.NotEqual(candidatesV1[0].Url, candidatesV2[0].Url);
            Assert.NotEqual(candidatesV1[1].Url, candidatesV2[1].Url);
            Assert.Equal("https://sod.example/kamiki.jpg?v=2", HttpUtility.ParseQueryString(new Uri(candidatesV2[0].Url).Query)["url"]);
            Assert.Equal("hash-v2", HttpUtility.ParseQueryString(new Uri(candidatesV2[1].Url).Query)["v"]);
        }
    }

    [Fact]
    public void ActorImageSelection_PreservesPrebuiltProxyUrlWithVersionParameter()
    {
        var config = CreateConfig(actorPrimaryImageRatio: 0);
        using (ApiClient.OverrideForTests(config))
        {
            var actor = new ActorInfo
            {
                Provider = "JavDBActor",
                Id = "65v5Q",
                Images = new[]
                {
                    "/v1/images/primary/JavDBActor/65v5Q?url=https%3A%2F%2Fsod.example%2Fkamiki.jpg&v=rev2"
                }
            };

            var candidates = ActorImageSelection.BuildCandidates(actor);
            Assert.Single(candidates);

            var uri = new Uri(candidates[0].Url);
            Assert.Equal("/v1/images/primary/JavDBActor/65v5Q", uri.AbsolutePath);
            var query = HttpUtility.ParseQueryString(uri.Query);
            Assert.Equal("https://sod.example/kamiki.jpg", query["url"]);
            Assert.Equal("rev2", query["v"]);
            Assert.Equal("0", query["ratio"]);
            Assert.Equal("False", query["auto"]);
        }
    }

    [Fact]
    public void ConfigPageHtml_IncludesActorPrimaryImageRatioSetting()
    {
        var configPagePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "Jellyfin.Plugin.MetaTube", "Configuration", "configPage.html"));

        Assert.True(File.Exists(configPagePath), $"Expected configPage.html at {configPagePath}");
        var html = File.ReadAllText(configPagePath);
        Assert.Contains("txtPrimaryImageRatio", html, StringComparison.Ordinal);
        Assert.Contains("txtActorPrimaryImageRatio", html, StringComparison.Ordinal);
        Assert.Contains("config.ActorPrimaryImageRatio", html, StringComparison.Ordinal);
    }
}
