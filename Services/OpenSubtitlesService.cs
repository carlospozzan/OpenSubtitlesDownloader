using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Models;
using RestSharp;
using RestSharp.Serializers.Json;

namespace OpenSubtitlesDownloader.Services;

public class OpenSubtitlesService
{
    private readonly RestClient _client;
    private readonly IConfiguration _config;
    private readonly ILogger<OpenSubtitlesService> _logger;

    /// <summary>Set when the API reports that the daily download quota is used up; further download requests are skipped.</summary>
    public bool DownloadQuotaExceeded { get; private set; }

    public OpenSubtitlesService(IConfiguration config, ILogger<OpenSubtitlesService> logger)
    {
        _config = config;
        _logger = logger;

        var options = new RestClientOptions("https://api.opensubtitles.com/api/v1")
        {
            UserAgent = _config["OpenSubtitles:UserAgent"] ?? "OpenSubtitlesDownloader v1.0"
        };
        _client = new RestClient(options, configureSerialization: s => s.UseSystemTextJson(TolerantJson.CreateOptions()));
        
        var apiKey = _config["OpenSubtitles:ApiKey"];
        if (!string.IsNullOrEmpty(apiKey))
        {
            _client.AddDefaultHeader("Api-Key", apiKey);
        }
        else
        {
            _logger.LogWarning("OpenSubtitles API Key is not configured. Requests might fail.");
        }
    }

    public async Task<SearchResponse?> SearchByHashAsync(string hash, string language)
    {
        _logger.LogInformation("Searching subtitles by hash: {Hash}", hash);
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("languages", language.ToLowerInvariant());
        request.AddQueryParameter("moviehash", hash);

        return await ExecuteSearchAsync(request, "hash");
    }

    /// <param name="type">Optional feature type filter accepted by the API: "movie", "episode" or "all".</param>
    public async Task<SearchResponse?> SearchByNameAsync(string query, string language, int? year = null, string? type = null)
    {
        _logger.LogInformation("Searching subtitles by name: {Query} (Year: {Year}, Type: {Type})", query, year?.ToString() ?? "any", type ?? "any");

        // The API redirects requests whose parameters are not alphabetically ordered or not lowercase.
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("languages", language.ToLowerInvariant());
        AddQuery(request, "query", query);
        if (!string.IsNullOrEmpty(type))
        {
            request.AddQueryParameter("type", type);
        }
        if (year.HasValue)
        {
            request.AddQueryParameter("year", year.Value.ToString());
        }

        return await ExecuteSearchAsync(request, "name");
    }

    /// <summary>
    /// Adds a free-text query parameter the way the API expects it (lowercase, spaces as '+'),
    /// otherwise every request is answered with a redirect first.
    /// </summary>
    private static void AddQuery(RestRequest request, string name, string value)
    {
        string encoded = Uri.EscapeDataString(value.Trim().ToLowerInvariant()).Replace("%20", "+");
        request.AddQueryParameter(name, encoded, encode: false);
    }

    /// <summary>
    /// Looks up features (movies/shows) by name. The /features endpoint resolves titles that /subtitles?query= misses,
    /// such as titles containing numbers ("Blade Runner 2049") or alternative/translated titles.
    /// </summary>
    public async Task<List<FeatureData>?> SearchFeaturesAsync(string query, string? type = null, int? year = null)
    {
        _logger.LogInformation("Searching features: {Query} (Year: {Year}, Type: {Type})", query, year?.ToString() ?? "any", type ?? "any");

        var request = new RestRequest("features");
        AddQuery(request, "query", query);
        if (!string.IsNullOrEmpty(type))
        {
            request.AddQueryParameter("type", type);
        }
        if (year.HasValue)
        {
            request.AddQueryParameter("year", year.Value.ToString());
        }

        var response = await _client.ExecuteAsync<FeatureSearchResponse>(request);
        if (response.IsSuccessful && response.Data != null)
        {
            _logger.LogInformation("Feature search returned {Count} results", response.Data.Data.Count);
            return response.Data.Data;
        }

        _logger.LogWarning("Feature search failed ({StatusCode}): {Error}", response.StatusCode, response.ErrorMessage ?? response.Content);
        return null;
    }

