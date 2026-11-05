using Jellyfin.Plugin.MetaTube.Metadata;
using Jellyfin.Plugin.MetaTube.Providers;
using Xunit;

namespace Jellyfin.Plugin.MetaTube.Tests;

public class ActorIdentitySelectionTests
{
    [Fact]
    public void SelectsExactJavDbIdentityWithoutAnAvatar()
    {
        var actor = new ActorSearchResult { Provider = "JavDBActor", Id = "ARE0", Name = "西宮このみ" };
        var results = new[] { new ActorSearchResult { Provider = "Gfriends", Id = "other", Name = actor.Name }, actor };
        Assert.Same(actor, ActorIdentitySelection.UniqueJavDb(actor.Name, results));
    }

    [Fact]
    public void RejectsAmbiguousIdsAndNames()
    {
        var first = new ActorSearchResult { Provider = "JavDBActor", Id = "A", Name = "Actor" };
        var second = new ActorSearchResult { Provider = "JavDBActor", Id = "B", Name = "Actor" };
        Assert.Null(ActorIdentitySelection.UniqueJavDb("Actor", new[] { first, second }));
        Assert.Null(ActorIdentitySelection.UniqueJavDb("Another Actor", new[] { first }));
        Assert.Same(first, ActorIdentitySelection.UniqueJavDb(" Actor ", new[] { first, first }));
    }
}
