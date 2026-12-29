using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.MetaTube.Helpers;

namespace Jellyfin.Plugin.MetaTube.Metadata;

public class ActorInfo : ActorSearchResult
{
    private DateTime _birthday;
    private string _birthdayYearMonth;
    private DateTime _debutDate;
    private string _debutYearMonth;

    [JsonPropertyName("aliases")]
    public string[] Aliases { get; set; }

    [JsonIgnore]
    public DateTime Birthday
    {
        get => _birthday;
        set
        {
            _birthday = value;
            if (value.Year > 1)
                _birthdayYearMonth = null;
        }
    }

    [JsonInclude]
    [JsonPropertyName("birthday")]
    internal JsonElement? RawBirthday
    {
        get => SerializeDate(_birthday, _birthdayYearMonth);
        set => ApplyDate(value, out _birthday, out _birthdayYearMonth);
    }

    [JsonPropertyName("birthday_month")]
    public string BirthdayMonth { get; set; }

    [JsonPropertyName("blood_type")]
    public string BloodType { get; set; }

    [JsonPropertyName("cup_size")]
    public string CupSize { get; set; }

    [JsonIgnore]
    public DateTime DebutDate
    {
        get => _debutDate;
        set
        {
            _debutDate = value;
            if (value.Year > 1)
                _debutYearMonth = null;
        }
    }

    [JsonInclude]
    [JsonPropertyName("debut_date")]
    internal JsonElement? RawDebutDate
    {
        get => SerializeDate(_debutDate, _debutYearMonth);
        set => ApplyDate(value, out _debutDate, out _debutYearMonth);
    }

    [JsonPropertyName("debut_month")]
    public string DebutMonth { get; set; }

    [JsonPropertyName("height")]
    public int Height { get; set; }

    [JsonPropertyName("hobby")]
    public string Hobby { get; set; }

    [JsonPropertyName("image_sources")]
    public ActorImage[] ImageSources { get; set; }

    [JsonPropertyName("skill")]
    public string Skill { get; set; }

    [JsonPropertyName("measurements")]
    public string Measurements { get; set; }

    [JsonPropertyName("nationality")]
    public string Nationality { get; set; }

    [JsonPropertyName("summary")]
    public string Summary { get; set; }

    internal string GetBirthdayYearMonthDisplay()
    {
        if (_birthday.Year > 1)
            return null;

        return !string.IsNullOrWhiteSpace(_birthdayYearMonth)
            ? _birthdayYearMonth
            : ActorDateParser.ParseYearMonthDisplay(BirthdayMonth);
    }

    internal string GetDebutYearMonthDisplay()
    {
        if (_debutDate.Year > 1)
            return null;

        return !string.IsNullOrWhiteSpace(_debutYearMonth)
            ? _debutYearMonth
            : ActorDateParser.ParseYearMonthDisplay(DebutMonth);
    }

    private static void ApplyDate(JsonElement? element, out DateTime exactDate, out string yearMonth)
    {
        exactDate = default;
        yearMonth = null;

        if (!element.HasValue || element.Value.ValueKind != JsonValueKind.String)
            return;

        var parsed = ActorDateParser.Parse(element.Value.GetString());
        exactDate = parsed.ExactDate;
        yearMonth = parsed.YearMonthDisplay;
    }

    private static JsonElement? SerializeDate(DateTime exactDate, string yearMonth)
    {
        if (exactDate.Year > 1)
            return JsonSerializer.SerializeToElement(exactDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        if (!string.IsNullOrWhiteSpace(yearMonth))
            return JsonSerializer.SerializeToElement(yearMonth);

        return JsonSerializer.SerializeToElement("0001-01-01T00:00:00Z");
    }
}
