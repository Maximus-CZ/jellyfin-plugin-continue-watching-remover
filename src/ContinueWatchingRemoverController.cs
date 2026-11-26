using System;
using System.Linq;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Serves the client script and resets resume positions.
/// </summary>
[ApiController]
[Route("ContinueWatchingRemover")]
public class ContinueWatchingRemoverController : ControllerBase
{
    // Jellyfin.Api.Constants.InternalClaimTypes.UserId (Jellyfin.Api is not a NuGet package).
    private const string UserIdClaim = "Jellyfin-UserId";

    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly ProgressResetter _resetter;
    private readonly ForgottenItemsStore _store;
    private readonly ILogger<ContinueWatchingRemoverController> _logger;

    public ContinueWatchingRemoverController(
        IUserManager userManager,
        ILibraryManager libraryManager,
        ProgressResetter resetter,
        ForgottenItemsStore store,
        ILogger<ContinueWatchingRemoverController> logger)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _resetter = resetter;
        _store = store;
        _logger = logger;
    }

    /// <summary>
    /// Gets the script that adds the X buttons to the home screen.
    /// </summary>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult GetClientScript()
    {
        var stream = typeof(Plugin).Assembly.GetManifestResourceStream("ContinueWatchingRemover.client.js");
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return File(stream, "application/javascript; charset=utf-8");
    }

    /// <summary>
    /// Sets the playback position of an item (and all of its versions) to zero for the calling user,
    /// which takes it off Continue Watching. Played, play count, favorite and last played date are kept.
    /// Until the user plays the item again, positions written back by stale clients are reset as well.
    /// </summary>
    [HttpPost("Items/{itemId}/Forget")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public ActionResult ForgetProgress([FromRoute] Guid itemId)
    {
        if (!Guid.TryParse(User.FindFirst(UserIdClaim)?.Value, out var userId) || userId == Guid.Empty)
        {
            return BadRequest("This endpoint needs a user session, not an API key.");
        }

        var user = _userManager.GetUserById(userId);
        if (user is null)
        {
            return NotFound("User not found.");
        }

        var item = _libraryManager.GetItemById<BaseItem>(itemId, user);
        if (item is null)
        {
            return NotFound("Item not found.");
        }

        var targets = ProgressResetter.GetTargets(item);
        _store.Add(user.Id, targets.Select(t => t.Id));
        var (reset, staleReset) = _resetter.Reset(user, targets);

        _logger.LogInformation(
            "[ContinueWatchingRemover] {User} removed \"{Item}\" ({ItemId}) from Continue Watching, reset {Count} version(s), {Stale} leftover row(s)",
            user.Username,
            item.Name,
            item.Id,
            reset,
            staleReset);

        return Ok(new { ItemId = item.Id, VersionsReset = reset, LeftoverRowsReset = staleReset });
    }
}
