using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenSubtitlesDownloader.Models;

namespace OpenSubtitlesDownloader.Services;

public record MediaTitleInfo(string Title, int? Year, int? Season, int? Episode);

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

    private sealed record ReleaseProfile(
        ReleaseSource Source,
        ReleaseCodec Codec,
        ReleaseResolution Resolution,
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
        bool requireTitleMatch = true)
    {
        if (searchResponse == null || searchResponse.Data == null || !searchResponse.Data.Any())
            return new List<SubtitleData>();

        var mediaInfo = mediaInfoOverride ?? ParseMediaInfo(originalFilename);
        string cleanBaseTitle = NormalizeAlphanumeric(mediaInfo.Title);
        var videoProfile = ParseReleaseProfile(originalFilename, mediaInfo.Title);
        bool isEpisode = mediaInfo.Season.HasValue && mediaInfo.Episode.HasValue;

        var scoredData = new List<SubtitleData>();

        foreach (var sub in searchResponse.Data)
        {
            if (requireTitleMatch && !MatchesTitle(sub, cleanBaseTitle))
                continue;

            if (isEpisode && !MatchesTvEpisode(sub, mediaInfo.Season!.Value, mediaInfo.Episode!.Value))
            {
                continue;
            }

            // A movie file should never get subtitles for a TV episode that happens to share words with its title
            if (!isEpisode && string.Equals(sub.Attributes.FeatureDetails?.FeatureType, "Episode", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            sub.Attributes.ReleaseMatchScore = CalculateScore(sub, mediaInfo, videoProfile, videoFps);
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
            sub.Attributes.FeatureDetails?.MovieName
        };

        foreach (var featureTitle in featureTitles)
        {
            if (string.IsNullOrWhiteSpace(featureTitle))
                continue;

            string cleanFeature = NormalizeAlphanumeric(featureTitle);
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

    private static int CalculateScore(SubtitleData sub, MediaTitleInfo videoInfo, ReleaseProfile videoProfile, double videoFps)
    {
        int score = 0;
        var attrs = sub.Attributes;

        string subText = string.Join(" ",
            attrs.Release ?? string.Empty,
            string.Join(" ", attrs.Files.Select(f => f.FileName)),
            attrs.Comments ?? string.Empty);

        var subProfile = ParseReleaseProfile(subText, videoInfo.Title);

        // Source match (BluRay vs WEB vs HDTV strongly affects cut timing)
        if (videoProfile.Source != ReleaseSource.Unknown && subProfile.Source != ReleaseSource.Unknown)
        {
            score += videoProfile.Source == subProfile.Source ? 25 : -10;
        }

        // Resolution & HD
        if (videoProfile.Resolution != ReleaseResolution.Unknown)
        {
            if (subProfile.Resolution == videoProfile.Resolution)
            {
                score += 15;
            }

            if (videoProfile.Resolution != ReleaseResolution.Sd480p)
            {
                score += attrs.Hd ? 5 : -5;
            }
        }

        // Video codec family (e.g., x265/h265/HEVC)
        if (videoProfile.Codec != ReleaseCodec.Unknown && subProfile.Codec == videoProfile.Codec)
        {
            score += 15;
        }

        // Release group match (e.g., LION, CtrlHD, r00t, ASAP)
        if (!string.IsNullOrEmpty(videoProfile.ReleaseGroup) &&
            Regex.IsMatch(subText, $@"(?<![a-z0-9]){Regex.Escape(videoProfile.ReleaseGroup)}(?![a-z0-9])", RegexOptions.IgnoreCase))
        {
            score += 25;
        }

        // Secondary audio/edition/streaming tags
        foreach (var tag in videoProfile.ExtraTags)
        {
            if (subProfile.ExtraTags.Contains(tag))
            {
                score += 5;
            }
        }

        // Framerate match or explicit mismatch
        if (videoFps > 0 && attrs.Fps > 0)
        {
            double diff = Math.Abs(videoFps - attrs.Fps);
            if (diff < 0.05)
            {
                score += 30;
            }
            else if (diff >= 0.1)
            {
                score -= 25;
            }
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
            score -= 5;
        }

        if (attrs.FromTrusted)
        {
            score += 5;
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

        var source = ReleaseSource.Unknown;
        if (BluRayRegex.IsMatch(scanText)) source = ReleaseSource.BluRay;
        else if (WebRegex.IsMatch(scanText)) source = ReleaseSource.Web;
        else if (HdtvRegex.IsMatch(scanText)) source = ReleaseSource.Hdtv;
        else if (DvdRipRegex.IsMatch(scanText)) source = ReleaseSource.DvdRip;

        var codec = ReleaseCodec.Unknown;
        if (X265Regex.IsMatch(scanText)) codec = ReleaseCodec.X265;
        else if (X264Regex.IsMatch(scanText)) codec = ReleaseCodec.X264;
        else if (XvidRegex.IsMatch(scanText)) codec = ReleaseCodec.Xvid;

        var resolution = ReleaseResolution.Unknown;
        if (Uhd2160Regex.IsMatch(scanText)) resolution = ReleaseResolution.Uhd2160p;
        else if (Fhd1080Regex.IsMatch(scanText)) resolution = ReleaseResolution.Fhd1080p;
        else if (Hd720Regex.IsMatch(scanText)) resolution = ReleaseResolution.Hd720p;
        else if (Sd480Regex.IsMatch(scanText)) resolution = ReleaseResolution.Sd480p;

        var extraTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in ExtraReleaseTags)
        {
            string boundaryAfter = tag is "aac" or "ddp" or "dts" or "ac3" or "eac3" ? @"(?![a-z])" : @"(?![a-z0-9])";
            if (Regex.IsMatch(scanText, $@"(?<![a-z0-9]){Regex.Escape(tag)}{boundaryAfter}", RegexOptions.IgnoreCase))
            {
                extraTags.Add(tag);
            }
        }

        return new ReleaseProfile(source, codec, resolution, ExtractReleaseGroup(text), extraTags);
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

        var tvMatch = SeasonEpisodeRegex.Match(candidate);
        if (tvMatch.Success &&
            int.TryParse(tvMatch.Groups[1].Value, out int s) &&
            int.TryParse(tvMatch.Groups[2].Value, out int e))
        {
            season = s;
            episode = e;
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

        return new MediaTitleInfo(CleanTitle(candidate), year, season, episode);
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

        string cleaned = raw.Replace('_', ' ').Trim(' ', '.', '-', '(', '[', ')', ']');
        if (!cleaned.Contains(' ') && cleaned.Contains('.'))
        {
            cleaned = cleaned.Replace('.', ' ');
        }

        cleaned = Regex.Replace(cleaned, @"\s+", " ").Trim(' ', '.', '-', '(', '[', ')', ']');
        return cleaned;
    }

    public static string ExtractBaseTitle(string filename)
    {
        return ParseMediaInfo(filename).Title;
    }

    public static List<string> ExtractReleaseTags(string filename)
    {
        var profile = ParseReleaseProfile(filename, ParseMediaInfo(filename).Title);
        var tags = new List<string>(profile.ExtraTags);

        if (profile.Source != ReleaseSource.Unknown)
            tags.Add(profile.Source.ToString().ToLowerInvariant());

        if (profile.Codec != ReleaseCodec.Unknown)
            tags.Add(profile.Codec.ToString().ToLowerInvariant());

        if (profile.Resolution != ReleaseResolution.Unknown)
            tags.Add(profile.Resolution.ToString().ToLowerInvariant());

        if (!string.IsNullOrEmpty(profile.ReleaseGroup))
            tags.Add(profile.ReleaseGroup);

        return tags;
    }
}
