#if __EMBY__
using System.Reflection;
using Jellyfin.Plugin.MetaTube.Providers;
using Xunit;

namespace Jellyfin.Plugin.MetaTube.Tests;

public sealed class MovieProviderJavNumberRestoreTests
{
    [Theory]
    [InlineData("GANA", null, false, "")]
    [InlineData("GANA", 1928, true, "GANA-1928")]
    [InlineData("GANA", 1799, false, "")]
    [InlineData("GANA", 2100, false, "")]
    [InlineData("N0917", null, false, "")]
    [InlineData("K1169", null, false, "")]
    [InlineData(null, 1928, false, "")]
    [InlineData("", 1928, false, "")]
    [InlineData("ordinary movie title", 1928, false, "")]
    [InlineData("GANA-1928", 1928, false, "")]
    public void TryRestoreJavNumber_HandlesNullableAndBoundedYear(
        string name, int? year, bool expectedResult, string expectedName)
    {
        var method = typeof(MovieProvider).GetMethod(
            "TryRestoreJavNumber",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(method);

        object[] arguments = { name, year, null };
        var result = (bool)method!.Invoke(null, arguments)!;

        Assert.Equal(expectedResult, result);
        Assert.Equal(expectedName, arguments[2]);
    }
}
#endif
