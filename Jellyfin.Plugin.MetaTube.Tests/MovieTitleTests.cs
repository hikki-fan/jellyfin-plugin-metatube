using Jellyfin.Plugin.MetaTube.Helpers;
using Xunit;

namespace Jellyfin.Plugin.MetaTube.Tests;

public sealed class MovieTitleTests
{
    private const string ProviderId = "JavDB:abc";
    private const string OriginalTitle = "Source title";

    [Theory]
    [InlineData("N1003-C", "n1003", "N1003")]
    [InlineData("jufd-285-uc", "JUFD-285", "JUFD-285")]
    [InlineData("FC2-PPV-1234567-C", "FC2-1234567", "FC2-1234567")]
    [InlineData("fc2-ppv-01234", "fc2-01234", "FC2-01234")]
    [InlineData("Blacked.15.09.28-C", "Blacked.2015.09.28", "Blacked.15.09.28")]
    [InlineData("Slayed.2026.11.24", "slayed.26.11.24", "Slayed.2026.11.24")]
    [InlineData("Slayed.26.11.24.mp4", "Slayed.2026.11.24", null)]
    public void MatchNumber_PreservesTheLibraryIdentifier(string name, string number, string expected)
    {
        Assert.Equal(expected, MovieTitle.MatchNumber(name, number));
    }

    [Theory]
    [InlineData("/movies/Blacked.15.09.28-C/Blacked.15.09.28-C.mp4.strm", "Blacked.15.09.28")]
    [InlineData("/movies/Blacked.15.09.28/Blacked.15.09.28-CD2.mkv.strm", "Blacked.15.09.28")]
    [InlineData("/movies/Blacked.15.09.28/Blacked.15.09.29.mp4.strm", "Blacked.2015.09.28")]
    [InlineData("/movies/Blacked.15.09.28/Other.15.09.28.mp4.strm", "Blacked.2015.09.28")]
    [InlineData("/movies/Blacked.15.09.28/Blacked.15.09.28-CH1.mp4.strm", "Blacked.2015.09.28")]
    [InlineData(null, "Blacked.2015.09.28")]
    public void DisplayNumber_FullRefreshUsesOnlyMatchingWesternPaths(string path, string expected)
    {
        Assert.Equal(expected, MovieTitle.DisplayNumber("Blacked.2015.09.28 Title", path, "Blacked.2015.09.28"));
    }

    [Theory]
    [InlineData("JUFD-285-U", "JUFD-285", "JUFD-285-U.mp4.strm")]
    [InlineData("N1003-C", "N1003", "N1003-C.mp4.strm")]
    [InlineData("HEYZO-1395-UC", "HEYZO-1395", "HEYZO-1395-UC-1.mp4.strm")]
    [InlineData("FC2-PPV-123456", "FC2-PPV-123456", "FC2-PPV-123456.mkv")]
    [InlineData("FC2-PPV-1234567-C", "FC2-1234567", "FC2-PPV-1234567-C.mp4.strm")]
    [InlineData("FC2-PPV-12345678", "FC2-12345678", "FC2-PPV-12345678-2.mkv.strm")]
    [InlineData("032914-571", "032914-571", "032914-571-2.mp4.strm")]
    [InlineData("080114_01", "080114_01", "080114_01-1.wmv.strm")]
    [InlineData("Slayed.26.11.24", "Slayed.2026.11.24", "Slayed.26.11.24.mp4.strm")]
    [InlineData("blacked.15.09.28", "Blacked.2015.09.28", "blacked.15.09.28.mp4.strm")]
    public void CanReplace_MatchesOnlyTheSameMovie(string name, string number, string fileName)
    {
        var title = new MovieTitle(number, ProviderId, OriginalTitle, $"{number} Translated title");
        Assert.True(title.CanReplace(name, $"/library/{name}/{fileName}", ProviderId, OriginalTitle));
        Assert.False(title.CanReplace(title.Name, $"/library/{name}/{fileName}", ProviderId, OriginalTitle));
    }

    [Theory]
    [InlineData("JUFD-285-U", "JUFD-286")]
    [InlineData("JUFD-285-CH1", "JUFD-285")]
    [InlineData("JUFD-285 手改", "JUFD-285")]
    [InlineData("FC2-PPV-1234567", "FC2-1234568")]
    [InlineData("FC2-PPV-0123456", "FC2-123456")]
    [InlineData("FC2-PPV-1234", "FC2-1234")]
    [InlineData("ABC-PPV-1234567", "ABC-1234567")]
    [InlineData("032914-571", "032914_571")]
    [InlineData("Slayed.26.11.24", "Slayed.2026.11.25")]
    [InlineData("Slayed.26.11.24", "Other.2026.11.24")]
    [InlineData("Movie title 2026", "Movie title 2026")]
    [InlineData("2026", "2026")]
    public void CanReplace_RejectsDifferentNumbersAndNonIdentifiers(string name, string number)
    {
        var title = new MovieTitle(number, ProviderId, OriginalTitle, $"{number} Translated title");
        Assert.False(title.CanReplace(name, $"/library/{name}/{name}.mp4.strm", ProviderId, OriginalTitle));
    }

    [Theory]
    [InlineData("/library/other/other.mp4.strm", ProviderId, OriginalTitle)]
    [InlineData("/library/JUFD-285/JUFD-286.mp4.strm", ProviderId, OriginalTitle)]
    [InlineData("/library/JUFD-285/JUFD-285-CH1.mp4.strm", ProviderId, OriginalTitle)]
    [InlineData("/library/JUFD-285.mp4.strm", "JavDB:def", OriginalTitle)]
    [InlineData("/library/JUFD-285.mp4.strm", ProviderId, "Local title")]
    [InlineData("/library/JUFD-285.mp4.strm", null, OriginalTitle)]
    [InlineData("/library/JUFD-285.mp4.strm", ProviderId, null)]
    public void CanReplace_RequiresMatchingPathAndSource(string path, string providerId, string originalTitle)
    {
        var title = new MovieTitle("JUFD-285", ProviderId, OriginalTitle, "JUFD-285 Translated title");
        Assert.False(title.CanReplace("JUFD-285", path, providerId, originalTitle));
    }
}
