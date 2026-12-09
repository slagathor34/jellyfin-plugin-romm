using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Jellyfin.Plugin.RomM.Collections;

/// <summary>
/// Image files in a plugin collection's own folder. A game collection's poster is a game cover in the Games
/// library, so any image here is art Jellyfin downloaded (a TMDb name match: folder.jpg, backdrop.jpg, ...),
/// which its local-image scan would put back as the poster on every scan.
/// </summary>
public static class StrayImages
{
    private static readonly HashSet<string> _imageExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp" };

    /// <summary>The file names to delete.</summary>
    /// <param name="fileNames">File names (not paths) in the collection's folder.</param>
    /// <returns>The image files.</returns>
    public static IReadOnlyList<string> Select(IEnumerable<string> fileNames)
    {
        ArgumentNullException.ThrowIfNull(fileNames);
        return fileNames
            .Where(name => !string.IsNullOrEmpty(Path.GetFileNameWithoutExtension(name)) && _imageExtensions.Contains(Path.GetExtension(name)))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
    }
}
