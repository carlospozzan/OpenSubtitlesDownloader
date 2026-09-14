using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenSubtitlesDownloader.Models;

namespace OpenSubtitlesDownloader.Services;

public class SubtitleDownloaderService
{
    private readonly OpenSubtitlesService _apiService;
    private readonly ILogger<SubtitleDownloaderService> _logger;
    private readonly IConfiguration _config;

    public SubtitleDownloaderService(OpenSubtitlesService apiService, ILogger<SubtitleDownloaderService> logger, IConfiguration config)
    {
        _apiService = apiService;
        _logger = logger;
        _config = config;
    }

    public async Task<(List<SubtitleData> Subtitles, bool ApiError)> SearchSubtitlesAsync(string filePath, string language)
    {
        var (subtitles, apiError) = await SearchSubtitlesInternalAsync(filePath, language);

        if (!apiError && !subtitles.Any() && IsPortuguese(language))
        {
            _logger.LogInformation("No Portuguese subtitles found for {FilePath}. Retrying search in English ('en') with the same criteria...", Path.GetFileName(filePath));
            var (enSubtitles, enApiError) = await SearchSubtitlesInternalAsync(filePath, "en");
            return (enSubtitles, enApiError);
        }

        return (subtitles, apiError);
    }

    private static bool IsPortuguese(string language)
    {
        if (string.IsNullOrWhiteSpace(language)) return false;
        return language.Equals("pt", StringComparison.OrdinalIgnoreCase) ||
               language.Equals("pt-br", StringComparison.OrdinalIgnoreCase) ||
               language.Equals("pt-pt", StringComparison.OrdinalIgnoreCase) ||
               language.StartsWith("pt-", StringComparison.OrdinalIgnoreCase) ||
               language.StartsWith("pt_", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<(List<SubtitleData> Subtitles, bool ApiError)> SearchSubtitlesInternalAsync(string filePath, string language)
    {
        var selectedSubtitles = new List<SubtitleData>();
        bool apiError = false;

        if (!File.Exists(filePath)) return (selectedSubtitles, false);

        string hash = HashCalculator.ComputeHash(filePath);

        if (!string.IsNullOrEmpty(hash))
        {
            _logger.LogInformation("Hash calculated: {Hash}", hash);
            var hashResult = await _apiService.SearchByHashAsync(hash, language);
            
            if (hashResult == null)
            {
                apiError = true;
            }
            else if (hashResult.Data != null && hashResult.Data.Any())
            {
                _logger.LogInformation("Subtitle found by hash!");
                var match = hashResult.Data.First();
                match.Attributes.MoviehashMatch = true;
                selectedSubtitles.Add(match);
            }
        }

        double videoFps = GetVideoFps(filePath);
        if (videoFps > 0)
        {
            _logger.LogInformation("Extracted video framerate from Shell: {Fps} FPS", videoFps);
        }

        // 2. Search local subtitles
        var localMatches = SearchLocalSubtitles(filePath, language);
        selectedSubtitles.AddRange(localMatches);

        if (!apiError)
        {
            string fileName = Path.GetFileName(filePath);
            var tvInfo = SubtitleMatcher.ParseTvShowInfo(fileName.ToLowerInvariant());

            if (tvInfo.HasValue)
            {
                string baseTitle = SubtitleMatcher.ExtractBaseTitle(fileName.ToLowerInvariant());
                if (!string.IsNullOrEmpty(baseTitle))
                {
                    _logger.LogInformation("Searching by series name and episode to provide alternatives.");
                    var seriesResult = await _apiService.SearchBySeriesAsync(baseTitle, tvInfo.Value.Season, tvInfo.Value.Episode, language);
                    
                    if (seriesResult == null)
                    {
                        apiError = true;
                    }
                    else
                    {
                        var seriesMatches = SubtitleMatcher.FindBestMatches(seriesResult, fileName, 50, videoFps);
                        var existingIds = new HashSet<string>(selectedSubtitles.Select(s => s.Attributes.SubtitleId));
                        
                        foreach (var match in seriesMatches)
                        {
                            if (!existingIds.Contains(match.Attributes.SubtitleId))
                            {
                                selectedSubtitles.Add(match);
                            }
                        }
                    }
                }
            }

            if (!apiError)
            {
                _logger.LogInformation("Searching by filename to provide alternatives.");
                var nameResult = await _apiService.SearchByNameAsync(fileName, language);
                
                if (nameResult == null)
                {
                    apiError = true;
                }
                else
                {
                    var nameMatches = SubtitleMatcher.FindBestMatches(nameResult, fileName, 50, videoFps);
                    var existingIds = new HashSet<string>(selectedSubtitles.Select(s => s.Attributes.SubtitleId));
                    
                    foreach (var match in nameMatches)
                    {
                        if (!existingIds.Contains(match.Attributes.SubtitleId))
                        {
                            selectedSubtitles.Add(match);
                        }
                    }
                }
            }
        }

        // Keep hash matches at the top, followed by other matches (including local) sorted by score
        var hashMatches = selectedSubtitles.Where(s => s.Attributes.MoviehashMatch).ToList();
        var otherMatches = selectedSubtitles.Where(s => !s.Attributes.MoviehashMatch)
            .OrderByDescending(s => s.Attributes.ReleaseMatchScore)
            .ThenByDescending(s => s.Attributes.DownloadCount)
            .ThenByDescending(s => s.Attributes.Ratings)
            .ToList();

        var finalList = new List<SubtitleData>();
        finalList.AddRange(hashMatches);
        finalList.AddRange(otherMatches);

        return (finalList, apiError);
    }

    public async Task<bool> DownloadSubtitlesAsync(string filePath, string language, List<SubtitleData> subtitlesToDownload)
    {
        if (!subtitlesToDownload.Any()) return false;
        
        bool anyDownloaded = false;
        for (int i = 0; i < subtitlesToDownload.Count; i++)
        {
            var sub = subtitlesToDownload[i];
            string seq = i == 0 ? "" : $".{i}";
            string langCode = !string.IsNullOrWhiteSpace(sub.Attributes?.Language) ? sub.Attributes.Language : language;
            string targetPath = Path.Combine(Path.GetDirectoryName(filePath) ?? "", Path.GetFileNameWithoutExtension(filePath) + $".{langCode}{seq}.srt");

            if (!string.IsNullOrEmpty(sub.LocalFilePath))
            {
                _logger.LogInformation("Copying local subtitle {Index}/{Total}: {SubtitleName} -> {Target}", i + 1, subtitlesToDownload.Count, Path.GetFileName(sub.LocalFilePath), Path.GetFileName(targetPath));
                try
                {
                    File.Copy(sub.LocalFilePath, targetPath, overwrite: true);
                    _logger.LogInformation("Successfully copied local subtitle to '{LocalName}'", Path.GetFileName(targetPath));
                    anyDownloaded = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to copy local subtitle from {Source} to {Dest}", sub.LocalFilePath, targetPath);
                }
            }
            else if (sub.Attributes.Files.Any())
            {
                var file = sub.Attributes.Files.First();
                _logger.LogInformation("Downloading subtitle {Index}/{Total}: {SubtitleName} (ID: {FileId})", i + 1, subtitlesToDownload.Count, file.FileName, file.FileId);

                var downloadLink = await _apiService.GetDownloadLinkAsync(file.FileId);
                if (!string.IsNullOrEmpty(downloadLink))
                {
                    if (await _apiService.DownloadSubtitleFileAsync(downloadLink, targetPath))
                    {
                        _logger.LogInformation("Successfully downloaded original subtitle '{OriginalName}' to '{LocalName}'", file.FileName, Path.GetFileName(targetPath));
                        anyDownloaded = true;
                    }
                }
            }
        }
        return anyDownloaded;
    }

    // Preserved for automatic CLI mode
    public async Task RunAsync(string filePath, string language)
    {
        if (!File.Exists(filePath))
        {
            _logger.LogError("File does not exist: {FilePath}", filePath);
            return;
        }

        string expectedSubtitlePath = Path.Combine(Path.GetDirectoryName(filePath) ?? "", Path.GetFileNameWithoutExtension(filePath) + $".{language}.srt");
        if (File.Exists(expectedSubtitlePath))
        {
            _logger.LogInformation("Skipping: Subtitle already exists for {File}", Path.GetFileName(filePath));
            return;
        }

        string noSubPath = Path.Combine(Path.GetDirectoryName(filePath) ?? "", Path.GetFileNameWithoutExtension(filePath) + $".{language}.nosub");
        if (File.Exists(noSubPath))
        {
            _logger.LogInformation("Skipping: Previously checked and no subtitle found for {File}", Path.GetFileName(filePath));
            return;
        }

        var (subs, apiError) = await SearchSubtitlesAsync(filePath, language);

        if (subs.Any())
        {
            await DownloadSubtitlesAsync(filePath, language, subs.Take(5).ToList());
        }
        else
        {
            _logger.LogWarning("No suitable subtitles found.");
            
            if (!apiError)
            {
                File.WriteAllText(noSubPath, "No subtitles found on " + DateTime.UtcNow.ToString("O"));
            }
        }
    }

    private double GetVideoFps(string filePath)
    {
        try
        {
            Type? shellAppType = Type.GetTypeFromProgID("Shell.Application");
            if (shellAppType == null) return 0;
            
            dynamic shell = Activator.CreateInstance(shellAppType)!;
            var folder = shell.NameSpace(Path.GetDirectoryName(filePath));
            var folderItem = folder.ParseName(Path.GetFileName(filePath));
            
            for (int i = 0; i < 400; i++)
            {
                string header = folder.GetDetailsOf(null, i);
                if (header.Equals("Frame rate", StringComparison.OrdinalIgnoreCase) || 
                    header.Equals("Taxa de quadros", StringComparison.OrdinalIgnoreCase) ||
                    header.Equals("Taxa de quadro", StringComparison.OrdinalIgnoreCase))
                {
                    string value = folder.GetDetailsOf(folderItem, i);
                    if (!string.IsNullOrEmpty(value))
                    {
                        var match = System.Text.RegularExpressions.Regex.Match(value, @"([0-9]+[.,]?[0-9]*)");
                        if (match.Success)
                        {
                            string cleanVal = match.Value.Replace(',', '.');
                            if (double.TryParse(cleanVal, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double fps))
                            {
                                return fps;
                            }
                        }
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Windows Shell FPS extraction failed: {Message}", ex.Message);
        }
        return 0;
    }

    private List<SubtitleData> SearchLocalSubtitles(string videoFilePath, string language)
    {
        var localSubs = new List<SubtitleData>();
        
        string localPath = _config["OpenSubtitles:LocalSubtitlesPath"] ?? "";
        if (string.IsNullOrEmpty(localPath) || !Directory.Exists(localPath))
        {
            localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LocalSubtitles");
            if (!Directory.Exists(localPath))
            {
                return localSubs;
            }
        }

        string videoFileName = Path.GetFileName(videoFilePath);
        string cleanOriginal = videoFileName.ToLowerInvariant();
        string baseTitle = SubtitleMatcher.ExtractBaseTitle(cleanOriginal);
        string cleanBaseTitle = System.Text.RegularExpressions.Regex.Replace(baseTitle, @"[^a-z0-9]", "");

        if (string.IsNullOrEmpty(cleanBaseTitle))
            return localSubs;

        var videoTvInfo = SubtitleMatcher.ParseTvShowInfo(cleanOriginal);

        try
        {
            var srtFiles = Directory.GetFiles(localPath, "*.srt", SearchOption.AllDirectories);
            foreach (var srtFile in srtFiles)
            {
                string srtName = Path.GetFileName(srtFile).ToLowerInvariant();

                if (videoTvInfo.HasValue)
                {
                    var srtTvInfo = SubtitleMatcher.ParseTvShowInfo(srtName);
                    if (!srtTvInfo.HasValue || srtTvInfo.Value.Season != videoTvInfo.Value.Season || srtTvInfo.Value.Episode != videoTvInfo.Value.Episode)
                    {
                        continue; // Skip local subtitles that don't match the exact season and episode
                    }
                }

                string cleanSrtName = System.Text.RegularExpressions.Regex.Replace(srtName, @"[^a-z0-9]", "");
                
                if (cleanSrtName.Contains(cleanBaseTitle))
                {
                    // Calculate similarity score
                    int score = 100; // Base score for local matching
                    
                    var videoTags = SubtitleMatcher.ExtractReleaseTags(cleanOriginal);
                    var srtTags = SubtitleMatcher.ExtractReleaseTags(srtName);
                    
                    foreach (var tag in videoTags)
                    {
                        if (srtTags.Contains(tag))
                        {
                            score += 10;
                        }
                    }

                    var sub = new SubtitleData
                    {
                        Id = "local_" + Path.GetFileNameWithoutExtension(srtFile),
                        Type = "subtitle",
                        LocalFilePath = srtFile,
                        Attributes = new SubtitleAttributes
                        {
                            SubtitleId = "local_" + Path.GetFileNameWithoutExtension(srtFile),
                            Language = language,
                            Release = "[LOCAL] " + Path.GetFileNameWithoutExtension(srtFile),
                            DownloadCount = 0,
                            Ratings = 5.0f,
                            Format = "srt",
                            ReleaseMatchScore = score,
                            Files = new List<SubtitleFile>
                            {
                                new SubtitleFile
                                {
                                    FileId = srtFile.GetHashCode(),
                                    FileName = Path.GetFileName(srtFile)
                                }
                            }
                        }
                    };
                    
                    localSubs.Add(sub);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error searching local subtitles in {Path}", localPath);
        }

        return localSubs;
    }
}
