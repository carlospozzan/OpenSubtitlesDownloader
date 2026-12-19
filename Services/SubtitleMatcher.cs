using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenSubtitlesDownloader.Models;

namespace OpenSubtitlesDownloader.Services;

/// <param name="EpisodeTitle">Episode title written after SxxEyy in the file name, when present (e.g. "The Chair Model").</param>
/// <param name="AltTitle">Alternative title given in square brackets (e.g. "Spirited Away [A Viagem de Chihiro]").</param>
public record MediaTitleInfo(string Title, int? Year, int? Season, int? Episode, string? EpisodeTitle = null, string? AltTitle = null);

public enum EpisodeTitleComparison
{
    Unknown,
    Match,
    Mismatch
}

public enum EpisodeMatchMode
{
    /// <summary>Accept results with the same season/episode numbers.</summary>
    ByNumber,
    /// <summary>Accept results whose episode title matches, whatever their numbers (for releases numbered differently from OpenSubtitles).</summary>
    ByTitle
}

/// <summary>How hearing-impaired (HI/SDH) subtitles are scored.</summary>
public enum HearingImpairedPreference
{
    Avoid,
    Neutral,
    Prefer
}

public static class SubtitleMatcher
{
    private static readonly Regex MediaExtensionRegex = new(
        @"\.(?:mkv|mp4|avi|mov|wmv|m4v|flv|webm|ts|mpg|mpeg|divx|ogm|srt|sub|ass|ssa|vtt)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SeasonEpisodeRegex = new(
        @"(?<![a-z])s([0-9]{1,2})[\s.\-_]?e([0-9]{1,2})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AltSeasonEpisodeRegex = new(
        @"(?:\b|[\.\-_(\[])([0-9]{1,2})x([0-9]{1,2})(?:\b|[\.\-_)\]])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ImdbIdRegex = new(
        @"(?<![a-z0-9])tt([0-9]{7,8})(?![0-9])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // "{imdb-tt1375666}", "[imdbid-tt1375666]", "(tt1375666)" or a bare "tt1375666"
    private static readonly Regex ImdbTagRegex = new(
        @"[\{\[\(]?\s*(?:imdb(?:id)?\s*[-=:]?\s*)?(?<![a-z0-9])tt[0-9]{7,8}(?![0-9])\s*[\}\]\)]?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex BracketedYearRegex = new(
        @"[\(\[]\s*((?:19|20)[0-9]{2})\s*[\)\]]",
        RegexOptions.Compiled);

    private static readonly Regex BareYearRegex = new(
        @"(?:^|[\s\.\-_])((?:19|20)[0-9]{2})(?=$|[\s\.\-_(\[])",
        RegexOptions.Compiled);

    private static readonly Regex ReleaseTagCutoffRegex = new(
        @"(?<=[\s\.\-_(\[])(?:2160p|1080p|720p|480p|4k|uhd|bluray|blu-ray|bdrip|brrip|web-dl|webdl|webrip|hdtv|dvdrip|hdrip|remux|x264|x265|h\.?264|h\.?265|hevc|10bit|web(?=[\s\.\-_)\]]+(?:2160p|1080p|720p|480p|x264|x265|h\.?264|h\.?265|hevc|aac|ddp)))(?=$|[\s\.\-_)\]])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private enum ReleaseSource
    {
        Unknown,
        BluRay,
        Web,
        Hdtv,
        DvdRip
    }

    private enum ReleaseCodec
    {
        Unknown,
        X265,
        X264,
        Xvid
    }

    private enum ReleaseResolution
    {
        Unknown,
        Uhd2160p,
        Fhd1080p,
        Hd720p,
        Sd480p
    }

    // Sets, because a subtitle often lists several releases ("WEB-DL / BluRay", one file per release)
    private sealed record ReleaseProfile(
        HashSet<ReleaseSource> Sources,
        HashSet<ReleaseCodec> Codecs,
        HashSet<ReleaseResolution> Resolutions,
        string? ReleaseGroup,
        HashSet<string> ExtraTags);

    private static readonly Regex BluRayRegex = new(@"(?<![a-z0-9])(?:bluray|blu-ray|bdrip|brrip|bdremux|remux)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex WebRegex = new(@"(?<![a-z0-9])(?:web-dl|webdl|webrip|web)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex HdtvRegex = new(@"(?<![a-z0-9])(?:hdtv|pdtv|dsr)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DvdRipRegex = new(@"(?<![a-z0-9])(?:dvdrip|dvd)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex X265Regex = new(@"(?<![a-z0-9])(?:x265|h\.?265|hevc)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex X264Regex = new(@"(?<![a-z0-9])(?:x264|h\.?264|avc)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex XvidRegex = new(@"(?<![a-z0-9])(?:xvid|divx)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Uhd2160Regex = new(@"(?<![a-z0-9])(?:2160p|4k|uhd)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Fhd1080Regex = new(@"(?<![a-z0-9])(?:1080p|1080i)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Hd720Regex = new(@"(?<![a-z0-9])720p(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Sd480Regex = new(@"(?<![a-z0-9])480p(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TrailingDashGroupRegex = new(@"-(?<grp>[a-z0-9]{2,15})[\)\]\s]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TrailingParenGroupRegex = new(@"[\(\[]([^()\[\]]+)[\)\]]\s*$", RegexOptions.Compiled);

    private static readonly string[] ExtraReleaseTags =
    {
        "10bit", "aac", "dts", "ac3", "ddp", "eac3", "atmos", "truehd",
        "amzn", "nf", "dsnp", "hmax", "atvp", "hulu",
        "proper", "repack", "extended", "unrated", "remastered", "yify", "yts", "eztv", "rarbg"
    };

    // Streaming services: different ones can differ in the opening logos, so a mismatch costs a little
    private static readonly HashSet<string> StreamingServiceTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "amzn", "nf", "dsnp", "hmax", "atvp", "hulu"
    };

    // Trailing "(US)", "(UK)"... after a show name: kept for the API query but ignored when comparing titles
    private static readonly Regex CountrySuffixRegex = new(@"\s*\((?:[A-Z]{2})\)\s*$", RegexOptions.Compiled);

    // Multi-episode continuation after SxxEyy: "-E02", "E02", "-03"
    private static readonly Regex MultiEpisodeContinuationRegex = new(@"^(?:[\s.\-_]*e?[0-9]{1,2}(?![0-9a-z]))+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GenericEpisodeTitleRegex = new(@"^(?:episode|ep|capitulo|capítulo|episodio|episódio)\s*#?\s*[0-9.\s]*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> TitleStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "and", "of", "part", "pt", "o", "a", "os", "as", "de", "do", "da", "e"
    };

    private static readonly HashSet<string> NonTitleTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "proper", "repack", "real", "rerip", "internal", "extended", "unrated", "remastered", "uncut", "directors", "cut",
        "dubbed", "subbed", "multi", "dual", "audio", "complete", "final", "read", "nfo", "ws", "fs", "limited"
    };

    private static readonly HashSet<string> NonGroupTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "2160p", "1080p", "1080i", "720p", "480p", "4k", "uhd",
        "bluray", "blu-ray", "bdrip", "brrip", "bdremux", "remux",
        "web", "web-dl", "webdl", "webrip", "hdtv", "pdtv", "dsr", "dvdrip", "dvd",
        "x264", "x265", "h264", "h265", "hevc", "avc", "xvid", "divx",
        "10bit", "8bit", "hdr", "hdr10", "dv", "aac", "ac3", "dts", "ddp", "eac3", "atmos", "truehd",
        "proper", "repack", "extended", "unrated", "remastered", "internal",
        "amzn", "nf", "dsnp", "hmax", "atvp", "hulu", "eng", "pt", "pt-br", "br", "sub", "subs"
    };

    /// <param name="mediaInfoOverride">Media info to use instead of parsing <paramref name="originalFilename"/> (e.g. when it came from the parent folder).</param>
    /// <param name="requireTitleMatch">False when the search was already precise (e.g. by IMDb id), so the title does not have to appear in the result.</param>
    public static List<SubtitleData> FindBestMatches(
        SearchResponse? searchResponse,
        string originalFilename,
        int count = 50,
        double videoFps = 0,
        MediaTitleInfo? mediaInfoOverride = null,
        bool requireTitleMatch = true,
        EpisodeMatchMode episodeMode = EpisodeMatchMode.ByNumber,
        HearingImpairedPreference hearingImpaired = HearingImpairedPreference.Avoid)
    {
        if (searchResponse == null || searchResponse.Data == null || !searchResponse.Data.Any())
            return new List<SubtitleData>();

        var mediaInfo = mediaInfoOverride ?? ParseMediaInfo(originalFilename);
        string cleanBaseTitle = NormalizeTitleForMatch(mediaInfo.Title);
        string cleanAltTitle = NormalizeTitleForMatch(mediaInfo.AltTitle ?? string.Empty);
        var videoProfile = ParseReleaseProfile(originalFilename, mediaInfo.Title);
        bool isEpisode = mediaInfo.Season.HasValue && mediaInfo.Episode.HasValue;

        var scoredData = new List<SubtitleData>();

        foreach (var sub in searchResponse.Data)
        {
            if (requireTitleMatch && !MatchesTitle(sub, cleanBaseTitle) && !(cleanAltTitle.Length > 0 && MatchesTitle(sub, cleanAltTitle)))
                continue;

            if (isEpisode)
            {
                bool accepted = episodeMode == EpisodeMatchMode.ByTitle
                    ? CompareEpisodeTitle(sub, mediaInfo.EpisodeTitle) == EpisodeTitleComparison.Match
                    : MatchesTvEpisode(sub, mediaInfo.Season!.Value, mediaInfo.Episode!.Value);

                if (!accepted)
                    continue;
            }

            // A movie file should never get subtitles for a TV episode that happens to share words with its title
            if (!isEpisode && string.Equals(sub.Attributes.FeatureDetails?.FeatureType, "Episode", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            sub.Attributes.ReleaseMatchScore = CalculateScore(sub, mediaInfo, videoProfile, videoFps, hearingImpaired);
            scoredData.Add(sub);
        }

        return SortByRank(scoredData).Take(count).ToList();
    }

    public static IOrderedEnumerable<SubtitleData> SortByRank(IEnumerable<SubtitleData> subtitles)
    {
        return subtitles
            .OrderByDescending(s => s.Attributes.ReleaseMatchScore)
            .ThenByDescending(s => s.Attributes.NewDownloadCount)
            .ThenByDescending(s => s.Attributes.DownloadCount)
            .ThenByDescending(s => s.Attributes.Ratings);
    }

    private static bool MatchesTitle(SubtitleData sub, string cleanBaseTitle)
    {
        if (string.IsNullOrEmpty(cleanBaseTitle))
            return true;

        var candidates = new List<string?>
        {
            sub.Attributes.Release,
            sub.Attributes.FeatureDetails?.ParentTitle,
            sub.Attributes.FeatureDetails?.Title,
            sub.Attributes.FeatureDetails?.MovieName
        };

        foreach (var file in sub.Attributes.Files)
        {
            candidates.Add(file.FileName);
        }

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) &&
                NormalizeAlphanumeric(candidate).Contains(cleanBaseTitle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        // The file name may carry extra words after the title (e.g. "Avengers Endgame Directors Cut"),
        // so also accept when the official feature title is fully contained in the file title.
        // Short titles are excluded to avoid matching "It" or "Up" inside unrelated names.
        var featureTitles = new[]
        {
            sub.Attributes.FeatureDetails?.Title,
            sub.Attributes.FeatureDetails?.MovieName,
            sub.Attributes.FeatureDetails?.ParentTitle
        };

        foreach (var featureTitle in featureTitles)
        {
            if (string.IsNullOrWhiteSpace(featureTitle))
                continue;

            string cleanFeature = NormalizeTitleForMatch(featureTitle);
            if (cleanFeature.Length >= 5 && cleanBaseTitle.Contains(cleanFeature, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesTvEpisode(SubtitleData sub, int season, int episode)
    {
        var details = sub.Attributes.FeatureDetails;
        if (details != null && details.SeasonNumber.HasValue && details.EpisodeNumber.HasValue)
        {
            return details.SeasonNumber.Value == season && details.EpisodeNumber.Value == episode;
        }

        var releaseInfo = ParseTvShowInfo(sub.Attributes.Release ?? string.Empty);
        if (releaseInfo.HasValue && releaseInfo.Value.Season == season && releaseInfo.Value.Episode == episode)
            return true;

        foreach (var file in sub.Attributes.Files)
        {
            var fileInfo = ParseTvShowInfo(file.FileName ?? string.Empty);
            if (fileInfo.HasValue && fileInfo.Value.Season == season && fileInfo.Value.Episode == episode)
                return true;
        }

        return false;
    }

    // Weights. Timing depends on the cut (source, release group) and on the frame rate, not on the
    // resolution or codec, which only hint at "same encode" and so weigh little.
    private const int SourceMatchBonus = 25;
    private const int SourceMismatchPenalty = -10;           // BluRay vs WEB: often only the studio logos differ
    private const int BroadcastSourceMismatchPenalty = -20;  // HDTV/DVD vs anything else: recaps, ad breaks, PAL speed-up
    private const int ResolutionMatchBonus = 5;
    private const int CodecMatchBonus = 5;
    private const int ReleaseGroupMatchBonus = 35;
    private const int ExtraTagMatchBonus = 5;
    private const int StreamingServiceMismatchPenalty = -3;
    private const int FpsMatchBonus = 30;
    private const int FpsMismatchPenalty = -25;
    private const double FpsMatchTolerance = 0.01;           // 23.976 vs 24 drifts ~1 s every 17 min: not a match
    private const double FpsMismatchThreshold = 0.1;         // between the two: uploaders often round, so 0
    private const int MaxPopularityBonus = 10;
    private const int HearingImpairedPoints = 5;

    private static int CalculateScore(SubtitleData sub, MediaTitleInfo videoInfo, ReleaseProfile videoProfile, double videoFps,
        HearingImpairedPreference hearingImpaired = HearingImpairedPreference.Avoid)
    {
        int score = 0;
        var attrs = sub.Attributes;

        // Release name and file names describe the release; comments may say "not for WEB" or "resynced from BluRay",
        // so they count only for the release group
        string releaseText = string.Join(" ",
            attrs.Release ?? string.Empty,
            string.Join(" ", attrs.Files.Select(f => f.FileName)));
        string groupText = string.Join(" ", releaseText, attrs.Comments ?? string.Empty);

        var subProfile = ParseReleaseProfile(releaseText, videoInfo.Title);

        // Source match (BluRay vs WEB vs HDTV strongly affects cut timing); any of the subtitle's sources may match
        if (videoProfile.Sources.Count > 0 && subProfile.Sources.Count > 0)
        {
            if (videoProfile.Sources.Overlaps(subProfile.Sources))
            {
                score += SourceMatchBonus;
            }
            else
            {
                bool broadcast = videoProfile.Sources.Concat(subProfile.Sources)
                    .Any(s => s is ReleaseSource.Hdtv or ReleaseSource.DvdRip);
                score += broadcast ? BroadcastSourceMismatchPenalty : SourceMismatchPenalty;
            }
        }

        // Resolution and codec: only a hint that it is the same encode
        if (videoProfile.Resolutions.Overlaps(subProfile.Resolutions))
        {
            score += ResolutionMatchBonus;
        }

        if (videoProfile.Codecs.Overlaps(subProfile.Codecs))
        {
            score += CodecMatchBonus;
        }

        // Release group match (e.g., LION, CtrlHD, r00t, ASAP): the same group almost always means the same file
        if (!string.IsNullOrEmpty(videoProfile.ReleaseGroup) &&
            Regex.IsMatch(groupText, $@"(?<![a-z0-9]){Regex.Escape(videoProfile.ReleaseGroup)}(?![a-z0-9])", RegexOptions.IgnoreCase))
        {
            score += ReleaseGroupMatchBonus;
        }

        // Secondary audio/edition/streaming tags
        foreach (var tag in videoProfile.ExtraTags)
        {
            if (subProfile.ExtraTags.Contains(tag))
            {
                score += ExtraTagMatchBonus;
            }
        }

        // Different streaming services (AMZN vs NF) can differ in the opening logos
        var videoServices = videoProfile.ExtraTags.Where(StreamingServiceTags.Contains).ToList();
        var subServices = subProfile.ExtraTags.Where(StreamingServiceTags.Contains).ToList();
        if (videoServices.Count > 0 && subServices.Count > 0 && !videoServices.Intersect(subServices, StringComparer.OrdinalIgnoreCase).Any())
        {
            score += StreamingServiceMismatchPenalty;
        }

        // Framerate match or explicit mismatch
        if (videoFps > 0 && attrs.Fps > 0)
        {
            double diff = Math.Abs(videoFps - attrs.Fps);
            if (diff < FpsMatchTolerance)
            {
                score += FpsMatchBonus;
            }
            else if (diff >= FpsMismatchThreshold)
            {
                score += FpsMismatchPenalty;
            }
        }

        // Episode title confirmation (catches releases numbered differently from OpenSubtitles)
        if (videoInfo.Season.HasValue)
        {
            var titleComparison = CompareEpisodeTitle(sub, videoInfo.EpisodeTitle);
            if (titleComparison == EpisodeTitleComparison.Match) score += 20;
            else if (titleComparison == EpisodeTitleComparison.Mismatch) score -= 40;
        }

        // Movie year confirmation
        if (!videoInfo.Season.HasValue && videoInfo.Year.HasValue && attrs.FeatureDetails?.Year > 0)
        {
            int yearDiff = Math.Abs(videoInfo.Year.Value - attrs.FeatureDetails.Year);
            if (yearDiff == 0)
            {
                score += 15;
            }
            else if (yearDiff > 1)
            {
                score -= 30;
            }
        }

        // Quality & translation flags
        if (attrs.ForeignPartsOnly)
        {
            score -= 50;
        }

        if (attrs.MachineTranslated || attrs.AiTranslated)
        {
            score -= 25;
        }

        if (attrs.HearingImpaired)
        {
            score += hearingImpaired switch
            {
                HearingImpairedPreference.Avoid => -HearingImpairedPoints,
                HearingImpairedPreference.Prefer => HearingImpairedPoints,
                _ => 0
            };
        }

        if (attrs.FromTrusted)
        {
            score += 5;
        }

        // Popularity: a much-downloaded subtitle has been tested by more people (10 → 2, 1000 → 6, 100000 → 10)
        if (attrs.DownloadCount > 1)
        {
            score += (int)Math.Min(MaxPopularityBonus, Math.Round(Math.Log10(attrs.DownloadCount) * 2));
        }

        return score;
    }

    private static ReleaseProfile ParseReleaseProfile(string text, string? titleToIgnore = null)
    {
        string scanText = text;
        if (!string.IsNullOrWhiteSpace(titleToIgnore))
        {
            string escapedTokens = Regex.Escape(titleToIgnore.Trim()).Replace(@"\ ", @"[\s._-]+");
            scanText = Regex.Replace(text, escapedTokens, " ", RegexOptions.IgnoreCase);
        }

        var sources = new HashSet<ReleaseSource>();
        if (BluRayRegex.IsMatch(scanText)) sources.Add(ReleaseSource.BluRay);
        if (WebRegex.IsMatch(scanText)) sources.Add(ReleaseSource.Web);
        if (HdtvRegex.IsMatch(scanText)) sources.Add(ReleaseSource.Hdtv);
        if (DvdRipRegex.IsMatch(scanText)) sources.Add(ReleaseSource.DvdRip);

        var codecs = new HashSet<ReleaseCodec>();
        if (X265Regex.IsMatch(scanText)) codecs.Add(ReleaseCodec.X265);
        if (X264Regex.IsMatch(scanText)) codecs.Add(ReleaseCodec.X264);
        if (XvidRegex.IsMatch(scanText)) codecs.Add(ReleaseCodec.Xvid);

        var resolutions = new HashSet<ReleaseResolution>();
        if (Uhd2160Regex.IsMatch(scanText)) resolutions.Add(ReleaseResolution.Uhd2160p);
        if (Fhd1080Regex.IsMatch(scanText)) resolutions.Add(ReleaseResolution.Fhd1080p);
        if (Hd720Regex.IsMatch(scanText)) resolutions.Add(ReleaseResolution.Hd720p);
        if (Sd480Regex.IsMatch(scanText)) resolutions.Add(ReleaseResolution.Sd480p);

        var extraTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in ExtraReleaseTags)
        {
            string boundaryAfter = tag is "aac" or "ddp" or "dts" or "ac3" or "eac3" ? @"(?![a-z])" : @"(?![a-z0-9])";
            if (Regex.IsMatch(scanText, $@"(?<![a-z0-9]){Regex.Escape(tag)}{boundaryAfter}", RegexOptions.IgnoreCase))
            {
                extraTags.Add(tag);
            }
        }

        return new ReleaseProfile(sources, codecs, resolutions, ExtractReleaseGroup(text), extraTags);
    }

    private static string? ExtractReleaseGroup(string filename)
    {
        if (string.IsNullOrWhiteSpace(filename))
            return null;

        string trimmed = MediaExtensionRegex.Replace(filename.Trim(), string.Empty);

        var dashMatch = TrailingDashGroupRegex.Match(trimmed);
        if (dashMatch.Success)
        {
            string grp = dashMatch.Groups["grp"].Value;
            if (IsValidReleaseGroup(grp))
                return grp.ToLowerInvariant();
        }

        var parenMatch = TrailingParenGroupRegex.Match(trimmed);
        if (parenMatch.Success)
        {
            var tokens = parenMatch.Groups[1].Value.Split(new[] { ' ', '.', '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 2)
            {
                string lastToken = tokens[^1].Trim('-');
                if (IsValidReleaseGroup(lastToken))
                    return lastToken.ToLowerInvariant();
            }
        }

        return null;
    }

    private static bool IsValidReleaseGroup(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 2 || token.Length > 15)
            return false;

        if (NonGroupTokens.Contains(token))
            return false;

        return token.Any(char.IsLetter) && !SeasonEpisodeRegex.IsMatch(token);
    }

    /// <summary>
    /// Lowercases, removes accents ("Amélie" == "Amelie"), treats "&amp;" as "and" and drops every non-alphanumeric character.
    /// </summary>
    public static string NormalizeAlphanumeric(string text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string decomposed = text.ToLowerInvariant().Replace("&", " and ").Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Extracts an IMDb id (e.g. "tt1375666" or "{imdb-tt1375666}" as written by Radarr/Plex) from a file or folder name.
    /// </summary>
    public static int? ExtractImdbId(string text)
    {
        if (string.IsNullOrEmpty(text))
            return null;

        var match = ImdbIdRegex.Match(text);
        if (match.Success && int.TryParse(match.Groups[1].Value, out int id) && id > 0)
        {
            return id;
        }

        return null;
    }

    public static (int Season, int Episode)? ParseTvShowInfo(string filename)
    {
        var matchSe = SeasonEpisodeRegex.Match(filename);
        if (matchSe.Success &&
            int.TryParse(matchSe.Groups[1].Value, out int s) &&
            int.TryParse(matchSe.Groups[2].Value, out int e))
        {
            return (s, e);
        }

        var matchX = AltSeasonEpisodeRegex.Match(filename);
        if (matchX.Success &&
            int.TryParse(matchX.Groups[1].Value, out int sx) &&
            int.TryParse(matchX.Groups[2].Value, out int ex) &&
            sx > 0 && sx < 100 && ex > 0 && ex < 100)
        {
            return (sx, ex);
        }

        return null;
    }

    public static MediaTitleInfo ParseMediaInfo(string filename)
    {
        if (string.IsNullOrWhiteSpace(filename))
            return new MediaTitleInfo(string.Empty, null, null, null);

        string candidate = MediaExtensionRegex.Replace(filename.Trim(), string.Empty);
        candidate = ImdbTagRegex.Replace(candidate, " ").Trim();

        int? season = null;
        int? episode = null;
        string? episodeTitle = null;

        var tvMatch = SeasonEpisodeRegex.Match(candidate);
        if (tvMatch.Success &&
            int.TryParse(tvMatch.Groups[1].Value, out int s) &&
            int.TryParse(tvMatch.Groups[2].Value, out int e))
        {
            season = s;
            episode = e;
            episodeTitle = ExtractEpisodeTitle(candidate.Substring(tvMatch.Index + tvMatch.Length));
            candidate = candidate.Substring(0, tvMatch.Index);
        }
        else
        {
            var altTvMatch = AltSeasonEpisodeRegex.Match(candidate);
            if (altTvMatch.Success &&
                int.TryParse(altTvMatch.Groups[1].Value, out int sx) &&
                int.TryParse(altTvMatch.Groups[2].Value, out int ex) &&
                sx > 0 && sx < 100 && ex > 0 && ex < 100)
            {
                season = sx;
                episode = ex;
                episodeTitle = ExtractEpisodeTitle(candidate.Substring(altTvMatch.Index + altTvMatch.Length));
                candidate = candidate.Substring(0, altTvMatch.Index);
            }
        }

        int? year = null;
        int maxValidYear = DateTime.UtcNow.Year + 2;
        var yearInfo = FindReleaseYear(candidate, maxValidYear);
        if (yearInfo.HasValue)
        {
            year = yearInfo.Value.Year;
            candidate = candidate.Substring(0, yearInfo.Value.CutIndex);
        }

        var tagMatch = ReleaseTagCutoffRegex.Match(candidate);
        if (tagMatch.Success && tagMatch.Index > 0 && !string.IsNullOrWhiteSpace(CleanTitle(candidate.Substring(0, tagMatch.Index))))
        {
            candidate = candidate.Substring(0, tagMatch.Index);
        }

        // "Spirited.Away.[A.Viagem.de.Chihiro]" -> title "Spirited Away", alternative title "A Viagem de Chihiro"
        string? altTitle = null;
        var bracketMatch = Regex.Match(candidate, @"\[([^\[\]]+)\]");
        if (bracketMatch.Success && bracketMatch.Index > 0)
        {
            altTitle = CleanTitle(bracketMatch.Groups[1].Value);
            candidate = candidate.Remove(bracketMatch.Index, bracketMatch.Length);
        }

        return new MediaTitleInfo(CleanTitle(candidate), year, season, episode, episodeTitle, string.IsNullOrWhiteSpace(altTitle) ? null : altTitle);
    }

    /// <summary>Extracts the episode title from the text that follows SxxEyy, dropping multi-episode parts and release tags.</summary>
    private static string? ExtractEpisodeTitle(string rest)
    {
        rest = MultiEpisodeContinuationRegex.Replace(rest, string.Empty);

        var tagMatch = ReleaseTagCutoffRegex.Match(rest);
        if (tagMatch.Success)
        {
            rest = rest.Substring(0, tagMatch.Index);
        }

        int bracket = rest.IndexOfAny(new[] { '(', '[' });
        if (bracket >= 0)
        {
            rest = rest.Substring(0, bracket);
        }

        string cleaned = CleanTitle(rest);
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !NonTitleTokens.Contains(w) && !NonGroupTokens.Contains(w))
            .ToList();

        string result = string.Join(' ', words);
        return NormalizeAlphanumeric(result).Length >= 3 ? result : null;
    }

    /// <summary>
    /// Compares the episode title from the file name with the episode title OpenSubtitles has for a result.
    /// </summary>
    public static EpisodeTitleComparison CompareEpisodeTitle(SubtitleData sub, string? episodeTitle)
    {
        string? featureTitle = sub.Attributes.FeatureDetails?.Title;
        if (string.IsNullOrWhiteSpace(episodeTitle) || string.IsNullOrWhiteSpace(featureTitle) ||
            GenericEpisodeTitleRegex.IsMatch(featureTitle.Trim()))
        {
            return EpisodeTitleComparison.Unknown;
        }

        string a = NormalizeAlphanumeric(episodeTitle);
        string b = NormalizeAlphanumeric(featureTitle);
        if (a.Length < 3 || b.Length < 3)
            return EpisodeTitleComparison.Unknown;

        if (a == b || (Math.Min(a.Length, b.Length) >= 4 && (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))))
            return EpisodeTitleComparison.Match;

        var tokensA = TitleTokens(episodeTitle);
        var tokensB = TitleTokens(featureTitle);
        if (tokensA.Count > 0 && tokensB.Count > 0)
        {
            double overlap = tokensA.Intersect(tokensB).Count() / (double)Math.Min(tokensA.Count, tokensB.Count);
            if (overlap >= 0.6)
                return EpisodeTitleComparison.Match;
        }

        return EpisodeTitleComparison.Mismatch;
    }

    private static HashSet<string> TitleTokens(string text)
    {
        return Regex.Split(text, @"[^\p{L}\p{N}]+")
            .Select(NormalizeAlphanumeric)
            .Where(t => t.Length > 0 && !TitleStopWords.Contains(t))
            .ToHashSet();
    }

    /// <summary>Normalizes a title for comparison, ignoring a trailing country marker such as "(US)".</summary>
    private static string NormalizeTitleForMatch(string title)
    {
        return NormalizeAlphanumeric(CountrySuffixRegex.Replace(title ?? string.Empty, string.Empty));
    }

    private static (int Year, int CutIndex)? FindReleaseYear(string text, int maxValidYear)
    {
        var bracketMatches = BracketedYearRegex.Matches(text);
        for (int i = bracketMatches.Count - 1; i >= 0; i--)
        {
            var m = bracketMatches[i];
            if (m.Index > 0 &&
                int.TryParse(m.Groups[1].Value, out int y) &&
                y >= 1900 && y <= maxValidYear &&
                !string.IsNullOrWhiteSpace(CleanTitle(text.Substring(0, m.Index))))
            {
                return (y, m.Index);
            }
        }

        var bareMatches = BareYearRegex.Matches(text);
        for (int i = bareMatches.Count - 1; i >= 0; i--)
        {
            var m = bareMatches[i];
            if (m.Index > 0 &&
                int.TryParse(m.Groups[1].Value, out int y) &&
                y >= 1900 && y <= maxValidYear &&
                !string.IsNullOrWhiteSpace(CleanTitle(text.Substring(0, m.Index))))
            {
                return (y, m.Index);
            }
        }

        return null;
    }

    private static string CleanTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        string cleaned = raw.Replace('_', ' ');
        if (!cleaned.Contains(' ') && cleaned.Contains('.'))
        {
            cleaned = cleaned.Replace('.', ' ');
        }

        cleaned = BalanceBrackets(cleaned);
        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim(' ', '.', '-', ',');

        // A title fully wrapped in brackets, e.g. "(Something)"
        if (cleaned.Length > 2 && ((cleaned[0] == '(' && cleaned[^1] == ')') || (cleaned[0] == '[' && cleaned[^1] == ']')))
        {
            cleaned = cleaned.Substring(1, cleaned.Length - 2).Trim();
        }

        return cleaned;
    }

    /// <summary>
    /// Drops unmatched closing brackets and cuts the text at an unmatched opening bracket,
    /// so "The Office (US)" stays intact while "Soudain [All of a Sudden" becomes "Soudain".
    /// </summary>
    private static string BalanceBrackets(string text)
    {
        var builder = new StringBuilder(text.Length);
        var open = new Stack<int>();

        foreach (char c in text)
        {
            if (c is '(' or '[')
            {
                open.Push(builder.Length);
                builder.Append(c);
            }
            else if (c is ')' or ']')
            {
                if (open.Count > 0)
                {
                    open.Pop();
                    builder.Append(c);
                }
            }
            else
            {
                builder.Append(c);
            }
        }

        if (open.Count > 0)
        {
            int cut = open.Min();
            if (cut > 0)
            {
                builder.Length = cut;
            }
            else
            {
                builder.Remove(0, 1);
            }
        }

        return builder.ToString();
    }

    public static string ExtractBaseTitle(string filename)
    {
        return ParseMediaInfo(filename).Title;
    }

    public static List<string> ExtractReleaseTags(string filename)
    {
        var profile = ParseReleaseProfile(filename, ParseMediaInfo(filename).Title);
        var tags = new List<string>(profile.ExtraTags);

        tags.AddRange(profile.Sources.Select(s => s.ToString().ToLowerInvariant()));
        tags.AddRange(profile.Codecs.Select(c => c.ToString().ToLowerInvariant()));
        tags.AddRange(profile.Resolutions.Select(r => r.ToString().ToLowerInvariant()));

        if (!string.IsNullOrEmpty(profile.ReleaseGroup))
            tags.Add(profile.ReleaseGroup);

        return tags;
    }
}
