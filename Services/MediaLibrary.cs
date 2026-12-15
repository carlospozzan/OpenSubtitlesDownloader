using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace OpenSubtitlesDownloader.Services;

/// <summary>
/// Finds the video files of a library folder, leaving out Plex-style extras (featurettes, deleted scenes,
/// trailers, samples...), which have no subtitles on OpenSubtitles and used to get subtitles of the main title.
/// </summary>
public static class MediaLibrary
{
    public static readonly string[] VideoExtensions = { ".mp4", ".mkv", ".avi", ".mov", ".wmv" };

    // Plex local extras folder names (https://support.plex.tv/articles/local-files-for-trailers-and-extras/) and common variants
    private static readonly HashSet<string> ExtrasFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "behind the scenes", "deleted scenes", "featurettes", "featurette", "interviews", "scenes", "shorts",
        "trailers", "other", "others", "extras", "extra", "bonus", "bonus features", "sample", "samples"
    };

    // Plex inline extras suffixes, e.g. "Movie (2010)-trailer.mkv", and sample files
    private static readonly Regex ExtraFileNameRegex = new(
        @"(?:-(?:behindthescenes|deleted|deletedscene|featurette|interview|scene|short|trailer|other|extra)$)|(?:(?:^|[\s.\-_])sample(?:$|[\s.\-_]))",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>
    /// True when the file is an extra: its name has an extras suffix, or one of its folders below <paramref name="root"/>
    /// is an extras folder. Folders above the root are not checked, so scanning an extras folder directly still works.
    /// </summary>
    public static bool IsExtra(string filePath, string root)
    {
        if (ExtraFileNameRegex.IsMatch(Path.GetFileNameWithoutExtension(filePath)))
            return true;

        string relativeDir = Path.GetRelativePath(root, Path.GetDirectoryName(filePath) ?? root);
        if (relativeDir == "." || relativeDir.StartsWith("..", StringComparison.Ordinal))
            return false;

        return relativeDir
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)
            .Any(ExtrasFolders.Contains);
    }

    /// <summary>Lists the video files under <paramref name="root"/> (recursively), sorted, without extras.</summary>
    public static List<string> FindVideos(string root, out int skippedExtras)
    {
        var all = Directory.GetFiles(root, "*.*", SearchOption.AllDirectories).Where(IsVideo).ToList();
        var videos = all.Where(f => !IsExtra(f, root)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        skippedExtras = all.Count - videos.Count;
        return videos;
    }
}
