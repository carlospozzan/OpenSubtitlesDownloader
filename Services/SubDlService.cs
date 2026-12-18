using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Models;
using RestSharp;
using RestSharp.Serializers.Json;

namespace OpenSubtitlesDownloader.Services;

/// <summary>
/// Client for the SubDL API (https://subdl.com). Results are converted to <see cref="SubtitleData"/> so that
/// <see cref="SubtitleMatcher"/> filters and ranks them together with the OpenSubtitles results.
/// Disabled when <c>SubDL:ApiKey</c> is not configured.
/// </summary>
public class SubDlService
{
    public const string ProviderName = "SubDL";
    private const string DownloadBaseUrl = "https://dl.subdl.com";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private readonly RestClient _client;
    private readonly ILogger<SubDlService> _logger;
    private readonly string _apiKey;

    static SubDlService()
    {
        // Windows-1252 fallback for subtitles that are not UTF-8.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public SubDlService(IConfiguration config, ILogger<SubDlService> logger)
    {
        _logger = logger;
        _apiKey = config["SubDL:ApiKey"] ?? string.Empty;

        var options = new RestClientOptions("https://api.subdl.com/api/v1")
        {
            UserAgent = config["OpenSubtitles:UserAgent"] ?? "OpenSubtitlesDownloader v1.0"
        };
        _client = new RestClient(options, configureSerialization: s => s.UseSystemTextJson(TolerantJson.CreateOptions()));

        if (!IsEnabled)
        {
            _logger.LogInformation("SubDL API key is not configured (SubDL:ApiKey); SubDL search is disabled.");
        }
    }

    /// <summary>True when an API key is configured.</summary>
    public bool IsEnabled => !string.IsNullOrWhiteSpace(_apiKey);

    /// <summary>Set when SubDL answers with a rate limit; further requests are skipped for the rest of the run.</summary>
    public bool RateLimited { get; private set; }

    /// <summary>
    /// Searches SubDL. Returns null on an HTTP/API failure (like <see cref="OpenSubtitlesService"/>) and an empty response when nothing was found.
    /// Episodes search by name + season + episode; movies by IMDb id when known, otherwise by name + year.
    /// </summary>
    public async Task<SearchResponse?> SearchAsync(string title, string language, int? year = null, int? imdbId = null, int? season = null, int? episode = null)
    {
        if (!IsEnabled) return new SearchResponse();
        if (RateLimited)
        {
            _logger.LogWarning("Skipping SubDL search: rate limit reached earlier in this run");
            return null;
        }

        bool isEpisode = season.HasValue && episode.HasValue;
        string subDlLanguage = ToSubDlLanguage(language);

        var request = new RestRequest("subtitles");
        request.AddQueryParameter("api_key", _apiKey);
        request.AddQueryParameter("languages", subDlLanguage);
        request.AddQueryParameter("subs_per_page", "30");
        request.AddQueryParameter("releases", "1");
        request.AddQueryParameter("comment", "1");
        // Don't send "hi": it is a filter that keeps only hearing-impaired subtitles. The "hi" field comes back anyway.

        if (isEpisode)
        {
            request.AddQueryParameter("film_name", title);
            request.AddQueryParameter("type", "tv");
            request.AddQueryParameter("season_number", season!.Value.ToString());
            request.AddQueryParameter("episode_number", episode!.Value.ToString());
        }
        else if (imdbId.HasValue)
        {
            request.AddQueryParameter("imdb_id", $"tt{imdbId.Value:D7}");
            request.AddQueryParameter("type", "movie");
        }
        else
        {
            request.AddQueryParameter("film_name", title);
            request.AddQueryParameter("type", "movie");
            if (year.HasValue)
            {
                request.AddQueryParameter("year", year.Value.ToString());
            }
        }

        _logger.LogInformation("Searching SubDL: {Title} (Year: {Year}, IMDb: {Imdb}, S/E: {Season}/{Episode}, Language: {Language})",
            title, year?.ToString() ?? "any", imdbId.HasValue ? $"tt{imdbId.Value:D7}" : "-",
            season?.ToString() ?? "-", episode?.ToString() ?? "-", subDlLanguage);

        RestResponse<SubDlSearchResponse> response;
        try
        {
            response = await _client.ExecuteAsync<SubDlSearchResponse>(request);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SubDL search failed");
            return null;
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            RateLimited = true;
            _logger.LogError("SubDL rate limit reached; no more SubDL requests will be made in this run. Response: {Content}", Redact(response.Content));
            return null;
        }

        var data = response.Data;
        if (!response.IsSuccessful || data == null)
        {
            _logger.LogWarning("SubDL search failed ({StatusCode}): {Error}. Response: {Content}",
                response.StatusCode, response.ErrorMessage ?? "<no error message>", Redact(response.Content));
            return null;
        }

        if (!data.Status)
        {
            // SubDL answers "status": false both for "nothing found" and for real errors (bad key, bad parameters).
            if (LooksLikeNotFound(data.Error))
            {
                _logger.LogInformation("SubDL returned no results: {Error}", data.Error);
                return new SearchResponse();
            }

            _logger.LogWarning("SubDL search returned an error: {Error}. Response: {Content}", data.Error, Redact(response.Content));
            return null;
        }

        var converted = Convert(data, language, isEpisode);
        _logger.LogInformation("SubDL search succeeded (Subtitles={Raw}, Usable={Usable}). Response: {Content}",
            data.Subtitles.Count, converted.Count, Redact(response.Content));

        return new SearchResponse { Data = converted, TotalCount = converted.Count, TotalPages = 1 };
    }

    /// <summary>The API puts the key in every download URL ("…zip?api_key=…"); keep it out of the logs.</summary>
    private string Redact(string? text) =>
        string.IsNullOrEmpty(text) ? "<empty>" : text.Replace(_apiKey, "***", StringComparison.Ordinal);

    /// <summary>The URL without its query string ("/subtitle/2503869-517461.zip"): a stable id that does not contain the key.</summary>
    private static string UrlPath(string url)
    {
        int q = url.IndexOf('?');
        return q >= 0 ? url[..q] : url;
    }

    /// <summary>Full download URL. Downloads need the key (403 "download_token_required" without it); the API normally includes it already.</summary>
    private string BuildDownloadUrl(string url)
    {
        string full = DownloadBaseUrl + (url.StartsWith('/') ? url : "/" + url);
        if (!full.Contains("api_key=", StringComparison.OrdinalIgnoreCase))
        {
            full += (full.Contains('?') ? "&" : "?") + "api_key=" + Uri.EscapeDataString(_apiKey);
        }
        return full;
    }

    private static bool LooksLikeNotFound(string? error) =>
        !string.IsNullOrWhiteSpace(error) &&
        (error.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("can't find", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("no subtitle", StringComparison.OrdinalIgnoreCase) ||
         error.Contains("no result", StringComparison.OrdinalIgnoreCase));

    private List<SubtitleData> Convert(SubDlSearchResponse data, string language, bool isEpisode)
    {
        var feature = data.Results.FirstOrDefault();
        var list = new List<SubtitleData>();

        foreach (var sub in data.Subtitles)
        {
            if (string.IsNullOrWhiteSpace(sub.Url)) continue;

            // Season packs would need the right file picked from a large archive; leave them out.
            if (sub.FullSeason) continue;

            string release = !string.IsNullOrWhiteSpace(sub.ReleaseName) ? sub.ReleaseName : sub.Name;
            var otherReleases = ReadReleases(sub.Releases).Where(r => !r.Equals(release, StringComparison.OrdinalIgnoreCase)).ToList();

            string id = "subdl_" + UrlPath(sub.Url);

            list.Add(new SubtitleData
            {
                Id = id,
                Type = "subtitle",
                Provider = ProviderName,
                DownloadUrl = BuildDownloadUrl(sub.Url),
                Attributes = new SubtitleAttributes
                {
                    SubtitleId = id,
                    Language = language,
                    Release = release,
                    HearingImpaired = sub.Hi,
                    Fps = sub.Fps > 0 ? sub.Fps : sub.Framerate,
                    Format = "srt",
                    // Extra release names count for release-tag scoring in SubtitleMatcher.CalculateScore
                    Comments = string.Join(" ", new[] { string.Join(" ", otherReleases), sub.Comment }.Where(s => !string.IsNullOrWhiteSpace(s))),
                    FeatureDetails = new FeatureDetails
                    {
                        Title = feature?.Name ?? string.Empty,
                        MovieName = feature?.Name ?? string.Empty,
                        ParentTitle = isEpisode ? feature?.Name ?? string.Empty : string.Empty,
                        Year = feature?.Year ?? 0,
                        FeatureType = isEpisode ? "Episode" : "Movie",
                        SeasonNumber = isEpisode && sub.Season > 0 ? sub.Season : null,
                        EpisodeNumber = isEpisode && sub.Episode > 0 ? sub.Episode : null
                    },
                    Files = new List<SubtitleFile>
                    {
                        new SubtitleFile { FileId = StableFileId(UrlPath(sub.Url)), FileName = release }
                    }
                }
            });
        }

        return list;
    }

    private static IEnumerable<string> ReadReleases(JsonElement? releases)
    {
        if (releases is not { ValueKind: JsonValueKind.Array } array) yield break;

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                yield return item.GetString()!;
            }
        }
    }

