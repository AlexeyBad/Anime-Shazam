using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace AnimeShazam.Services;

public class SongRecognizerService(
    HttpClient http,
    ILogger<SongRecognizerService> logger,
    AnimeThemesService animeThemes,
    AcrCredentialsService acrCredentials)
{
    private const double MinFuzzySimilarity = 0.6;

    private const string AnisongSearchUrl = "https://anisongdb.com/api/search_request";

    private static readonly JsonSerializerOptions AcrJsonOpts = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions AnisongJsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public async Task<SongResult?> IdentifyAsync(CancellationToken ct)
    {
        var credentials = await acrCredentials.GetAsync();
        if (credentials is null)
            throw new InvalidOperationException("Bitte hinterlege deinen ACRCloud-Zugang in den Einstellungen.");

        var wav = await RecordAsync(10, ct);
        logger.LogInformation("Recording captured: {Bytes} bytes", wav.Length);

        var found = await RecognizeAsync(wav, credentials, ct);
        if (found is null)
        {
            logger.LogWarning("ACRCloud: no match found");
            return null;
        }
        logger.LogInformation("ACRCloud: matched {Title} by {Artist}", found.Value.Title, found.Value.Artist);

        var animeName = await FindAnimeAsync(found.Value.Title, found.Value.Artist, ct);
        if (animeName is null)
            logger.LogWarning("Anisong: no anime match for {Title} by {Artist}", found.Value.Title, found.Value.Artist);
        else
            logger.LogInformation("Anisong: matched anime {AnimeName}", animeName);

        return new SongResult(found.Value.Title, found.Value.Artist, animeName ?? string.Empty);
    }

    private async Task<(string Title, string Artist)?> RecognizeAsync(byte[] wav, AcrCredentials credentials, CancellationToken ct)
    {
        if (wav.Length <= 44)
            throw new InvalidOperationException("Kein Audio aufgenommen. Mikrofon funktioniert nicht.");

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var signature = ComputeAcrSignature(timestamp, credentials.AccessKey, credentials.AccessSecret);

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(credentials.AccessKey), "access_key");
        form.Add(new StringContent("audio"),               "data_type");
        form.Add(new StringContent("1"),                   "signature_version");
        form.Add(new StringContent(timestamp),              "timestamp");
        form.Add(new StringContent(signature),                "signature");
        form.Add(new StringContent(wav.Length.ToString()),     "sample_bytes");
        form.Add(new ByteArrayContent(wav),                     "sample", "audio.wav");

        HttpResponseMessage resp;
        try
        {
            resp = await http.PostAsync($"{credentials.Host}/v1/identify", form, ct);
            resp.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "ACRCloud: request failed");
            throw;
        }

        var json = await resp.Content.ReadAsStringAsync(ct);
        var result = JsonSerializer.Deserialize<AcrResponse>(json, AcrJsonOpts);

        if (result?.Status?.Code == 1001) return null; // No Result

        if (result?.Status?.Code != 0)
        {
            logger.LogError("ACRCloud: API error {Code} {Msg}", result?.Status?.Code, result?.Status?.Msg);
            throw new InvalidOperationException(
                $"ACRCloud: {result?.Status?.Msg ?? "Unbekannter Fehler"} (WAV: {wav.Length / 1024} KB)");
        }

        var song = result.Metadata?.Music?.FirstOrDefault();
        if (song is null) return null;

        // Score below 60 means low confidence — likely a false match, treat as not found
        if (song.Score < 60) return null;

        return (song.Title ?? string.Empty, song.Artists?.FirstOrDefault()?.Name ?? string.Empty);
    }

    private static string ComputeAcrSignature(string timestamp, string accessKey, string accessSecret)
    {
        var toSign = $"POST\n/v1/identify\n{accessKey}\naudio\n1\n{timestamp}";
        using var hmac = new HMACSHA1(Encoding.UTF8.GetBytes(accessSecret));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(toSign)));
    }

    private async Task<string?> FindAnimeAsync(string songTitle, string artist, CancellationToken ct)
    {
        var anime = await FindAnimeViaAnisongAsync(songTitle, artist, ct);
        if (anime is not null)
            return anime;

        logger.LogInformation("Anisong: exhausted all tiers for {Title} by {Artist}, trying AnimeThemes", songTitle, artist);
        return await animeThemes.FindAnimeAsync(songTitle, ct);
    }

    private async Task<string?> FindAnimeViaAnisongAsync(string songTitle, string artist, CancellationToken ct)
    {
        try
        {
            // Tier 1: exact title + artist (AND)
            var combined = new AnisongRequest(
                SongNameSearchFilter: new AnisongFilter(songTitle, PartialMatch: false),
                ArtistSearchFilter:   new AnisongFilter(artist,    PartialMatch: false),
                AndLogic: true);
            var results = await SearchAnisongAsync(combined, ct);

            // Tier 2: exact title only. ACRCloud's artist string doesn't always match
            // Anisong's formatting (e.g. "SukimaSwitch" vs "Sukima Switch"), which makes
            // the exact AND-match above miss real matches. Song titles are usually
            // distinctive enough on their own, so retry without the artist filter.
            if (results is { Length: 0 })
            {
                logger.LogInformation("Anisong: no match for {Title} by {Artist}, retrying by song name only", songTitle, artist);
                var songOnly = combined with { ArtistSearchFilter = null };
                results = await SearchAnisongAsync(songOnly, ct);
            }

            var match = SelectBestMatch(results, songTitle);

            // ACRCloud sometimes returns titles with stripped spaces/punctuation
            // (e.g. "Kawakiwoameku" vs Anisong's "Kawaki o Ameku"), which even Anisong's own
            // exact/partial matcher can't reconcile since it substring-matches against spaced
            // titles. Fetch the artist's whole (small) catalog with no title filter at all and
            // rank it client-side by normalized similarity instead.
            // Tier 3: fuzzy retry scoped to the artist's catalog.
            if (match is null && !string.IsNullOrWhiteSpace(artist))
            {
                logger.LogInformation("Anisong: no exact match for {Title}, retrying fuzzy by artist", songTitle);
                var byArtist = await SearchAnisongAsync(
                    new AnisongRequest(
                        SongNameSearchFilter: null,
                        ArtistSearchFilter:   new AnisongFilter(artist, PartialMatch: true),
                        AndLogic: false),
                    ct);
                match = SelectBestMatch(byArtist, songTitle);
            }

            // Tier 4: fuzzy retry on title alone, broader net.
            if (match is null)
            {
                logger.LogInformation("Anisong: no fuzzy artist match for {Title}, retrying fuzzy by title", songTitle);
                var byTitle = await SearchAnisongAsync(
                    new AnisongRequest(
                        SongNameSearchFilter: new AnisongFilter(songTitle, PartialMatch: true),
                        ArtistSearchFilter: null,
                        AndLogic: false),
                    ct);
                match = SelectBestMatch(byTitle, songTitle);
            }

            if (string.IsNullOrWhiteSpace(match?.AnimeName))
            {
                logger.LogWarning("Anisong: no usable anime name found for {Title} by {Artist}", songTitle, artist);
                return null;
            }

            return match.AnimeName;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort fallback — never block the main recognition flow
            logger.LogWarning(ex, "Anisong: lookup threw an exception");
            return null;
        }
    }

    private static AnisongResult? SelectBestMatch(AnisongResult[]? results, string songTitle)
    {
        if (results is null or { Length: 0 })
            return null;

        var ranked = results
            .Select(r => (Result: r, Score: StringSimilarity.Similarity(songTitle, r.SongName ?? string.Empty)))
            .OrderByDescending(x => x.Score)
            .First();

        return ranked.Score >= MinFuzzySimilarity ? ranked.Result : null;
    }

    private async Task<AnisongResult[]?> SearchAnisongAsync(AnisongRequest request, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(request, AnisongJsonOpts);
        using var body = new StringContent(json, Encoding.UTF8, "application/json");

        var resp = await http.PostAsync(AnisongSearchUrl, body, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var errorBody = await resp.Content.ReadAsStringAsync(ct);
            logger.LogWarning("Anisong: request failed with {StatusCode}: {Body}", resp.StatusCode, errorBody);
            return null;
        }

        var responseJson = await resp.Content.ReadAsStringAsync(ct);
        return JsonSerializer.Deserialize<AnisongResult[]>(responseJson, AnisongJsonOpts);
    }

