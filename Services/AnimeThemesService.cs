using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;
using Microsoft.Extensions.Logging;

namespace AnimeShazam.Services;

/// Independent secondary source for songs AnisongDB has no record of at all.
public class AnimeThemesService(HttpClient http, ILogger<AnimeThemesService> logger)
{
    private const string SearchUrl = "https://api.animethemes.moe/song";
    private const double MinSimilarity = 0.6;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task<string?> FindAnimeAsync(string songTitle, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(songTitle))
            return null;

        try
        {
            var query = HttpUtility.UrlEncode(songTitle);
            var url = $"{SearchUrl}?filter%5Btitle%5D={query}&include=animethemes.anime,artists";

            var resp = await http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning("AnimeThemes: request failed with {StatusCode}", resp.StatusCode);
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<AnimeThemesResponse>(json, JsonOpts);
            var songs = result?.Songs;
            if (songs is null or { Length: 0 })
                return null;

            var best = songs
                .Select(s => (Song: s, Score: StringSimilarity.Similarity(songTitle, s.Title ?? string.Empty)))
                .Where(x => x.Score >= MinSimilarity)
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();

            var animeName = best.Song?.AnimeThemes?
                .Select(t => t.Anime?.Name)
                .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

            return animeName;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort fallback — never block the main recognition flow
            logger.LogWarning(ex, "AnimeThemes: lookup threw an exception");
            return null;
        }
    }
}

file record AnimeThemesResponse([property: JsonPropertyName("songs")] AnimeThemesSong[]? Songs);
file record AnimeThemesSong(string? Title, AnimeThemesTheme[]? AnimeThemes);
file record AnimeThemesTheme(AnimeThemesAnime? Anime);
file record AnimeThemesAnime(string? Name);
