using Jellyfin.Plugin.MetaTube.Metadata;
using Jellyfin.Plugin.MetaTube.Providers;
using Xunit;

namespace Jellyfin.Plugin.MetaTube.Tests;

public class ActorIdentitySelectionTests
{
    private static ActorSearchResult Actor(string provider, string id, string name = "Actor") =>
        new() { Provider = provider, Id = id, Name = name };

    [Fact]
    public void UniqueJavDbCandidateIsSelectedByExactName()
    {
        var actor = Actor("JavDBActor", "ARE0", "西宮このみ");
        Assert.Same(actor, ActorIdentitySelection.UniqueNameFallback(actor.Name, new[] { actor }));
    }

    [Fact]
    public void JavDbOutranksGfriendsAndOtherRegardlessOfOrder()
    {
        var javDb = Actor("JavDBActor", "bYka", "早坂愛梨");
        var avatar = Actor("Gfriends", "avatar", "早坂愛梨");
        var other = Actor("Other", "other", "早坂愛梨");

        Assert.Same(javDb, ActorIdentitySelection.UniqueNameFallback(javDb.Name, new[] { javDb, avatar, other }));
        Assert.Same(javDb, ActorIdentitySelection.UniqueNameFallback(javDb.Name, new[] { other, avatar, javDb }));
        Assert.Same(javDb, ActorIdentitySelection.UniqueNameFallback(javDb.Name, new[] { avatar, javDb }));
        Assert.Same(javDb, ActorIdentitySelection.UniqueNameFallback(javDb.Name, new[] { javDb, other }));
    }

    [Fact]
    public void MultipleDistinctJavDbIdsAreAmbiguousAndDoNotDegradeToLowerTiers()
    {
        var censored = Actor("JavDBActor", "R2Vg", "波多野結衣");
        var uncensored = Actor("JavDBActor", "mdRn", "波多野結衣");
        var avatar = Actor("Gfriends", "avatar", censored.Name);
        var other = Actor("Other", "other", censored.Name);

        Assert.Null(ActorIdentitySelection.UniqueNameFallback(censored.Name, new[] { censored, uncensored }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback(uncensored.Name, new[] { uncensored, censored }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback(censored.Name, new[] { censored, uncensored, avatar, other }));
    }

    [Fact]
    public void JavDbIdsThatDifferOnlyByCaseStayDistinct()
    {
        var lower = Actor("JavDBActor", "aaa0", "Actor");
        var upper = Actor("JavDBActor", "AAA0", "Actor");
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { lower, upper }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { upper, lower }));
    }