#if ANDROID
    private static async Task<byte[]> RecordAsync(int durationSeconds, CancellationToken ct)
    {
        var status = await Permissions.RequestAsync<Permissions.Microphone>();
        if (status != PermissionStatus.Granted)
            throw new PermissionException("Mikrofon-Berechtigung wurde verweigert.");

        return await Task.Run(() =>
        {
            const int sampleRate = 44100;
            const Android.Media.ChannelIn channelConfig = Android.Media.ChannelIn.Mono;
            const Android.Media.Encoding encoding = Android.Media.Encoding.Pcm16bit;

            int minBuffer = Android.Media.AudioRecord.GetMinBufferSize(sampleRate, channelConfig, encoding);
            if (minBuffer < 0)
                throw new InvalidOperationException($"AudioRecord nicht unterstützt (Fehler {minBuffer}).");

            int bufferSize = Math.Max(minBuffer, 8192);

            // Unprocessed bypasses noise suppression/AGC/echo cancellation — critical for music fingerprinting
            var source = Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.N
                ? Android.Media.AudioSource.Unprocessed
                : Android.Media.AudioSource.Mic;
            using var recorder = new Android.Media.AudioRecord(source, sampleRate, channelConfig, encoding, bufferSize);

            if (recorder.State != Android.Media.State.Initialized)
            {
                // Some devices don't support Unprocessed — fall back to raw Mic
                recorder.Dispose();
                using var fallback = new Android.Media.AudioRecord(Android.Media.AudioSource.Mic, sampleRate, channelConfig, encoding, bufferSize);
                if (fallback.State != Android.Media.State.Initialized)
                    throw new InvalidOperationException("AudioRecord konnte nicht initialisiert werden.");
                return CaptureWav(fallback, sampleRate, bufferSize, durationSeconds, ct);
            }

            return CaptureWav(recorder, sampleRate, bufferSize, durationSeconds, ct);
        }, ct);
    }

    private static byte[] CaptureWav(Android.Media.AudioRecord recorder, int sampleRate, int bufferSize, int durationSeconds, CancellationToken ct)
    {
        recorder.StartRecording();

        int totalBytes = sampleRate * 2 * durationSeconds; // 16-bit mono = 2 bytes/sample
        var pcm = new byte[totalBytes];
        int offset = 0;

        while (offset < totalBytes && !ct.IsCancellationRequested)
        {
            int toRead = Math.Min(bufferSize, totalBytes - offset);
            int read = recorder.Read(pcm, offset, toRead);
            if (read > 0) offset += read;
            else if (read < 0) throw new InvalidOperationException($"Aufnahme-Fehler: {read}");
        }

        recorder.Stop();
        ct.ThrowIfCancellationRequested();

        return BuildWav(pcm[..offset], sampleRate, channels: 1, bitsPerSample: 16);
    }

    private static byte[] BuildWav(byte[] pcm, int sampleRate, short channels, short bitsPerSample)
    {
        int byteRate = sampleRate * channels * bitsPerSample / 8;
        short blockAlign = (short)(channels * bitsPerSample / 8);

        using var ms = new MemoryStream(44 + pcm.Length);
        using var w = new BinaryWriter(ms);

        w.Write("RIFF"u8);
        w.Write(36 + pcm.Length);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1); // PCM
        w.Write(channels);
        w.Write(sampleRate);
        w.Write(byteRate);
        w.Write(blockAlign);
        w.Write(bitsPerSample);
        w.Write("data"u8);
        w.Write(pcm.Length);
        w.Write(pcm);

        return ms.ToArray();
    }
#else
    private static Task<byte[]> RecordAsync(int durationSeconds, CancellationToken ct)
        => throw new NotSupportedException("Audio-Aufnahme wird auf dieser Plattform nicht unterstützt.");
#endif
}

file record AcrResponse(AcrStatus? Status, AcrMetadata? Metadata);
file record AcrStatus(int Code, string Msg);
file record AcrMetadata(AcrMusic[]? Music);
file record AcrMusic(string? Title, AcrArtist[]? Artists, AcrAlbum? Album, int Score);
file record AcrArtist(string? Name);
file record AcrAlbum(string? Name);

record AnisongRequest(AnisongFilter? SongNameSearchFilter, AnisongFilter? ArtistSearchFilter, bool AndLogic);
record AnisongFilter(string Search, bool PartialMatch);

record AnisongResult(
    [property: JsonPropertyName("animeENName")] string? AnimeNameEn,
    [property: JsonPropertyName("animeJPName")] string? AnimeNameJp,
    [property: JsonPropertyName("songName")]    string? SongName,
    [property: JsonPropertyName("songArtist")]  string? ArtistName)
{
    public string? AnimeName => string.IsNullOrWhiteSpace(AnimeNameEn) ? AnimeNameJp : AnimeNameEn;
}
