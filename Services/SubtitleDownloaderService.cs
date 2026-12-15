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
            var context = ResolveMediaContext(filePath);
            var mediaInfo = context.Info;
            string referenceName = context.ReferenceName;
            string searchTitle = string.IsNullOrWhiteSpace(mediaInfo.Title)
                ? Path.GetFileNameWithoutExtension(filePath)
                : mediaInfo.Title;

            if (mediaInfo.Season.HasValue && mediaInfo.Episode.HasValue)
            {
                _logger.LogInformation("Searching by series name and episode to provide alternatives.");
                var seriesResult = await _apiService.SearchBySeriesAsync(searchTitle, mediaInfo.Season.Value, mediaInfo.Episode.Value, language);

                if (seriesResult == null)
                {
                    apiError = true;
                }
                else
                {
                    var seriesMatches = SubtitleMatcher.FindBestMatches(seriesResult, referenceName, 50, videoFps, mediaInfo);
                    _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from series search for {FileName}", seriesMatches.Count, seriesResult.Data?.Count ?? 0, referenceName);
                    AddUniqueMatches(selectedSubtitles, seriesMatches);

                    if (seriesResult.Data == null || !seriesResult.Data.Any())
                    {
                        string episodeQuery = $"{searchTitle} S{mediaInfo.Season.Value:D2}E{mediaInfo.Episode.Value:D2}";
                        _logger.LogInformation("No series results returned; retrying search by episode query: {Query}", episodeQuery);
                        var fallbackResult = await _apiService.SearchByNameAsync(episodeQuery, language);

                        if (fallbackResult == null)
                        {
                            apiError = true;
                        }
                        else
                        {
                            var fallbackMatches = SubtitleMatcher.FindBestMatches(fallbackResult, referenceName, 50, videoFps, mediaInfo);
                            _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from episode fallback search for {FileName}", fallbackMatches.Count, fallbackResult.Data?.Count ?? 0, referenceName);
                            AddUniqueMatches(selectedSubtitles, fallbackMatches);
                        }
                    }
                }
            }
            else
            {
                var (movieMatches, movieApiError) = await SearchMovieAsync(context, searchTitle, language, videoFps);
                apiError |= movieApiError;
                AddUniqueMatches(selectedSubtitles, movieMatches);
            }
        }

        // Keep hash matches at the top, followed by other matches (including local) sorted by score
        var hashMatches = selectedSubtitles.Where(s => s.Attributes.MoviehashMatch).ToList();
        var otherMatches = SubtitleMatcher.SortByRank(
            selectedSubtitles.Where(s => !s.Attributes.MoviehashMatch)
        ).ToList();

        var finalList = new List<SubtitleData>();
        finalList.AddRange(hashMatches);
        finalList.AddRange(otherMatches);

        return (finalList, apiError);
    }

    private sealed record MediaContext(MediaTitleInfo Info, string ReferenceName, int? ImdbId);

    /// <summary>
    /// Works out what the video is. Episodes always use the file name. For movies, the parent folder is used
    /// when the file name has no year but the folder does and both names agree on the title
    /// (e.g. "Inception (2010)/Inception.mkv" or "Inception.2010.1080p.BluRay-GRP/grp-inception-1080p.mkv").
    /// </summary>
    private MediaContext ResolveMediaContext(string filePath)
    {
        string fileName = Path.GetFileName(filePath);
        string folderName = Path.GetFileName(Path.GetDirectoryName(filePath) ?? string.Empty);
        var fileInfo = SubtitleMatcher.ParseMediaInfo(fileName);

        bool isEpisode = fileInfo.Season.HasValue && fileInfo.Episode.HasValue;
        if (isEpisode)
        {
            return new MediaContext(fileInfo, fileName, null);
        }

        int? imdbId = SubtitleMatcher.ExtractImdbId(fileName) ?? SubtitleMatcher.ExtractImdbId(folderName);

        if (!fileInfo.Year.HasValue && !string.IsNullOrWhiteSpace(folderName))
        {
            var folderInfo = SubtitleMatcher.ParseMediaInfo(folderName);
            string cleanFileTitle = SubtitleMatcher.NormalizeAlphanumeric(fileInfo.Title);
            string cleanFolderTitle = SubtitleMatcher.NormalizeAlphanumeric(folderInfo.Title);

            bool titlesAgree = cleanFolderTitle.Length > 0 &&
                (cleanFileTitle.Length == 0 ||
                 cleanFileTitle.Contains(cleanFolderTitle, StringComparison.Ordinal) ||
                 cleanFolderTitle.Contains(cleanFileTitle, StringComparison.Ordinal));

            if (folderInfo.Year.HasValue && !folderInfo.Season.HasValue && titlesAgree)
            {
                _logger.LogInformation("Using folder name for movie info: {Title} ({Year})", folderInfo.Title, folderInfo.Year);

                // Keep release tags from the file when it has any; otherwise read them from the folder name.
                string referenceName = SubtitleMatcher.ExtractReleaseTags(fileName).Any() ? fileName : folderName;
                return new MediaContext(folderInfo, referenceName, imdbId);
            }
        }

        return new MediaContext(fileInfo, fileName, imdbId);
    }

    /// <summary>
    /// Runs progressively broader movie searches and stops at the first one that yields matching subtitles:
    /// IMDb id → title + year (movies only) → title (movies only) → title (any type).
    /// </summary>
    private async Task<(List<SubtitleData> Matches, bool ApiError)> SearchMovieAsync(MediaContext context, string searchTitle, string language, double videoFps)
    {
        var mediaInfo = context.Info;
        var attempts = new List<(string Label, Func<Task<SearchResponse?>> Search, bool RequireTitleMatch)>();

        if (context.ImdbId.HasValue)
        {
            int imdbId = context.ImdbId.Value;
            attempts.Add(("IMDb id", () => _apiService.SearchByImdbIdAsync(imdbId, language), false));
        }

        if (mediaInfo.Year.HasValue)
        {
            attempts.Add(("movie title + year", () => _apiService.SearchByNameAsync(searchTitle, language, mediaInfo.Year, "movie"), true));
        }

        attempts.Add(("movie title", () => _apiService.SearchByNameAsync(searchTitle, language, null, "movie"), true));
        attempts.Add(("title (any type)", () => _apiService.SearchByNameAsync(searchTitle, language), true));

        foreach (var attempt in attempts)
        {
            var result = await attempt.Search();
            if (result == null)
            {
                return (new List<SubtitleData>(), true);
            }

            var matches = SubtitleMatcher.FindBestMatches(result, context.ReferenceName, 50, videoFps, mediaInfo, attempt.RequireTitleMatch);
            _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from {Search} search for {FileName}", matches.Count, result.Data?.Count ?? 0, attempt.Label, context.ReferenceName);

            if (matches.Any())
            {
                return (matches, false);
            }
        }

        return (new List<SubtitleData>(), false);
    }

    private static void AddUniqueMatches(List<SubtitleData> target, IEnumerable<SubtitleData> candidates)
    {
        var existingIds = new HashSet<string>(target.Select(s => s.Attributes.SubtitleId));
        foreach (var match in candidates)
        {
            if (existingIds.Add(match.Attributes.SubtitleId))
            {
                target.Add(match);
            }
        }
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

    /// <summary>Path of the main subtitle file for a video: "&lt;video&gt;.&lt;lang&gt;.srt".</summary>
    public static string GetSubtitlePath(string videoPath, string language) =>
        Path.Combine(Path.GetDirectoryName(videoPath) ?? "", Path.GetFileNameWithoutExtension(videoPath) + $".{language}.srt");

    /// <summary>Path of the marker written when no subtitle was found: "&lt;video&gt;.&lt;lang&gt;.nosub".</summary>
    public static string GetNoSubMarkerPath(string videoPath, string language) =>
        Path.Combine(Path.GetDirectoryName(videoPath) ?? "", Path.GetFileNameWithoutExtension(videoPath) + $".{language}.nosub");

    public static bool HasNoSubMarker(string videoPath, string language) => File.Exists(GetNoSubMarkerPath(videoPath, language));

    /// <summary>Records that no subtitle exists for this video and language, so later runs skip the API call.</summary>
    public void MarkNoSubtitles(string videoPath, string language)
    {
        try
        {
            File.WriteAllText(GetNoSubMarkerPath(videoPath, language), "No subtitles found on " + DateTime.UtcNow.ToString("O"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not write .nosub marker for {File}", Path.GetFileName(videoPath));
        }
    }

    /// <summary>Removes the .nosub marker of a video for one language so it is searched again. Returns true if a marker was removed.</summary>
    public bool ClearNoSubMarker(string videoPath, string language)
    {
        string marker = GetNoSubMarkerPath(videoPath, language);
        if (!File.Exists(marker)) return false;

        File.Delete(marker);
        _logger.LogInformation("Deleted nosub marker file: {File}", marker);
        return true;
    }

    // Preserved for automatic CLI mode
    public async Task RunAsync(string filePath, string language)
    {
        if (!File.Exists(filePath))
        {
            _logger.LogError("File does not exist: {FilePath}", filePath);
            return;
        }

        if (File.Exists(GetSubtitlePath(filePath, language)))
        {
            _logger.LogInformation("Skipping: Subtitle already exists for {File}", Path.GetFileName(filePath));
            return;
        }

        if (HasNoSubMarker(filePath, language))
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
                MarkNoSubtitles(filePath, language);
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
        string cleanBaseTitle = System.Text.RegularExpressions.Regex.Replace(baseTitle, @"[^\p{L}\p{N}]", "");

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

                string cleanSrtName = System.Text.RegularExpressions.Regex.Replace(srtName, @"[^\p{L}\p{N}]", "");
                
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
