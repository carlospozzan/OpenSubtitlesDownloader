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

    [JsonPropertyName("ratings")]
    public float Ratings { get; set; }

    [JsonPropertyName("fps")]
    public float Fps { get; set; }

    [JsonPropertyName("format")]
    public string Format { get; set; } = string.Empty;

    [JsonPropertyName("machine_translated")]
    public bool MachineTranslated { get; set; }

    [JsonPropertyName("moviehash_match")]
    public bool MoviehashMatch { get; set; }

    [JsonIgnore]
    public int ReleaseMatchScore { get; set; }

    [JsonPropertyName("files")]
    public List<SubtitleFile> Files { get; set; } = new();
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
