using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenSubtitlesDownloader.Models;

namespace OpenSubtitlesDownloader.Services;

public static class SubtitleMatcher
{
    public static List<SubtitleData> FindBestMatches(SearchResponse? searchResponse, string originalFilename, int count = 50, double videoFps = 0)
    {
        if (searchResponse == null || searchResponse.Data == null || !searchResponse.Data.Any())
            return new List<SubtitleData>();

        string cleanOriginal = originalFilename.ToLowerInvariant();
        
        // 1. Extract Base Title (everything before S01E01 or year)
        string baseTitle = ExtractBaseTitle(cleanOriginal);

        // 2. Extract release tags (resolution, source, group)
        var tags = ExtractReleaseTags(cleanOriginal);

        // Filter and Score
        var scoredData = new List<SubtitleData>();

        foreach (var sub in searchResponse.Data)
        {
            // Reject garbage that doesn't match the base title at all
            if (!string.IsNullOrEmpty(baseTitle))
            {
                string subRelease = (sub.Attributes.Release ?? "").ToLowerInvariant();
                string subFileName = sub.Attributes.Files.FirstOrDefault()?.FileName?.ToLowerInvariant() ?? "";
                
                string cleanBaseTitle = Regex.Replace(baseTitle, @"[^a-z0-9]", "");
                string cleanSubRelease = Regex.Replace(subRelease, @"[^a-z0-9]", "");
                string cleanSubFileName = Regex.Replace(subFileName, @"[^a-z0-9]", "");

                if (!cleanSubRelease.Contains(cleanBaseTitle) && !cleanSubFileName.Contains(cleanBaseTitle))
                {
                    continue; // Skip this subtitle, it's probably for a completely different movie/show
                }
            }

            // Calculate score based on tags
            int score = 0;
            string releaseStr = (sub.Attributes.Release ?? "").ToLowerInvariant();
            foreach (var tag in tags)
            {
                if (releaseStr.Contains(tag))
                {
                    score += 10;
                }
            }
            
            // Compare FPS if available
            if (videoFps > 0 && sub.Attributes.Fps > 0)
            {
                if (Math.Abs(videoFps - sub.Attributes.Fps) < 0.05)
                {
                    score += 30; // significant score boost for exact framerate matches
                }
            }
            
            sub.Attributes.ReleaseMatchScore = score;
            scoredData.Add(sub);
        }

        // Sort by Score, then Downloads, then Ratings
        var sortedData = scoredData
            .OrderByDescending(s => s.Attributes.ReleaseMatchScore)
            .ThenByDescending(s => s.Attributes.DownloadCount)
            .ThenByDescending(s => s.Attributes.Ratings)
            .ToList();

        // Try to extract season and episode if it's a TV show
        var videoTvInfo = ParseTvShowInfo(cleanOriginal);
        var exactMatches = new List<SubtitleData>();

        if (videoTvInfo.HasValue)
        {
            int s1 = videoTvInfo.Value.Season;
            int e1 = videoTvInfo.Value.Episode;

            foreach (var sub in sortedData)
            {
                string subRelease = (sub.Attributes.Release ?? "").ToLowerInvariant();
                var subReleaseInfo = ParseTvShowInfo(subRelease);
                if (subReleaseInfo.HasValue && subReleaseInfo.Value.Season == s1 && subReleaseInfo.Value.Episode == e1)
                {
                    exactMatches.Add(sub);
                    continue;
                }

                foreach (var file in sub.Attributes.Files)
                {
                    var subFileName = file.FileName.ToLowerInvariant();
                    var subTvInfo = ParseTvShowInfo(subFileName);
                    
                    if (subTvInfo.HasValue && subTvInfo.Value.Season == s1 && subTvInfo.Value.Episode == e1)
                    {
                        exactMatches.Add(sub);
                        break;
                    }
                }
            }
            return exactMatches.Take(count).ToList();
        }
        else
        {
            // It's a movie, return all matches up to count
            return sortedData.Take(count).ToList();
        }
    }

    public static (int Season, int Episode)? ParseTvShowInfo(string filename)
    {
        var matchSe = Regex.Match(filename, @"[s]([0-9]{1,2})[e]([0-9]{1,2})", RegexOptions.IgnoreCase);
        if (matchSe.Success)
        {
            if (int.TryParse(matchSe.Groups[1].Value, out int s) && int.TryParse(matchSe.Groups[2].Value, out int e))
            {
                return (s, e);
            }
        }

        var matchX = Regex.Match(filename, @"(?:\b|[\.\-_])([0-9]{1,2})x([0-9]{1,2})(?:\b|[\.\-_])", RegexOptions.IgnoreCase);
        if (matchX.Success)
        {
            if (int.TryParse(matchX.Groups[1].Value, out int s) && int.TryParse(matchX.Groups[2].Value, out int e))
            {
                if (s > 0 && s < 100 && e > 0 && e < 100)
                {
                    return (s, e);
                }
            }
        }

        return null;
    }

    public static string ExtractBaseTitle(string filename)
    {
        // Remove file extension
        int extIdx = filename.LastIndexOf('.');
        if (extIdx > 0) filename = filename.Substring(0, extIdx);

        // Find S01E01 pattern and cut before it
        var tvMatch = Regex.Match(filename, @"[s][0-9]{1,2}[e][0-9]{1,2}");
        if (tvMatch.Success)
        {
            return filename.Substring(0, tvMatch.Index).Trim(' ', '.', '-', '_');
        }

        // Find Year pattern (e.g., 1999, 2023) and cut before it
        var yearMatch = Regex.Match(filename, @"(?:19|20)[0-9]{2}");
        if (yearMatch.Success)
        {
            return filename.Substring(0, yearMatch.Index).Trim(' ', '.', '-', '_');
        }

        return filename;
    }

    public static List<string> ExtractReleaseTags(string filename)
    {
        var tags = new List<string>();
        string[] commonTags = { "bluray", "web", "web-dl", "webdl", "hdtv", "brrip", "bdrip", "dvdrip", "x264", "x265", "hevc", "yify", "eztv", "1080p", "720p", "2160p", "4k", "aac", "dts", "ac3", "amzn", "nf", "DSNP" };

        foreach (var tag in commonTags)
        {
            if (filename.Contains(tag))
            {
                tags.Add(tag);
            }
        }
        return tags;
    }
}
