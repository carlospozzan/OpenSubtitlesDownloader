# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Overview

Windows-only .NET 8 app (`net8.0-windows10.0.17763.0`, WinForms) that finds and downloads subtitles from the OpenSubtitles.com REST API v1. One executable runs in two modes: GUI when started with no arguments, CLI (batch) when given arguments. The README and most user-facing docs are in Portuguese; code, logs and identifiers are in English.

## Commands

```bash
dotnet build                                   # build (Debug)
dotnet build -c Release
dotnet run                                     # launches the GUI
dotnet run -- -f "D:\Movies" -l pt-BR          # CLI: file or directory (recursive), optional language
dotnet publish -c Release -r win-x64 --self-contained false
```

There is no test project and no linter configured.

## Configuration

`appsettings.json` (copied to the output dir on build) holds the `OpenSubtitles` section: `ApiKey`, `Username`, `Password`, `Language`, `DefaultPath`, `LocalSubtitlesPath`, `UserAgent`. `Program.cs` also loads an optional `<ExeName>.json` next to it and command-line overrides. Logs go to the console and `logs/opensubtitles.log` (daily rolling, Serilog). `appsettings.json` is tracked in git, so don't commit a real API key in it.

## Architecture

- `Program.cs`: builds a Generic Host (DI + config + Serilog). No args → resolves `MainForm` and runs WinForms. With args → CommandLineParser `Options` (`-f/--file` required, `-l/--lang`), lists videos with `MediaLibrary.FindVideos` and calls `SubtitleDownloaderService.RunAsync` per file.
- `Services/OpenSubtitlesService.cs`: thin RestSharp client (`Api-Key` header). Search by hash, IMDb id, name (+ optional year/type), series/season/episode (query parameters are sent in alphabetical order and lowercase, because the API redirects otherwise); then a two-step download (get the link for a `file_id`, then fetch the file). **Search methods return `null` on HTTP failure**: callers treat `null` as an API error, which is different from an empty result.
- `Services/SubtitleDownloaderService.cs`: the orchestrator, used by both GUI and CLI.
  - `SearchSubtitlesAsync`: if a Portuguese language (`pt`, `pt-BR`, `pt-PT`, …) gives no results and there was no API error, it retries the whole search with `en`.
  - The internal search runs layers in order: MovieHash search (first hit gets `MoviehashMatch = true`) → video FPS from the Windows Shell (`Shell.Application` COM) → local `.srt` files under `LocalSubtitlesPath` (or `<exe dir>/LocalSubtitles`) → API search. Episodes (`SearchEpisodeAsync`): by series/season/episode, falling back to a `"Title SxxEyy"` name query. If the file name has an episode title and OpenSubtitles has a different title for that number (DVD vs aired order, merged double episodes), the season is listed (`SearchBySeasonAsync`, up to 3 pages) and the episode is picked by title (`EpisodeMatchMode.ByTitle`). Movies (`SearchMovieAsync`): IMDb id (if a `tt…` id is in the file or folder name) → title + year with `type=movie` → `/features` lookup (handles titles with numbers such as "Blade Runner 2049" and alternative titles) → IMDb search → title with `type=movie` → title with any type, stopping at the first that yields *filtered* matches. `ResolveMediaContext` takes a movie's title and year from the parent folder when the file name has no year and the two titles agree. Results are deduplicated by `SubtitleId`. Hash matches always go first, then everything else via `SubtitleMatcher.SortByRank`.
  - `DownloadSubtitlesAsync` writes `<video>.<lang>.srt`, then `<video>.<lang>.1.srt`, … Local matches (`SubtitleData.LocalFilePath` set) are copied instead of downloaded.
  - `RunAsync` (CLI only): skips if `<video>.<lang>.srt` or `<video>.<lang>.nosub` exists, downloads the top 5 results, and writes a `.nosub` marker only when nothing was found *and* there was no API error.
- `Services/SubtitleMatcher.cs` (static): filename parsing (`ParseMediaInfo` → title/year/season/episode, with `SxxEyy` and `1x02` patterns, and release tags cut off by year or tag) and scoring. `FindBestMatches` filters out results whose title doesn't match, or whose episode doesn't match for TV, then `CalculateScore` adds weighted points: source (BluRay/WEB/HDTV/DVD), resolution, codec, release group, extra tags, FPS (±), year (movies), and penalties for foreign-parts-only, machine/AI-translated, and hearing-impaired. Ties are broken by downloads and ratings. Most matching/ranking changes belong here.
- `Services/MediaLibrary.cs`: lists the videos of a folder for both GUI and CLI. `VideoExtensions` is kept identical to the sibling project SeriesFileOrganizer's list (`c:\source\SeriesFileOrganizer`), which organizes the files before this app downloads their subtitles. It skips Plex extras (folders such as `Featurettes`, `Deleted Scenes`, `Extras` below the scanned root, `-trailer`-style suffixes, samples).
- `Models/TolerantJsonConverters.cs`: the API sometimes sends `null` for booleans and numbers (e.g. `from_trusted`). Without these converters one such value made the whole search fail with "Cannot get the value of a token type 'Null'".
- `Services/HashCalculator.cs`: OpenSubtitles MovieHash (file size + first and last 64 KB).
- `Models/ApiModels.cs`: API DTOs. `SubtitleAttributes` also holds client-side fields (`ReleaseMatchScore`, `MoviehashMatch`), and `SubtitleData.LocalFilePath` marks local results.
- `MainForm.cs`: dark-mode WinForms UI built in code (no `.Designer.cs`), with Portuguese UI text. Each video in the list is a `FileItem` with a `FileStatus`, drawn by an owner-drawn `ListBox`. Searches go through `RunSearchBatchAsync` → `SearchItemAsync`, which can be cancelled. The GUI follows the same `.srt`/`.nosub` skip and marker rules as the CLI, through the static helpers in `SubtitleDownloaderService`. "Limpar .nosub" deletes markers and searches those videos again; double-click or right-click → "Buscar novamente" does the same for one video.