    [Fact]
    public void RepeatedSameIdentityCollapses()
    {
        var first = Actor("JavDBActor", "ARE0", "Actor");
        var duplicate = Actor("JavDBActor", "ARE0", " Actor ");
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, duplicate, first }));
    }

    [Theory]
    [InlineData("JavDBActor")]
    [InlineData("javdbactor")]
    [InlineData("JAVDBACTOR")]
    public void JavDbNamespaceIdentityIsDeduplicatedCaseInsensitively(string provider)
    {
        var canonical = Actor("JavDBActor", "ARE0", "Actor");
        var variant = Actor(provider, "ARE0", "Actor");
        var avatar = Actor("Gfriends", "avatar", "Actor");
        // Same identity: no canonical object is required, the first entry represents it.
        Assert.Same(canonical, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { avatar, canonical, variant }));
        Assert.Same(variant, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { variant, canonical }));
    }

    [Theory]
    [InlineData("Gfriends")]
    [InlineData("GFRIENDS")]
    public void FallbackProviderNamespaceIsDeduplicatedCaseInsensitively(string provider)
    {
        var first = Actor("Gfriends", "avatar", "Actor");
        var duplicate = Actor(provider, "avatar", "Actor");
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, duplicate }));
    }

    [Fact]
    public void GfriendsIsPreferredOverOtherWhenNoJavDbCandidateExists()
    {
        var other = Actor("Other", "A");
        var avatar = Actor("Gfriends", "B");
        Assert.Same(avatar, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { other, avatar }));
        Assert.Same(avatar, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { avatar, other }));
    }

    [Fact]
    public void AmbiguousGfriendsIsNotMaskedByOtherProviders()
    {
        var first = Actor("Gfriends", "A");
        var second = Actor("Gfriends", "B");
        var other = Actor("Other", "C");
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, second, other }));
    }

    [Fact]
    public void RejectsAmbiguousIdsAndNames()
    {
        var first = Actor("Gfriends", "A");
        var second = Actor("Gfriends", "B");
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, second }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Another Actor", new[] { first }));
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback(" Actor ", new[] { first, first }));
    }

    [Fact]
    public void NamesRequireExactNormalizedMatch()
    {
        var actor = Actor("JavDBActor", "ARE0", "西宮このみ");
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("西宮このみ子", new[] { actor }));
        Assert.Same(actor, ActorIdentitySelection.UniqueNameFallback(" 西宮このみ ", new[] { actor }));
    }

    [Theory]
    [InlineData("other")]
    [InlineData("other actor")]
    public void FuzzyNamesAreNotMatched(string query)
    {
        var actor = Actor("JavDBActor", "ARE0", "Actor");
        Assert.Null(ActorIdentitySelection.UniqueNameFallback(query, new[] { actor }));
    }

    [Fact]
    public void NamesAreNormalizedBeforeComparison()
    {
        var unicode = Actor("JavDBActor", "ARE0", "\u00c9lise");
        var ascii = Actor("Gfriends", "avatar", "Elise");
        // Existing normalization must keep working for Unicode names: the NFC name is
        // never fuzzy-matched against its ASCII form, so only the exact candidate wins.
        Assert.Same(unicode, ActorIdentitySelection.UniqueNameFallback("\u00c9lise", new[] { unicode, ascii }));
        Assert.Same(ascii, ActorIdentitySelection.UniqueNameFallback("Elise", new[] { unicode, ascii }));
    }

    [Fact]
    public void CombiningMarkNamesCollapseToTheSameIdentity()
    {
        // U+00C9 versus U+0045 + U+0301: NFKC maps both to the same composed form,
        // so the two candidates are one identity and collapse regardless of order.
        const string composed = "\u00C9lise";
        const string decomposed = "E\u0301lise";
        var first = Actor("JavDBActor", "ARE0", composed);
        var second = Actor("JavDBActor", "ARE0", decomposed);
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback(composed, new[] { first, second }));
        Assert.Same(second, ActorIdentitySelection.UniqueNameFallback(decomposed, new[] { second, first }));
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback(composed, new[] { first }));
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback(decomposed, new[] { first }));
    }

    [Theory]
    [InlineData("GFRIENDS")]
    [InlineData("gFrieNds")]
    public void GfriendsProviderCaseIsInsensitiveButActorIdIsCaseSensitive(string provider)
    {
        var lower = Actor("Gfriends", "actor", "Actor");
        var upper = Actor(provider, "ACTOR", "Actor");

        // Same provider namespace (case-insensitive), different ids (case-sensitive).
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { lower, upper }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { upper, lower }));

        // Same provider namespace and same id: one identity, first entry wins.
        var duplicate = Actor(provider, "actor", "Actor");
        Assert.Same(lower, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { lower, duplicate }));
        Assert.Same(duplicate, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { duplicate, lower }));
    }

    [Fact]
    public void MissingAndAmbiguousFallbackIdentitiesRemainUnresolved()
    {
        var first = Actor("Other", "same");
        var second = Actor("Another", "same");
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, second }));
    }

    [Fact]
    public void InvalidCandidatesAreFilteredOut()
    {
        var valid = Actor("Other", "valid");
        var results = new[]
        {
            null,
            new ActorSearchResult { Provider = "", Id = "x", Name = "Actor" },
            new ActorSearchResult { Provider = " ", Id = "y", Name = "Actor" },
            new ActorSearchResult { Provider = "JavDBActor", Id = "", Name = "Actor" },
            new ActorSearchResult { Provider = "JavDBActor", Id = " ", Name = "Actor" },
            new ActorSearchResult { Provider = "JavDBActor", Id = "Z", Name = "" },
            new ActorSearchResult { Provider = "JavDBActor", Id = "Z", Name = " " },
            valid
        };
        Assert.Same(valid, ActorIdentitySelection.UniqueNameFallback("Actor", results));
    }

    [Fact]
    public void InvalidJavDbCandidatesDoNotBlockValidFallback()
    {
        var invalidJavDb = new ActorSearchResult { Provider = "JavDBActor", Id = "", Name = "Actor" };
        var avatar = Actor("Gfriends", "avatar");
        Assert.Same(avatar, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { invalidJavDb, avatar }));
    }

    [Fact]
    public void EmptyInputsReturnNull()
    {
        Assert.Null(ActorIdentitySelection.UniqueNameFallback(" ", new[] { Actor("JavDBActor", "ARE0") }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", null));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", Array.Empty<ActorSearchResult>()));
    }

    [Fact]
    public void ResolveMovieActorRef_MatchesUniqueCaseSensitiveIdentity()
    {
        var refs = new[]
        {
            new ActorRef { Provider = "JavDBActor", Id = "65v5Q", Name = "神木麗" }
        };

        var resolution = ActorIdentitySelection.ResolveMovieActorRef("神木麗", refs);

        Assert.Equal(ActorRefMatchStatus.Matched, resolution.Status);
        Assert.NotNull(resolution.Match);
        Assert.Equal("JavDBActor", resolution.Match.Provider);
        Assert.Equal("65v5Q", resolution.Match.Id);
        Assert.Equal("神木麗", resolution.Match.Name);
    }

    [Fact]
    public void ResolveMovieActorRef_DetectsCaseSensitiveIdConflict()
    {
        var refs = new[]
        {
            new ActorRef { Provider = "JavDBActor", Id = "65v5Q", Name = "神木麗" },
            new ActorRef { Provider = "JavDBActor", Id = "65v5q", Name = "神木麗" }
        };

        var resolution = ActorIdentitySelection.ResolveMovieActorRef("神木麗", refs);

        Assert.Equal(ActorRefMatchStatus.Conflict, resolution.Status);
        Assert.Null(resolution.Match);
    }

    [Fact]
    public void ResolveMovieActorRef_DetectsCrossProviderConflictForSameName()
    {
        var refs = new[]
        {
            new ActorRef { Provider = "JavDBActor", Id = "65v5Q", Name = "神木麗" },
            new ActorRef { Provider = "AV-LEAGUE", Id = "1001", Name = "神木麗" }
        };

        var resolution = ActorIdentitySelection.ResolveMovieActorRef("神木麗", refs);

        Assert.Equal(ActorRefMatchStatus.Conflict, resolution.Status);
        Assert.Null(resolution.Match);
    }

    [Fact]
    public void ResolveMovieActorRef_CollapsesDuplicateSameIdentityCaseInsensitiveProvider()
    {
        var refs = new[]
        {
            new ActorRef { Provider = "JavDBActor", Id = "65v5Q", Name = "神木麗" },
            new ActorRef { Provider = "javdbactor", Id = "65v5Q", Name = " 神木麗 ", ImageUrl = "https://img.example/1.jpg" }
        };

        var resolution = ActorIdentitySelection.ResolveMovieActorRef("神木麗", refs);

        Assert.Equal(ActorRefMatchStatus.Matched, resolution.Status);
        Assert.Equal("JavDBActor", resolution.Match.Provider);
        Assert.Equal("65v5Q", resolution.Match.Id);
        Assert.Equal("https://img.example/1.jpg", resolution.Match.ImageUrl);
    }

    [Fact]
    public void ResolveMovieActorRef_ReturnsMissingWhenAbsentOrInvalidOrNameDiffers()
    {
        Assert.Equal(ActorRefMatchStatus.Missing, ActorIdentitySelection.ResolveMovieActorRef("神木麗", null).Status);
        Assert.Equal(ActorRefMatchStatus.Missing, ActorIdentitySelection.ResolveMovieActorRef("神木麗", Array.Empty<ActorRef>()).Status);

        var refs = new[]
        {
            new ActorRef { Provider = "JavDBActor", Id = "", Name = "神木麗" },
            new ActorRef { Provider = "JavDBActor", Id = "65v5Q", Name = "神木麗子" }
        };
        Assert.Equal(ActorRefMatchStatus.Missing, ActorIdentitySelection.ResolveMovieActorRef("神木麗", refs).Status);
    }
}