    public async Task<SearchResponse?> SearchByImdbIdAsync(int imdbId, string language)
    {
        _logger.LogInformation("Searching subtitles by IMDb id: tt{ImdbId:D7}", imdbId);
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("imdb_id", imdbId.ToString());
        request.AddQueryParameter("languages", language.ToLowerInvariant());

        return await ExecuteSearchAsync(request, "imdb");
    }

    public async Task<SearchResponse?> SearchBySeriesAsync(string seriesName, int seasonNumber, int episodeNumber, string language)
    {
        _logger.LogInformation("Searching subtitles by series: {SeriesName}, Season: {SeasonNumber}, Episode: {EpisodeNumber}", seriesName, seasonNumber, episodeNumber);
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("episode_number", episodeNumber.ToString());
        request.AddQueryParameter("languages", language.ToLowerInvariant());
        AddQuery(request, "query", seriesName);
        request.AddQueryParameter("season_number", seasonNumber.ToString());

        return await ExecuteSearchAsync(request, "series");
    }

    /// <summary>All subtitles of one season of a series (paged), used to find an episode by its title.</summary>
    public async Task<SearchResponse?> SearchBySeasonAsync(string seriesName, int seasonNumber, string language, int page = 1)
    {
        _logger.LogInformation("Searching subtitles by season: {SeriesName}, Season: {SeasonNumber}, Page: {Page}", seriesName, seasonNumber, page);
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("languages", language.ToLowerInvariant());
        if (page > 1)
        {
            request.AddQueryParameter("page", page.ToString());
        }
        AddQuery(request, "query", seriesName);
        request.AddQueryParameter("season_number", seasonNumber.ToString());

        return await ExecuteSearchAsync(request, "season");
    }

    private async Task<SearchResponse?> ExecuteSearchAsync(RestRequest request, string searchType)
    {
        var response = await _client.ExecuteAsync<SearchResponse>(request);
        if (response.IsSuccessful)
        {
            int totalCount = response.Data?.TotalCount ?? 0;
            int returnedCount = response.Data?.Data?.Count ?? 0;
            _logger.LogInformation(
                "Search by {SearchType} succeeded ({StatusCode}, TotalCount={TotalCount}, Returned={Returned}). Response: {ResponseContent}",
                searchType,
                response.StatusCode,
                totalCount,
                returnedCount,
                response.Content ?? "<empty>");
            return response.Data;
        }

        _logger.LogWarning(
            "Search by {SearchType} failed ({StatusCode}): {Error}. Response: {ResponseContent}",
            searchType,
            response.StatusCode,
            response.ErrorMessage ?? "<no error message>",
            response.Content ?? "<empty>");
        return null;
    }

    public async Task<string?> GetDownloadLinkAsync(int fileId)
    {
        if (DownloadQuotaExceeded)
        {
            _logger.LogWarning("Skipping download of fileId {FileId}: daily download quota already exceeded", fileId);
            return null;
        }

        var request = new RestRequest("download", Method.Post);
        request.AddJsonBody(new DownloadRequest { FileId = fileId });

        var response = await _client.ExecuteAsync<DownloadResponse>(request);
        if (response.IsSuccessful && response.Data != null)
        {
            return response.Data.Link;
        }

        _logger.LogError("Failed to get download link for fileId {FileId}: {Error}", fileId, response.ErrorMessage ?? response.Content);

        // 406 = quota reached; the body says e.g. "remaining":-1 and when the quota resets
        if ((int)response.StatusCode == 406 || (response.Content?.Contains("\"remaining\":-1") ?? false) || (response.Content?.Contains("\"remaining\":0,") ?? false))
        {
            DownloadQuotaExceeded = true;
            _logger.LogError("Daily download quota exceeded; no more downloads will be attempted in this run");
        }

        return null;
    }
    
    public async Task<bool> DownloadSubtitleFileAsync(string link, string destinationPath)
    {
        try
        {
            _logger.LogInformation("Downloading subtitle to: {Path}", destinationPath);
            using var httpClient = new HttpClient();
            var response = await httpClient.GetAsync(link);
            response.EnsureSuccessStatusCode();

            // Read the content as string (handling API character sets automatically)
            // and explicitly write it back as UTF-8.
            var textContent = await response.Content.ReadAsStringAsync();
            await File.WriteAllTextAsync(destinationPath, textContent, System.Text.Encoding.UTF8);

            _logger.LogInformation("Download completed successfully.");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while downloading subtitle file.");
            return false;
        }
    }
}
