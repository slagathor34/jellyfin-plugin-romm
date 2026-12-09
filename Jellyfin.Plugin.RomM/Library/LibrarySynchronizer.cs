using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Api;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM.Library;

/// <summary>
/// Writes the Games library tree from RomM's rom list. Idempotent: a second run with the
/// same input touches nothing. Only folders it created (tagged "[romm-N]") are ever deleted.
/// </summary>
public sealed class LibrarySynchronizer
{
    /// <summary>Marker file in each game folder: layout version + RomM's updated_at.</summary>
    internal const string MarkerFileName = ".romm-sync";

    /// <summary>Franchise index at the library root (RomM rom id to franchises), read by the collections task.</summary>
    internal const string FranchiseIndexFileName = ".romm-franchises.json";

    // Bump when the files written per game change shape. A bump alone rewrites .strm and movie.nfo
    // but keeps the poster (v2, 2026-12-08: rating, platform-only tags, normalised genres;
    // v3, 2026-12-08: genre names without "/", which Jellyfin splits on).
    private const string LayoutVersion = "v3";

    private static readonly UTF8Encoding _utf8 = new(false);
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = false };

    private readonly ILogger<LibrarySynchronizer> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibrarySynchronizer"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public LibrarySynchronizer(ILogger<LibrarySynchronizer> logger)
    {
        _logger = logger;
    }

    /// <summary>Brings the library folder in line with <paramref name="roms"/>.</summary>
    /// <param name="root">Absolute library root.</param>
    /// <param name="roms">The roms to publish.</param>
    /// <param name="jellyfinBaseUrl">Jellyfin's own URL, written into the .strm files.</param>
    /// <param name="fetchCover">Downloads a rom's cover; returns null when there is none.</param>
    /// <param name="progress">Receives the fraction done (0..1) after every game; may be null.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>What changed.</returns>
    /// <exception cref="ArgumentException">The root is empty, relative or a filesystem root.</exception>
    public async Task<SyncResult> SyncAsync(
        string root,
        IReadOnlyList<RommRom> roms,
        string jellyfinBaseUrl,
        Func<RommRom, CancellationToken, Task<byte[]?>> fetchCover,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roms);
        ArgumentNullException.ThrowIfNull(fetchCover);
        var libraryRoot = ValidateRoot(root);
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(libraryRoot);

        var existing = FindGameFolders(libraryRoot);
        var touchedPlatformDirs = new HashSet<string>(StringComparer.Ordinal);
        int added = 0, updated = 0, unchanged = 0;

        var unique = roms.GroupBy(r => r.Id).Select(g => g.First()).ToList();
        var done = 0;
        foreach (var rom in unique)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var platformDir = Path.Combine(libraryRoot, LibraryLayout.SafeSegment(string.IsNullOrWhiteSpace(rom.PlatformDisplayName) ? rom.PlatformSlug : rom.PlatformDisplayName));
            var gameDir = Path.Combine(platformDir, LibraryLayout.GameFolderName(rom));
            var marker = LayoutVersion + "\n" + rom.UpdatedAt;

            if (existing.Remove(rom.Id, out var current))
            {
                var samePath = string.Equals(current, gameDir, StringComparison.Ordinal);
                var oldMarker = samePath ? await ReadMarkerAsync(current, cancellationToken).ConfigureAwait(false) : null;
                if (oldMarker == marker)
                {
                    unchanged++;
                    progress?.Report((double)++done / unique.Count);
                    continue;
                }

                if (oldMarker is not null && oldMarker.EndsWith("\n" + rom.UpdatedAt, StringComparison.Ordinal))
                {
                    // Same game in RomM, older plugin layout: rewrite the text files only; the cover is still right.
                    await WriteTextFilesAsync(gameDir, rom, jellyfinBaseUrl, cancellationToken).ConfigureAwait(false);
                    await WriteMarkerAsync(gameDir, marker, cancellationToken).ConfigureAwait(false);
                    updated++;
                    progress?.Report((double)++done / unique.Count);
                    continue;
                }

                // Renamed, moved platform, or changed in RomM: replace the folder wholesale.
                Directory.Delete(current, recursive: true);
                touchedPlatformDirs.Add(Path.GetDirectoryName(current)!);
                updated++;
            }
            else
            {
                added++;
            }

            await WriteGameAsync(gameDir, rom, jellyfinBaseUrl, marker, fetchCover, cancellationToken).ConfigureAwait(false);
            progress?.Report((double)++done / unique.Count);
        }

        if (unique.Count == 0)
        {
            progress?.Report(1);
        }

        await WriteFranchiseIndexAsync(libraryRoot, unique, cancellationToken).ConfigureAwait(false);

        // Whatever is left was not in RomM's list any more.
        foreach (var (romId, dir) in existing)
        {
            _logger.LogInformation("RomM sync: removing rom {RomId} ({Folder})", romId, Path.GetFileName(dir));
            Directory.Delete(dir, recursive: true);
            touchedPlatformDirs.Add(Path.GetDirectoryName(dir)!);
        }

        // Only platform folders this run emptied; an empty folder somebody else made stays.
        foreach (var dir in touchedPlatformDirs.Where(d => Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()))
        {
            Directory.Delete(dir);
        }

        var result = new SyncResult(added, updated, existing.Count, unchanged);
        _logger.LogInformation(
            "RomM sync: {Added} added, {Updated} updated, {Removed} removed, {Unchanged} unchanged",
            result.Added,
            result.Updated,
            result.Removed,
            result.Unchanged);
        return result;
    }

    /// <summary>Reads the franchise index a sync wrote: RomM rom id to its franchises.</summary>
    /// <param name="root">Absolute library root.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The index; empty when no sync has written one.</returns>
    public static async Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> ReadFranchiseIndexAsync(string root, CancellationToken cancellationToken)
    {
        var path = Path.Combine(ValidateRoot(root), FranchiseIndexFileName);
        if (!File.Exists(path))
        {
            return new Dictionary<int, IReadOnlyList<string>>();
        }

        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            var raw = await JsonSerializer.DeserializeAsync<Dictionary<string, List<string>>>(stream, _json, cancellationToken).ConfigureAwait(false)
                ?? new Dictionary<string, List<string>>();
            return raw.Where(kv => int.TryParse(kv.Key, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                .ToDictionary(kv => int.Parse(kv.Key, CultureInfo.InvariantCulture), kv => (IReadOnlyList<string>)kv.Value);
        }
    }

    private static async Task WriteFranchiseIndexAsync(string root, IReadOnlyList<RommRom> roms, CancellationToken cancellationToken)
    {
        var index = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var rom in roms)
        {
            var franchises = (rom.Metadatum?.Franchises ?? Array.Empty<string>())
                .Select(f => f?.Trim())
                .Where(f => !string.IsNullOrEmpty(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (franchises.Length > 0)
            {
                index[rom.Id.ToString(CultureInfo.InvariantCulture)] = franchises!;
            }
        }

        // Temp file then move: the collections task never reads a half-written index.
        var path = Path.Combine(root, FranchiseIndexFileName);
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(index, _json), _utf8, cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }

    private static string ValidateRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            throw new ArgumentException("The library folder must be an absolute path.", nameof(root));
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (string.Equals(full, Path.TrimEndingDirectorySeparator(Path.GetPathRoot(full) ?? string.Empty), StringComparison.Ordinal))
        {
            throw new ArgumentException("The library folder cannot be a filesystem root.", nameof(root));
        }

        return full;
    }

    /// <summary>Game folders this plugin made: root/platform/"... [romm-N]".</summary>
    private Dictionary<int, string> FindGameFolders(string root)
    {
        var found = new Dictionary<int, string>();
        foreach (var platformDir in Directory.EnumerateDirectories(root))
        {
            foreach (var gameDir in Directory.EnumerateDirectories(platformDir))
            {
                if (LibraryLayout.ParseRomId(Path.GetFileName(gameDir)) is not int id)
                {
                    continue;
                }

                if (!found.TryAdd(id, gameDir))
                {
                    // Two folders for one rom (e.g. an interrupted move): keep one, the other goes.
                    _logger.LogWarning("RomM sync: duplicate folder for rom {RomId}, removing {Folder}", id, Path.GetFileName(gameDir));
                    Directory.Delete(gameDir, recursive: true);
                }
            }
        }

        return found;
    }

    private static async Task<string?> ReadMarkerAsync(string gameDir, CancellationToken cancellationToken)
    {
        var path = Path.Combine(gameDir, MarkerFileName);
        return File.Exists(path) ? await File.ReadAllTextAsync(path, _utf8, cancellationToken).ConfigureAwait(false) : null;
    }

    private async Task WriteGameAsync(
        string gameDir,
        RommRom rom,
        string jellyfinBaseUrl,
        string marker,
        Func<RommRom, CancellationToken, Task<byte[]?>> fetchCover,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(gameDir);
        await WriteTextFilesAsync(gameDir, rom, jellyfinBaseUrl, cancellationToken).ConfigureAwait(false);

        var coverComplete = true;
        try
        {
            var image = await fetchCover(rom, cancellationToken).ConfigureAwait(false);
            if (image is { Length: > 0 } && LibraryLayout.PosterFileName(image) is string poster)
            {
                await File.WriteAllBytesAsync(Path.Combine(gameDir, poster), image, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException ex)
        {
            // A missing cover must not cost the game; leaving the marker out retries it next sync.
            coverComplete = false;
            _logger.LogWarning(ex, "RomM sync: cover download failed for rom {RomId}", rom.Id);
        }

        // Marker last: a run that dies part-way leaves no marker, so the next run rewrites the game.
        if (coverComplete)
        {
            await WriteMarkerAsync(gameDir, marker, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteTextFilesAsync(string gameDir, RommRom rom, string jellyfinBaseUrl, CancellationToken cancellationToken)
    {
        var strm = Path.Combine(gameDir, LibraryLayout.SafeSegment(rom.DisplayName) + ".strm");
        await File.WriteAllTextAsync(strm, LibraryLayout.StrmContent(jellyfinBaseUrl, rom.Id) + "\n", _utf8, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(gameDir, "movie.nfo"), LibraryLayout.BuildNfo(rom), _utf8, cancellationToken).ConfigureAwait(false);
    }

    private static Task WriteMarkerAsync(string gameDir, string marker, CancellationToken cancellationToken)
        => File.WriteAllTextAsync(Path.Combine(gameDir, MarkerFileName), marker, _utf8, cancellationToken);
}
