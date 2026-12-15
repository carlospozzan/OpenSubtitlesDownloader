using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Models;
using RestSharp;

namespace OpenSubtitlesDownloader.Services;

public class OpenSubtitlesService
{
    private readonly RestClient _client;
    private readonly IConfiguration _config;
    private readonly ILogger<OpenSubtitlesService> _logger;
    public OpenSubtitlesService(IConfiguration config, ILogger<OpenSubtitlesService> logger)
    {
        _config = config;
        _logger = logger;

        var options = new RestClientOptions("https://api.opensubtitles.com/api/v1")
        {
            UserAgent = _config["OpenSubtitles:UserAgent"] ?? "OpenSubtitlesDownloader v1.0"
        };
        _client = new RestClient(options);
        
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
        request.AddQueryParameter("query", query.ToLowerInvariant());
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
        request.AddQueryParameter("query", seriesName.ToLowerInvariant());
        request.AddQueryParameter("season_number", seasonNumber.ToString());

        return await ExecuteSearchAsync(request, "series");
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
            "Search by {SearchType} failed ({StatusCode}): {Error}",
            searchType,
            response.StatusCode,
            response.ErrorMessage ?? response.Content);
        return null;
    }

    public async Task<string?> GetDownloadLinkAsync(int fileId)
    {
        var request = new RestRequest("download", Method.Post);
        request.AddJsonBody(new DownloadRequest { FileId = fileId });

        var response = await _client.ExecuteAsync<DownloadResponse>(request);
        if (response.IsSuccessful && response.Data != null)
        {
            return response.Data.Link;
        }

        _logger.LogError("Failed to get download link for fileId {FileId}: {Error}", fileId, response.ErrorMessage ?? response.Content);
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
