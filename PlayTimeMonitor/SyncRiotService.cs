using System.Text.Json;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;

namespace PlayTimeMonitor.Functions;

public record RiotMatch(DateTimeOffset StartedAt, long DurationSeconds);

public class SyncRiotService : SyncService
{
    private static readonly HttpClient Http = new();
    private readonly IConfiguration _configuration;

    public SyncRiotService(IConfiguration configuration) : base(configuration)
    {
        _configuration = configuration;
    }

    public async Task<string> GetPuuidAsync()
    {
        string apiKey = GetSetting("RIOT_API_KEY");
        string name = GetSetting("RIOT_ID_NAME");
        string tag = GetSetting("RIOT_ID_TAG").TrimStart('#');
        string region = GetSetting("RIOT_REGION").ToLowerInvariant();

        if (region is not ("europe" or "americas" or "asia" or "sea"))
            throw new InvalidOperationException("Invalid Riot regional routing value.");

        if (string.IsNullOrWhiteSpace(tag))
            throw new InvalidOperationException("Riot ID tag is empty.");

        string url =
            $"https://{region}.api.riotgames.com/riot/account/v1/accounts/by-riot-id/" +
            $"{Uri.EscapeDataString(name)}/{Uri.EscapeDataString(tag)}";

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Riot-Token", apiKey);

        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();

        using var body = await response.Content.ReadAsStreamAsync();
        using var json = await JsonDocument.ParseAsync(body);

        return json.RootElement.GetProperty("puuid").GetString()
            ?? throw new InvalidOperationException("Riot did not return a PUUID.");
    }

    public async Task<List<string>> GetMatchIdsAsync(string puuid)
    {
        string apiKey = GetSetting("RIOT_API_KEY");
        string region = GetSetting("RIOT_REGION").ToLowerInvariant();

        if (region is not ("europe" or "americas" or "asia" or "sea"))
            throw new InvalidOperationException("Invalid Riot regional routing value.");

        var timezone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        DateTime today = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, timezone).Date;
        DateTime startDate = today.AddDays(-30);

        long startTime = new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(startDate, timezone)).ToUnixTimeSeconds();

        long endTime = new DateTimeOffset(
            TimeZoneInfo.ConvertTimeToUtc(today, timezone)).ToUnixTimeSeconds();

        var matchIds = new List<string>();
        const int pageSize = 100;
        int start = 0;

        while (true)
        {
            string url =
                $"https://{region}.api.riotgames.com/lol/match/v5/matches/by-puuid/" +
                $"{Uri.EscapeDataString(puuid)}/ids" +
                $"?startTime={startTime}&endTime={endTime}&start={start}&count={pageSize}";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Add("X-Riot-Token", apiKey);

            using var response = await Http.SendAsync(request);
            response.EnsureSuccessStatusCode();

            var page = await response.Content.ReadFromJsonAsync<List<string>>()
                ?? throw new InvalidOperationException("Riot returned an empty response.");

            matchIds.AddRange(page);

            if (page.Count < pageSize)
                break;

            start += page.Count;
        }

        return matchIds;
    }

    public async Task<RiotMatch> GetMatchAsync(string matchId)
    {
        string apiKey = GetSetting("RIOT_API_KEY");
        string region = GetSetting("RIOT_REGION").ToLowerInvariant();

        if (region is not ("europe" or "americas" or "asia" or "sea"))
            throw new InvalidOperationException("Invalid Riot regional routing value.");

        string url = $"https://{region}.api.riotgames.com/lol/match/v5/matches/" +
                    Uri.EscapeDataString(matchId);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("X-Riot-Token", apiKey);

        using var response = await Http.SendAsync(request);
        response.EnsureSuccessStatusCode();

        using var body = await response.Content.ReadAsStreamAsync();
        using var json = await JsonDocument.ParseAsync(body);

        var info = json.RootElement.GetProperty("info");
        long startMilliseconds = info.GetProperty("gameStartTimestamp").GetInt64();
        long durationSeconds = info.GetProperty("gameDuration").GetInt64();

        return new RiotMatch(
            DateTimeOffset.FromUnixTimeMilliseconds(startMilliseconds),
            durationSeconds);
    }

    public async Task<SortedDictionary<DateOnly, int>> GetDailyMinutesAsync(
    List<string> matchIds)
    {
        var timezone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw");
        var secondsByDay = new Dictionary<DateOnly, long>();

        foreach (string matchId in matchIds.Distinct())
        {
            RiotMatch match = await GetMatchAsync(matchId);

            if (match.DurationSeconds < 0)
                throw new InvalidOperationException("Match duration is negative.");

            DateTimeOffset localStart = TimeZoneInfo.ConvertTime(match.StartedAt, timezone);
            DateOnly date = DateOnly.FromDateTime(localStart.DateTime);

            secondsByDay.TryGetValue(date, out long seconds);
            secondsByDay[date] = checked(seconds + match.DurationSeconds);
        }

        var minutesByDay = new SortedDictionary<DateOnly, int>();

        foreach (var day in secondsByDay)
        {
            minutesByDay[day.Key] = checked((int)Math.Round(
                day.Value / 60.0,
                MidpointRounding.AwayFromZero));
        }

        return minutesByDay;
    }

    public async Task<List<PlayRecord>> FetchPlayRecordsAsync()
    {
        string puuid = await GetPuuidAsync();
        List<string> matches = await GetMatchIdsAsync(puuid);
        var minutesByDay = await GetDailyMinutesAsync(matches);

        var records = new List<PlayRecord>();

        foreach (var day in minutesByDay)
        {
            records.Add(new PlayRecord(
                Platform: "riot",
                PlayerId: puuid,
                PlayerName: GetSetting("RIOT_ID_NAME"),
                ExternalId: "league-of-legends",
                Title: "League of Legends",
                ImageUrl: null,
                Date: day.Key,
                Minutes: day.Value));
        }

        return records;
    }

    public async Task<int> SyncAsync()
    {
        List<PlayRecord> records = await FetchPlayRecordsAsync();
        await SavePlayLogsAsync(records);
        return records.Count;
    }

    private string GetSetting(string name)
    {
        string? value = _configuration[name];

        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Missing setting: {name}.");

        return value.Trim();
    }
}