    /// <summary>
    /// Deterministic negative id (FNV-1a of the URL). The UI selects subtitles by FileId; OpenSubtitles ids are positive,
    /// so a negative id never collides with them.
    /// </summary>
    private static int StableFileId(string url)
    {
        unchecked
        {
            uint hash = 2166136261;
            foreach (char c in url)
            {
                hash = (hash ^ c) * 16777619;
            }
            return (int)(hash | 0x80000000);
        }
    }

    /// <summary>Maps the app language ("pt-BR", "pt", "en", …) to SubDL's codes ("BR_PT", "PT", "EN", …).</summary>
    public static string ToSubDlLanguage(string language)
    {
        string lang = (language ?? string.Empty).Trim().Replace('_', '-');
        if (lang.Equals("pt-BR", StringComparison.OrdinalIgnoreCase)) return "BR_PT";
        if (lang.Equals("pt", StringComparison.OrdinalIgnoreCase) || lang.Equals("pt-PT", StringComparison.OrdinalIgnoreCase)) return "PT";
        if (lang.Equals("zh-TW", StringComparison.OrdinalIgnoreCase)) return "ZH_BG";

        int dash = lang.IndexOf('-');
        return (dash > 0 ? lang[..dash] : lang).ToUpperInvariant();
    }

    /// <summary>
    /// Downloads a SubDL archive and writes its subtitle as UTF-8 to <paramref name="destinationPath"/>.
    /// For episodes, the .srt whose name has the right SxxEyy is preferred.
    /// </summary>
    public async Task<bool> DownloadAsync(string downloadUrl, string destinationPath, int? season = null, int? episode = null)
    {
        if (RateLimited)
        {
            _logger.LogWarning("Skipping SubDL download: rate limit reached earlier in this run");
            return false;
        }

        try
        {
            _logger.LogInformation("Downloading SubDL subtitle {Url} to: {Path}", Redact(downloadUrl), destinationPath);
            using var response = await Http.GetAsync(downloadUrl);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                RateLimited = true;
                _logger.LogError("SubDL rate limit reached while downloading; no more SubDL requests will be made in this run");
                return false;
            }
            response.EnsureSuccessStatusCode();

            byte[] payload = await response.Content.ReadAsByteArrayAsync();
            byte[]? srtBytes = IsZip(payload) ? ExtractSrt(payload, season, episode) : payload;
            if (srtBytes == null)
            {
                _logger.LogWarning("SubDL archive {Url} has no .srt file", Redact(downloadUrl));
                return false;
            }

            string text = DecodeSubtitle(srtBytes, out string encodingName);
            await File.WriteAllTextAsync(destinationPath, text, new UTF8Encoding(false));

            _logger.LogInformation("SubDL download completed ({Encoding} -> UTF-8).", encodingName);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while downloading SubDL subtitle {Url}", Redact(downloadUrl));
            return false;
        }
    }

    private static bool IsZip(byte[] data) => data.Length >= 4 && data[0] == 'P' && data[1] == 'K';

    private byte[]? ExtractSrt(byte[] zipBytes, int? season, int? episode)
    {
        using var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var srtEntries = archive.Entries
            .Where(e => e.Name.EndsWith(".srt", StringComparison.OrdinalIgnoreCase) && e.Length > 0)
            .ToList();

        if (srtEntries.Count == 0) return null;

        var chosen = srtEntries.First();
        if (srtEntries.Count > 1 && season.HasValue && episode.HasValue)
        {
            chosen = srtEntries.FirstOrDefault(e =>
            {
                var info = SubtitleMatcher.ParseTvShowInfo(e.Name);
                return info.HasValue && info.Value.Season == season.Value && info.Value.Episode == episode.Value;
            }) ?? chosen;
        }

        if (srtEntries.Count > 1)
        {
            _logger.LogInformation("SubDL archive has {Count} .srt files; using {Entry}", srtEntries.Count, chosen.FullName);
        }

        using var entryStream = chosen.Open();
        using var buffer = new MemoryStream();
        entryStream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>BOM → that encoding; valid UTF-8 → UTF-8; otherwise Windows-1252.</summary>
    private static string DecodeSubtitle(byte[] bytes, out string encodingName)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encodingName = "UTF-8 BOM";
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encodingName = "UTF-16 LE";
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encodingName = "UTF-16 BE";
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        try
        {
            encodingName = "UTF-8";
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            encodingName = "Windows-1252";
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }
}
