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
    private readonly SubDlService _subDl;
    private readonly ILogger<SubtitleDownloaderService> _logger;
    private readonly IConfiguration _config;

    public SubtitleDownloaderService(OpenSubtitlesService apiService, SubDlService subDl, ILogger<SubtitleDownloaderService> logger, IConfiguration config)
    {
        _apiService = apiService;
        _subDl = subDl;
        _logger = logger;
        _config = config;
        HearingImpairedPreference = ParseHearingImpairedPreference(config["OpenSubtitles:HearingImpaired"]);
    }

    /// <summary>How hearing-impaired subtitles are scored; starts from <c>OpenSubtitles:HearingImpaired</c> and the GUI can change it.</summary>
    public HearingImpairedPreference HearingImpairedPreference { get; set; }

    /// <summary>"Avoid" (default), "Neutral" or "Prefer", case ignored.</summary>
    public static HearingImpairedPreference ParseHearingImpairedPreference(string? value) =>
        Enum.TryParse<HearingImpairedPreference>(value?.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : HearingImpairedPreference.Avoid;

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

        var context = ResolveMediaContext(filePath);
        var mediaInfo = context.Info;
        string searchTitle = string.IsNullOrWhiteSpace(mediaInfo.Title)
            ? Path.GetFileNameWithoutExtension(filePath)
            : mediaInfo.Title;

        // 3. OpenSubtitles search (skipped when the hash search already failed: the API is down or the key is bad)
        if (!apiError)
        {
            if (mediaInfo.Season.HasValue && mediaInfo.Episode.HasValue)
            {
                var (episodeMatches, episodeApiError) = await SearchEpisodeAsync(context, searchTitle, language, videoFps);
                apiError |= episodeApiError;
                AddUniqueMatches(selectedSubtitles, episodeMatches);
            }
            else
            {
                var (movieMatches, movieApiError) = await SearchMovieAsync(context, searchTitle, language, videoFps);
                apiError |= movieApiError;
                AddUniqueMatches(selectedSubtitles, movieMatches);
            }
        }

        // 4. SubDL search, always (also when OpenSubtitles failed); results are ranked together with the others.
        // An error here also counts as an API error, so no .nosub marker is written on a failed run.
        if (_subDl.IsEnabled)
        {
            var (subDlMatches, subDlError) = await SearchSubDlAsync(context, searchTitle, language, videoFps);
            apiError |= subDlError;
            AddUniqueMatches(selectedSubtitles, subDlMatches);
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

    /// <summary>
    /// Episode search: by series + season/episode numbers, then by an "Title SxxEyy" query.
    /// When the file name has an episode title, results whose OpenSubtitles title is clearly different are treated as a
    /// numbering mismatch (e.g. DVD vs aired order, merged double episodes) and a search by episode title is tried instead.
    /// </summary>
    private async Task<(List<SubtitleData> Matches, bool ApiError)> SearchEpisodeAsync(MediaContext context, string searchTitle, string language, double videoFps)
    {
        var mediaInfo = context.Info;
        int season = mediaInfo.Season!.Value;
        int episode = mediaInfo.Episode!.Value;
        string episodeTitle = mediaInfo.EpisodeTitle ?? string.Empty;

        _logger.LogInformation("Searching by series name and episode to provide alternatives.");
        var seriesResult = await _apiService.SearchBySeriesAsync(searchTitle, season, episode, language);
        if (seriesResult == null)
        {
            return (new List<SubtitleData>(), true);
        }

        var matches = SubtitleMatcher.FindBestMatches(seriesResult, context.ReferenceName, 50, videoFps, mediaInfo, hearingImpaired: HearingImpairedPreference);
        _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from series search for {FileName}", matches.Count, seriesResult.Data?.Count ?? 0, context.ReferenceName);

        if (seriesResult.Data == null || !seriesResult.Data.Any())
        {
            string episodeQuery = $"{searchTitle} S{season:D2}E{episode:D2}";
            _logger.LogInformation("No series results returned; retrying search by episode query: {Query}", episodeQuery);
            var fallbackResult = await _apiService.SearchByNameAsync(episodeQuery, language);
            if (fallbackResult == null)
            {
                return (new List<SubtitleData>(), true);
            }

            matches = SubtitleMatcher.FindBestMatches(fallbackResult, context.ReferenceName, 50, videoFps, mediaInfo, hearingImpaired: HearingImpairedPreference);
            _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from episode fallback search for {FileName}", matches.Count, fallbackResult.Data?.Count ?? 0, context.ReferenceName);
        }

        if (string.IsNullOrEmpty(episodeTitle))
        {
            return (matches, false);
        }

        var comparisons = matches.Select(m => SubtitleMatcher.CompareEpisodeTitle(m, episodeTitle)).ToList();
        bool anyConfirmed = comparisons.Contains(EpisodeTitleComparison.Match);
        bool anyMismatch = comparisons.Contains(EpisodeTitleComparison.Mismatch);

        if (anyConfirmed)
        {
            // Keep confirmed and unknown results, drop the ones that belong to another episode
            return (matches.Where((m, i) => comparisons[i] != EpisodeTitleComparison.Mismatch).ToList(), false);
        }

        if (matches.Any() && !anyMismatch)
        {
            return (matches, false);
        }

        if (anyMismatch)
        {
            var otherTitles = matches.Select(m => m.Attributes.FeatureDetails?.Title).Where(t => !string.IsNullOrEmpty(t)).Distinct().Take(3);
            _logger.LogWarning(
                "Episode title mismatch for {FileName}: file says '{EpisodeTitle}', OpenSubtitles S{Season:D2}E{Episode:D2} is '{OtherTitles}'. Searching by episode title.",
                context.ReferenceName, episodeTitle, season, episode, string.Join("', '", otherTitles));
        }

        // List the whole season and pick the episode by title (OpenSubtitles may number it differently)
        const int maxPages = 3;
        for (int page = 1; page <= maxPages; page++)
        {
            var seasonResult = await _apiService.SearchBySeasonAsync(searchTitle, season, language, page);
            if (seasonResult == null)
            {
                return (matches, true);
            }

            var titleMatches = SubtitleMatcher.FindBestMatches(seasonResult, context.ReferenceName, 50, videoFps, mediaInfo, episodeMode: EpisodeMatchMode.ByTitle, hearingImpaired: HearingImpairedPreference);
            _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles by episode title in season search (page {Page}) for {FileName}", titleMatches.Count, seasonResult.Data?.Count ?? 0, page, context.ReferenceName);

            if (titleMatches.Any())
            {
                var found = titleMatches.First().Attributes.FeatureDetails;
                _logger.LogInformation("Episode '{EpisodeTitle}' is S{Season:D2}E{Episode:D2} on OpenSubtitles", episodeTitle, found?.SeasonNumber ?? season, found?.EpisodeNumber ?? 0);
                return (titleMatches, false);
            }

            if (page >= seasonResult.TotalPages)
            {
                break;
            }
        }

        // Nothing found by title: the file's episode title may simply be translated, so keep the number-based results
        if (matches.Any())
        {
            _logger.LogWarning("No results by episode title for {FileName}; keeping results matched by season/episode number", context.ReferenceName);
        }

        return (matches, false);
    }

    /// <summary>
    /// Resolves the movie through the /features endpoint (title, original title or any alternative title, plus year)
    /// and searches subtitles by its IMDb id. Returns an empty response when no feature matches.
    /// </summary>
    private async Task<SearchResponse?> SearchByFeatureLookupAsync(MediaTitleInfo mediaInfo, string searchTitle, string language)
    {
        var features = await _apiService.SearchFeaturesAsync(searchTitle, "movie");
        if (features == null)
        {
            return null;
        }

        var wanted = new[] { searchTitle, mediaInfo.AltTitle }
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => SubtitleMatcher.NormalizeAlphanumeric(t!))
            .ToHashSet();

        var best = features
            .Where(f => f.Attributes.ImdbId > 0)
            .Select(f => new
            {
                Feature = f,
                TitleMatch = new[] { f.Attributes.Title, f.Attributes.OriginalTitle }
                    .Concat(f.Attributes.TitleAka ?? new List<string>())
                    .Where(t => !string.IsNullOrWhiteSpace(t))
                    .Any(t => wanted.Contains(SubtitleMatcher.NormalizeAlphanumeric(t))),
                YearDiff = mediaInfo.Year.HasValue && f.Attributes.Year > 0 ? Math.Abs(f.Attributes.Year - mediaInfo.Year.Value) : (int?)null
            })
            .Where(x => x.TitleMatch && (x.YearDiff == null || x.YearDiff <= 1))
            .OrderBy(x => x.YearDiff ?? 99)
            .FirstOrDefault();

        if (best == null)
        {
            _logger.LogInformation("No feature matched '{Title}' ({Year})", searchTitle, mediaInfo.Year?.ToString() ?? "any");
            return new SearchResponse();
        }

        _logger.LogInformation("Feature lookup resolved '{Title}' to '{FeatureTitle}' ({Year}), IMDb tt{ImdbId:D7}",
            searchTitle, best.Feature.Attributes.OriginalTitle, best.Feature.Attributes.Year, best.Feature.Attributes.ImdbId);
        return await _apiService.SearchByImdbIdAsync(best.Feature.Attributes.ImdbId, language);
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

        // The /subtitles query misses titles with numbers ("Blade Runner 2049") and translated titles;
        // /features resolves them to an IMDb id that can be searched directly.
        attempts.Add(("feature lookup", () => SearchByFeatureLookupAsync(mediaInfo, searchTitle, language), false));
        attempts.Add(("movie title", () => _apiService.SearchByNameAsync(searchTitle, language, null, "movie"), true));
        attempts.Add(("title (any type)", () => _apiService.SearchByNameAsync(searchTitle, language), true));

        foreach (var attempt in attempts)
        {
            var result = await attempt.Search();
            if (result == null)
            {
                return (new List<SubtitleData>(), true);
            }

            var matches = SubtitleMatcher.FindBestMatches(result, context.ReferenceName, 50, videoFps, mediaInfo, attempt.RequireTitleMatch, hearingImpaired: HearingImpairedPreference);
            _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from {Search} search for {FileName}", matches.Count, result.Data?.Count ?? 0, attempt.Label, context.ReferenceName);

            if (matches.Any())
            {
                return (matches, false);
            }
        }

        return (new List<SubtitleData>(), false);
    }

    private async Task<(List<SubtitleData> Matches, bool ApiError)> SearchSubDlAsync(MediaContext context, string searchTitle, string language, double videoFps)
    {
        var mediaInfo = context.Info;
        bool isEpisode = mediaInfo.Season.HasValue && mediaInfo.Episode.HasValue;
        int? imdbId = isEpisode ? null : context.ImdbId;

        var result = await _subDl.SearchAsync(searchTitle, language, mediaInfo.Year, imdbId, mediaInfo.Season, mediaInfo.Episode);
        if (result == null)
        {
            return (new List<SubtitleData>(), true);
        }

        // A search by IMDb id is already precise, so the title does not have to appear in the result
        var matches = SubtitleMatcher.FindBestMatches(result, context.ReferenceName, 50, videoFps, mediaInfo, requireTitleMatch: !imdbId.HasValue, hearingImpaired: HearingImpairedPreference);
        _logger.LogInformation("Matched {MatchedCount}/{RawCount} subtitles from SubDL search for {FileName}", matches.Count, result.Data?.Count ?? 0, context.ReferenceName);
        return (matches, false);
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
            string langCode = !string.IsNullOrWhiteSpace(sub.Attributes.Language) ? sub.Attributes.Language : language;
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
            else if (!string.IsNullOrEmpty(sub.DownloadUrl))
            {
                _logger.LogInformation("Downloading SubDL subtitle {Index}/{Total}: {SubtitleName}", i + 1, subtitlesToDownload.Count, sub.Attributes.Release);
                var details = sub.Attributes.FeatureDetails;
                if (await _subDl.DownloadAsync(sub.DownloadUrl, targetPath, details?.SeasonNumber, details?.EpisodeNumber))
                {
                    _logger.LogInformation("Successfully downloaded SubDL subtitle '{Release}' to '{LocalName}'", sub.Attributes.Release, Path.GetFileName(targetPath));
                    anyDownloaded = true;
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
                        Provider = "Local",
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
