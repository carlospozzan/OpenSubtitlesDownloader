using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OpenSubtitlesDownloader.Models;

public class LoginRequest
{
    [JsonPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;
}

public class LoginResponse
{
    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;
}

public class SearchResponse
{
    [JsonPropertyName("total_pages")]
    public int TotalPages { get; set; }

    [JsonPropertyName("total_count")]
    public int TotalCount { get; set; }

    [JsonPropertyName("data")]
    public List<SubtitleData> Data { get; set; } = new();
}

public class SubtitleData
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("attributes")]
    public SubtitleAttributes Attributes { get; set; } = new();

    [JsonIgnore]
    public string? LocalFilePath { get; set; }

    /// <summary>Where the result came from: "OpenSubtitles", "SubDL" or "Local".</summary>
    [JsonIgnore]
    public string Provider { get; set; } = "OpenSubtitles";

    /// <summary>Direct download URL (a ZIP) of a SubDL result; null for OpenSubtitles and local results.</summary>
    [JsonIgnore]
    public string? DownloadUrl { get; set; }
}

public class SubtitleAttributes
{
    [JsonPropertyName("subtitle_id")]
    public string SubtitleId { get; set; } = string.Empty;

    [JsonPropertyName("language")]
    public string Language { get; set; } = string.Empty;

    [JsonPropertyName("release")]
    public string Release { get; set; } = string.Empty;

    [JsonPropertyName("download_count")]
    public int DownloadCount { get; set; }

    [JsonPropertyName("new_download_count")]
    public int NewDownloadCount { get; set; }

    [JsonPropertyName("ratings")]
    public float Ratings { get; set; }

    [JsonPropertyName("fps")]
    public float Fps { get; set; }

    [JsonPropertyName("format")]
    public string Format { get; set; } = string.Empty;

    [JsonPropertyName("machine_translated")]
    public bool MachineTranslated { get; set; }

    [JsonPropertyName("ai_translated")]
    public bool AiTranslated { get; set; }

    [JsonPropertyName("hearing_impaired")]
    public bool HearingImpaired { get; set; }

    [JsonPropertyName("hd")]
    public bool Hd { get; set; }

    [JsonPropertyName("from_trusted")]
    public bool FromTrusted { get; set; }

    [JsonPropertyName("foreign_parts_only")]
    public bool ForeignPartsOnly { get; set; }

    [JsonPropertyName("comments")]
    public string Comments { get; set; } = string.Empty;

    [JsonPropertyName("moviehash_match")]
    public bool MoviehashMatch { get; set; }

    [JsonIgnore]
    public int ReleaseMatchScore { get; set; }

    [JsonPropertyName("feature_details")]
    public FeatureDetails? FeatureDetails { get; set; }

    [JsonPropertyName("files")]
    public List<SubtitleFile> Files { get; set; } = new();
}

public class FeatureDetails
{
    [JsonPropertyName("feature_id")]
    public int FeatureId { get; set; }

    [JsonPropertyName("feature_type")]
    public string FeatureType { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("movie_name")]
    public string MovieName { get; set; } = string.Empty;

    [JsonPropertyName("season_number")]
    public int? SeasonNumber { get; set; }

    [JsonPropertyName("episode_number")]
    public int? EpisodeNumber { get; set; }

    [JsonPropertyName("parent_title")]
    public string ParentTitle { get; set; } = string.Empty;
}

public class SubtitleFile
{
    [JsonPropertyName("file_id")]
    public int FileId { get; set; }

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;
}

public class DownloadRequest
{
    [JsonPropertyName("file_id")]
    public int FileId { get; set; }
}

public class DownloadResponse
{
    [JsonPropertyName("link")]
    public string Link { get; set; } = string.Empty;

    [JsonPropertyName("file_name")]
    public string FileName { get; set; } = string.Empty;
}

public class FeatureSearchResponse
{
    [JsonPropertyName("data")]
    public List<FeatureData> Data { get; set; } = new();
}

public class FeatureData
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("attributes")]
    public FeatureAttributes Attributes { get; set; } = new();
}

public class FeatureAttributes
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("original_title")]
    public string OriginalTitle { get; set; } = string.Empty;

    [JsonPropertyName("title_aka")]
    public List<string> TitleAka { get; set; } = new();

    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("imdb_id")]
    public int ImdbId { get; set; }

    [JsonPropertyName("feature_type")]
    public string FeatureType { get; set; } = string.Empty;
}

// ---- SubDL (https://api.subdl.com/api/v1/subtitles) ----

public class SubDlSearchResponse
{
    [JsonPropertyName("status")]
    public bool Status { get; set; }

    [JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;

    [JsonPropertyName("results")]
    public List<SubDlResult> Results { get; set; } = new();

    [JsonPropertyName("subtitles")]
    public List<SubDlSubtitle> Subtitles { get; set; } = new();
}

public class SubDlResult
{
    [JsonPropertyName("sd_id")]
    public int SdId { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("imdb_id")]
    public string ImdbId { get; set; } = string.Empty;

    [JsonPropertyName("year")]
    public int Year { get; set; }
}

public class SubDlSubtitle
{
    [JsonPropertyName("release_name")]
    public string ReleaseName { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("lang")]
    public string Lang { get; set; } = string.Empty;

    [JsonPropertyName("language")]
    public string Language { get; set; } = string.Empty;

    [JsonPropertyName("author")]
    public string Author { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("season")]
    public int Season { get; set; }

    [JsonPropertyName("episode")]
    public int Episode { get; set; }

    [JsonPropertyName("hi")]
    public bool Hi { get; set; }

    [JsonPropertyName("framerate")]
    public float Framerate { get; set; }

    [JsonPropertyName("fps")]
    public float Fps { get; set; }

    [JsonPropertyName("full_season")]
    public bool FullSeason { get; set; }

    [JsonPropertyName("comment")]
    public string Comment { get; set; } = string.Empty;

    /// <summary>Other release names the subtitle fits (sent with releases=1). Kept raw because its shape is not guaranteed.</summary>
    [JsonPropertyName("releases")]
    public System.Text.Json.JsonElement? Releases { get; set; }
}
