using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.RomM.Library;
using MediaBrowser.Controller.Collections;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>
/// After every library scan, keeps one Jellyfin collection per game franchise (Mario, Mega Man, ...) with at
/// least two games, so the Games library's Collections tab shows game series. Only collections this task made
/// (marked with the <see cref="ProviderKey"/> provider id) are ever changed or deleted.
/// </summary>
public sealed class FranchiseCollectionsPostScanTask : ILibraryPostScanTask
{
    /// <summary>Provider id that marks a collection as the plugin's; its value is the franchise.</summary>
    public const string ProviderKey = "RommFranchise";

    private readonly ILibraryManager _libraryManager;
    private readonly ICollectionManager _collectionManager;
    private readonly ILogger<FranchiseCollectionsPostScanTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FranchiseCollectionsPostScanTask"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin's library manager.</param>
    /// <param name="collectionManager">Jellyfin's collection manager.</param>
    /// <param name="logger">The logger.</param>
    public FranchiseCollectionsPostScanTask(ILibraryManager libraryManager, ICollectionManager collectionManager, ILogger<FranchiseCollectionsPostScanTask> logger)
    {
        _libraryManager = libraryManager;
        _collectionManager = collectionManager;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task Run(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var config = Plugin.Instance?.Configuration;
        var libraryId = config is null ? null : LibraryLocator.FindLibraryId(_libraryManager.GetVirtualFolders(), config.LibraryPath);
        if (config is null || libraryId is null)
        {
            return; // No Games library yet: the first sync creates it.
        }

        var index = await LibrarySynchronizer.ReadFranchiseIndexAsync(config.LibraryPath, cancellationToken).ConfigureAwait(false);
        var games = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Movie],
            AncestorIds = [Guid.Parse(libraryId, CultureInfo.InvariantCulture)],
            Recursive = true,
            IsVirtualItem = false,
        });

        var wanted = new Dictionary<string, HashSet<Guid>>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in games)
        {
            if (int.TryParse(game.GetProviderId("romm"), NumberStyles.None, CultureInfo.InvariantCulture, out var romId)
                && index.TryGetValue(romId, out var franchises))
            {
                foreach (var franchise in franchises)
                {
                    if (!wanted.TryGetValue(franchise, out var set))
                    {
                        wanted[franchise] = set = new HashSet<Guid>();
                    }

                    set.Add(game.Id);
                }
            }
        }

        var boxSets = _libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.BoxSet], Recursive = true })
            .OfType<BoxSet>()
            .Where(b => !string.IsNullOrEmpty(b.GetProviderId(ProviderKey)))
            .ToList();
        var existing = boxSets
            .Select(b => new FranchiseBoxSet(
                b.Id,
                b.GetProviderId(ProviderKey)!,
                // GetLinkedChildren resolves the members; LinkedChildren[].ItemId is empty once a collection
                // is loaded from the database (seen 2026-12-08: every run re-added every game).
                b.GetLinkedChildren().Select(c => c.Id).ToHashSet()))
            .ToList();

        var plan = CollectionPlanner.Plan(wanted.ToDictionary(w => w.Key, w => (IReadOnlySet<Guid>)w.Value, StringComparer.OrdinalIgnoreCase), existing);
        for (var i = 0; i < plan.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ApplyAsync(plan[i], boxSets).ConfigureAwait(false);
            progress.Report(100.0 * (i + 1) / plan.Count);
        }

        var reasons = await FixUpAsync(games, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation(
            "RomM collections: {Wanted} franchises with games, {Actions} changes ({Created} created, {Deleted} deleted), {Fixed} collections fixed up (lock {Lock}, tags {Tags}, ids {Ids}, poster {Poster}), {Stray} downloaded images removed",
            wanted.Count,
            plan.Count,
            plan.Count(a => a.Kind == CollectionActionKind.Create),
            plan.Count(a => a.Kind == CollectionActionKind.Delete),
            reasons.Fixed,
            reasons.Lock,
            reasons.Tags,
            reasons.Ids,
            reasons.Poster,
            reasons.Stray);
        progress.Report(100);
    }

    /// <summary>Keeps every plugin collection locked, tagged, with only its own id and a game cover.</summary>
    /// <returns>How many collections were fixed, and why.</returns>
    private async Task<(int Fixed, int Lock, int Tags, int Ids, int Poster, int Stray)> FixUpAsync(IReadOnlyList<BaseItem> games, CancellationToken cancellationToken)
    {
        var posterOf = games
            .Select(g => (g.Id, g.SortName, Path: g.GetImageInfo(ImageType.Primary, 0)?.Path))
            .Where(g => !string.IsNullOrEmpty(g.Path))
            .ToDictionary(g => g.Id, g => (g.SortName, g.Path!));
        (int Fixed, int Lock, int Tags, int Ids, int Poster, int Stray) counts = (0, 0, 0, 0, 0, 0);
        var boxSets = _libraryManager.GetItemList(new InternalItemsQuery { IncludeItemTypes = [BaseItemKind.BoxSet], Recursive = true })
            .OfType<BoxSet>()
            .Where(b => !string.IsNullOrEmpty(b.GetProviderId(ProviderKey)));
        foreach (var box in boxSets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var posters = box.GetLinkedChildren()
                .Where(c => posterOf.ContainsKey(c.Id))
                .Select(c => posterOf[c.Id])
                .OrderBy(p => p.SortName, StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Item2)
                .ToList();
            // Downloaded art in the collection's own folder would come back as its poster on every scan.
            var strayDeleted = DeleteStrayImages(box);
            var fix = BoxSetFixup.For(box.IsLocked, box.Tags ?? Array.Empty<string>(), box.ProviderIds, box.GetProviderId(ProviderKey)!, box.GetImageInfo(ImageType.Primary, 0)?.Path, posters);
            counts.Stray += strayDeleted;
            if (!fix.Needed)
            {
                continue;
            }

            counts = (counts.Fixed + 1, counts.Lock + (fix.Lock ? 1 : 0), counts.Tags + (fix.Tags is null ? 0 : 1), counts.Ids + (fix.ProviderIds is null ? 0 : 1), counts.Poster + (fix.PosterPath is null ? 0 : 1), counts.Stray);

            box.IsLocked = true;
            if (fix.Tags is not null)
            {
                box.Tags = fix.Tags.ToArray();
            }

            if (fix.ProviderIds is not null)
            {
                box.ProviderIds = new Dictionary<string, string>(fix.ProviderIds);
            }

            if (fix.PosterPath is not null)
            {
                // Only the game cover: this also drops the movie poster and backdrops a TMDb name match added.
                box.ImageInfos = [new ItemImageInfo { Path = fix.PosterPath, Type = ImageType.Primary, DateModified = System.IO.File.GetLastWriteTimeUtc(fix.PosterPath) }];
            }

            await box.UpdateToRepositoryAsync(ItemUpdateType.MetadataEdit, cancellationToken).ConfigureAwait(false);
        }

        return counts;
    }

    /// <summary>Deletes downloaded images from one of the plugin's collection folders.</summary>
    /// <returns>How many files were deleted.</returns>
    private int DeleteStrayImages(BoxSet box)
    {
        if (string.IsNullOrEmpty(box.Path) || !System.IO.Directory.Exists(box.Path))
        {
            return 0;
        }

        var stray = StrayImages.Select(System.IO.Directory.EnumerateFiles(box.Path).Select(System.IO.Path.GetFileName).OfType<string>());
        foreach (var name in stray)
        {
            System.IO.File.Delete(System.IO.Path.Combine(box.Path, name));
        }

        if (stray.Count > 0)
        {
            _logger.LogDebug("RomM collections: removed {Count} downloaded images from {Collection}", stray.Count, box.Name);
        }

        return stray.Count;
    }

    private async Task ApplyAsync(CollectionAction action, IReadOnlyList<BoxSet> boxSets)
    {
        switch (action.Kind)
        {
            case CollectionActionKind.Create:
                await _collectionManager.CreateCollectionAsync(new CollectionCreationOptions
                {
                    Name = action.Franchise,
                    IsLocked = true,
                    ProviderIds = new Dictionary<string, string> { [ProviderKey] = action.Franchise },
                    ItemIdList = action.ItemIds.Select(id => id.ToString("N", CultureInfo.InvariantCulture)).ToArray(),
                }).ConfigureAwait(false);
                break;
            case CollectionActionKind.Add:
                await _collectionManager.AddToCollectionAsync(action.CollectionId!.Value, action.ItemIds).ConfigureAwait(false);
                break;
            case CollectionActionKind.Remove:
                await _collectionManager.RemoveFromCollectionAsync(action.CollectionId!.Value, action.ItemIds).ConfigureAwait(false);
                break;
            case CollectionActionKind.Delete:
                var box = boxSets.First(b => b.Id == action.CollectionId);
                _libraryManager.DeleteItem(box, new DeleteOptions { DeleteFileLocation = true });
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action.Kind, "Unknown collection action");
        }
    }
}
