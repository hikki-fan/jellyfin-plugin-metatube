using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.MetaTube.Metadata;

public class ActorImage
{
    [JsonPropertyName("source")]
    public string Source { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; }

    [JsonPropertyName("width")]
    public int Width { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("version")]
    public string Version { get; set; }

    [JsonPropertyName("hash")]
    public string Hash { get; set; }

    [JsonPropertyName("etag")]
    public string ETag { get; set; }

    internal string GetCacheVersion()
    {
        if (!string.IsNullOrWhiteSpace(Version))
            return Version.Trim();
        if (!string.IsNullOrWhiteSpace(Hash))
            return Hash.Trim();
        if (!string.IsNullOrWhiteSpace(ETag))
            return ETag.Trim();
        return null;
    }
}
