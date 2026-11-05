using Jellyfin.Plugin.MetaTube.Metadata;
using Jellyfin.Plugin.MetaTube.Providers;
using Xunit;

namespace Jellyfin.Plugin.MetaTube.Tests;

public class ActorIdentitySelectionTests
{
    [Fact]
    public void DoesNotInferJavDbIdentityFromAUniqueNameSearch()
    {
        var actor = new ActorSearchResult { Provider = "JavDBActor", Id = "ARE0", Name = "西宮このみ" };
        Assert.Null(ActorIdentitySelection.UniqueNameFallback(actor.Name, new[] { actor }));
    }

    [Fact]
    public void RejectsAmbiguousIdsAndNames()
    {
        var first = new ActorSearchResult { Provider = "Gfriends", Id = "A", Name = "Actor" };
        var second = new ActorSearchResult { Provider = "Gfriends", Id = "B", Name = "Actor" };
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, second }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Another Actor", new[] { first }));
        Assert.Same(first, ActorIdentitySelection.UniqueNameFallback(" Actor ", new[] { first, first }));
    }

    [Fact]
    public void WrongUniqueJavDbHitCannotOverrideTheAvatarFallback()
    {
        var wrong = new ActorSearchResult { Provider = "JavDBActor", Id = "bYka", Name = "早坂愛梨" };
        var avatar = new ActorSearchResult { Provider = "Gfriends", Id = "avatar", Name = wrong.Name };
        Assert.Same(avatar, ActorIdentitySelection.UniqueNameFallback(wrong.Name, new[] { wrong, avatar }));
    }

    [Fact]
    public void NeitherCensoredNorUncensoredJavDbIdIsSelectedByName()
    {
        var censored = new ActorSearchResult { Provider = "JavDBActor", Id = "R2Vg", Name = "波多野結衣" };
        var uncensored = new ActorSearchResult { Provider = "JavDBActor", Id = "mdRn", Name = censored.Name };
        Assert.Null(ActorIdentitySelection.UniqueNameFallback(censored.Name, new[] { censored, uncensored }));
    }

    [Fact]
    public void FallbackPreferenceDoesNotDependOnSearchOrder()
    {
        var other = new ActorSearchResult { Provider = "Other", Id = "A", Name = "Actor" };
        var avatar = new ActorSearchResult { Provider = "Gfriends", Id = "B", Name = "Actor" };
        Assert.Same(avatar, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { other, avatar }));
        Assert.Same(avatar, ActorIdentitySelection.UniqueNameFallback("Actor", new[] { avatar, other }));
    }

    [Fact]
    public void MissingAndAmbiguousFallbackIdentitiesRemainUnresolved()
    {
        var first = new ActorSearchResult { Provider = "Other", Id = "same", Name = "Actor" };
        var second = new ActorSearchResult { Provider = "Another", Id = "same", Name = "Actor" };
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { first, second }));
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { new ActorSearchResult { Provider = "Gfriends", Id = "", Name = "Actor" } }));
    }

    [Theory]
    [InlineData("JavDBActor")]
    [InlineData("javdbactor")]
    [InlineData("JAVDBACTOR")]
    public void JavDbNamespaceIsNeverANameOnlyFallback(string provider)
    {
        Assert.Null(ActorIdentitySelection.UniqueNameFallback("Actor", new[] { new ActorSearchResult { Provider = provider, Id = "one", Name = "Actor" } }));
    }
}
