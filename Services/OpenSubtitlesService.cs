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
        request.AddQueryParameter("moviehash", hash);
        request.AddQueryParameter("languages", language);

        var response = await _client.ExecuteAsync<SearchResponse>(request);
        if (response.IsSuccessful)
            return response.Data;

        _logger.LogWarning("Search by hash failed: {Error}", response.ErrorMessage ?? response.Content);
        return null;
    }

    public async Task<SearchResponse?> SearchByNameAsync(string query, string language)
    {
        _logger.LogInformation("Searching subtitles by name: {Query}", query);
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("query", query);
        request.AddQueryParameter("languages", language);

        var response = await _client.ExecuteAsync<SearchResponse>(request);
        if (response.IsSuccessful)
            return response.Data;

        _logger.LogWarning("Search by name failed: {Error}", response.ErrorMessage ?? response.Content);
        return null;
    }

    public async Task<SearchResponse?> SearchBySeriesAsync(string seriesName, int seasonNumber, int episodeNumber, string language)
    {
        _logger.LogInformation("Searching subtitles by series: {SeriesName}, Season: {SeasonNumber}, Episode: {EpisodeNumber}", seriesName, seasonNumber, episodeNumber);
        var request = new RestRequest("subtitles");
        request.AddQueryParameter("query", seriesName);
        request.AddQueryParameter("season_number", seasonNumber.ToString());
        request.AddQueryParameter("episode_number", episodeNumber.ToString());
        request.AddQueryParameter("languages", language);

        var response = await _client.ExecuteAsync<SearchResponse>(request);
        if (response.IsSuccessful)
            return response.Data;

        _logger.LogWarning("Search by series failed: {Error}", response.ErrorMessage ?? response.Content);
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
