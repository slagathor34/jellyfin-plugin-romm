using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.RomM.Library;

/// <summary>
/// Finds the Jellyfin library the plugin generates.
/// </summary>
public static class LibraryLocator
{
    /// <summary>The id of the library whose folder is <paramref name="libraryPath"/>.</summary>
    /// <param name="folders">Jellyfin's libraries.</param>
    /// <param name="libraryPath">The plugin's library folder.</param>
    /// <returns>The library id, or null when no library uses that folder.</returns>
    public static string? FindLibraryId(IEnumerable<VirtualFolderInfo> folders, string libraryPath)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var wanted = Normalize(libraryPath);
        return folders.FirstOrDefault(f => (f.Locations ?? Array.Empty<string>()).Any(l => string.Equals(Normalize(l), wanted, StringComparison.Ordinal)))?.ItemId;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
