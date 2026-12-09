using Jellyfin.Plugin.RomM.Library;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.RomM.Controllers;

/// <summary>
/// Tells the web client which Jellyfin library holds the games, so it relabels only that library's menus.
/// </summary>
[ApiController]
[Route("RomM")]
public class RommLibraryController : ControllerBase
{
    private readonly ILibraryManager _libraryManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="RommLibraryController"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin's library manager.</param>
    public RommLibraryController(ILibraryManager libraryManager)
    {
        _libraryManager = libraryManager;
    }

    /// <summary>The Games library's id.</summary>
    /// <returns>{ "id": "..." }, or 404 before the first sync created the library.</returns>
    [HttpGet("Library")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult Library()
    {
        var path = Plugin.Instance?.Configuration.LibraryPath;
        var id = path is null ? null : LibraryLocator.FindLibraryId(_libraryManager.GetVirtualFolders(), path);
        return id is null ? NotFound() : Ok(new { id });
    }
}
