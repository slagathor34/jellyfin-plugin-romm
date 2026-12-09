using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.RomM.Api;
using Jellyfin.Plugin.RomM.Configuration;
using Jellyfin.Plugin.RomM.Library;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM.Tasks;

/// <summary>
/// Scheduled task (Dashboard, Scheduled Tasks, "Sync RomM games"): pulls RomM's catalogue,
/// writes the Games library folder and creates the Jellyfin library the first time.
/// </summary>
public sealed class RommSyncTask : IScheduledTask
{
    /// <summary>Largest cover accepted, so a broken RomM response cannot fill the disk.</summary>
    internal const int MaxCoverBytes = 10 * 1024 * 1024;

    private readonly RommClient _client;
    private readonly LibrarySynchronizer _synchronizer;
    private readonly ILibraryManager _libraryManager;
    private readonly ILogger<RommSyncTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RommSyncTask"/> class.
    /// </summary>
    /// <param name="client">RomM client.</param>
    /// <param name="synchronizer">Library writer.</param>
    /// <param name="libraryManager">Jellyfin's library manager.</param>
    /// <param name="logger">The logger.</param>
    public RommSyncTask(RommClient client, LibrarySynchronizer synchronizer, ILibraryManager libraryManager, ILogger<RommSyncTask> logger)
    {
        _client = client;
        _synchronizer = synchronizer;
        _libraryManager = libraryManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Sync RomM games";

    /// <inheritdoc />
    public string Key => "RomMSync";

    /// <inheritdoc />
    public string Description => "Updates the Games library from RomM.";

    /// <inheritdoc />
    public string Category => "RomM";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var config = Plugin.Instance?.Configuration ?? throw new InvalidOperationException("RomM plugin is not loaded");
        if (string.IsNullOrWhiteSpace(config.RommUrl) || string.IsNullOrEmpty(config.RommPassword))
        {
            throw new InvalidOperationException("Set the RomM URL and password under Dashboard, Plugins, RomM before syncing.");
        }

        progress.Report(0);
        var heartbeat = await _client.GetHeartbeatAsync(cancellationToken).ConfigureAwait(false);
        var roms = await _client.GetAllRomsAsync(new ScaledProgress(progress, 0, 20, 0.1), cancellationToken).ConfigureAwait(false);
        progress.Report(20);

        var selected = RomFilter.Select(roms, RomFilter.ParseExcluded(config.ExcludedPlatforms), config.OnlyPlayable, heartbeat.Emulation.Cores);
        _logger.LogInformation("RomM sync: {Selected} of {Total} roms go into the library", selected.Count, roms.Count);

        var result = await _synchronizer.SyncAsync(
            config.LibraryPath,
            selected,
            config.JellyfinInternalUrl,
            (rom, ct) => FetchCoverAsync(config, rom, ct),
            new ScaledProgress(progress, 20, 90, 0.1),
            cancellationToken).ConfigureAwait(false);
        progress.Report(90);

        // A new library scans itself; an existing one only needs a scan when files changed.
        var created = await EnsureLibraryAsync(config).ConfigureAwait(false);
        if (result.Changed && !created)
        {
            _libraryManager.QueueLibraryScan();
        }

        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return new[]
        {
            new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(6).Ticks },
        };
    }

    private async Task<byte[]?> FetchCoverAsync(PluginConfiguration config, RommRom rom, CancellationToken cancellationToken)
    {
        if (LibraryLayout.CoverUri(config.RommUrl, rom.PathCoverLarge) is not Uri cover)
        {
            return null;
        }

        using var response = await _client.SendRawAsync(cover.PathAndQuery, null, authenticated: true, headOnly: false, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxCoverBytes)
        {
            _logger.LogWarning("RomM sync: cover for rom {RomId} is over {Max} bytes, skipped", rom.Id, MaxCoverBytes);
            return null;
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > MaxCoverBytes)
                {
                    _logger.LogWarning("RomM sync: cover for rom {RomId} is over {Max} bytes, skipped", rom.Id, MaxCoverBytes);
                    return null;
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return buffer.ToArray();
        }
    }

    /// <summary>Creates the Games library on first run. Returns true when it was created now.</summary>
    private async Task<bool> EnsureLibraryAsync(PluginConfiguration config)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(config.LibraryPath));
        var exists = _libraryManager.GetVirtualFolders().Any(folder =>
            folder.Locations.Any(location => string.Equals(Path.TrimEndingDirectorySeparator(location), path, StringComparison.Ordinal)));
        if (exists)
        {
            return false;
        }

        var options = new LibraryOptions
        {
            PathInfos = new[] { new MediaPathInfo(path) },
            EnableRealtimeMonitor = false,
            EnableChapterImageExtraction = false,
            ExtractChapterImagesDuringLibraryScan = false,
            EnableTrickplayImageExtraction = false,
            ExtractTrickplayImagesDuringLibraryScan = false,
            SaveLocalMetadata = false,

            // Everything comes from the plugin's NFO files and posters; no online lookups for "movies".
            TypeOptions = new[]
            {
                new TypeOptions { Type = "Movie", MetadataFetchers = Array.Empty<string>(), ImageFetchers = Array.Empty<string>() },
            },
        };

        _logger.LogInformation("RomM sync: creating library {Name} at {Path}", config.LibraryName, path);
        await _libraryManager.AddVirtualFolder(config.LibraryName, CollectionTypeOptions.movies, options, refreshLibrary: true).ConfigureAwait(false);
        return true;
    }
}
