using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mime;
using System.Threading;
using Jellyfin.Database.Implementations;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
    private readonly IUserDataManager _userDataManager;
    private readonly IDbContextFactory<JellyfinDbContext> _dbContextFactory;
    private readonly ILogger<ContinueWatchingRemoverController> _logger;

    public ContinueWatchingRemoverController(
        IUserManager userManager,
        ILibraryManager libraryManager,
        IUserDataManager userDataManager,
        IDbContextFactory<JellyfinDbContext> dbContextFactory,
        ILogger<ContinueWatchingRemoverController> logger)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _userDataManager = userDataManager;
        _dbContextFactory = dbContextFactory;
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

        // Jellyfin keeps a resume position per version and shows the most recent one,
        // so every version has to be reset.
        var targets = new List<BaseItem> { item };
        if (item is Video video)
        {
            targets.AddRange(video.GetAllVersions().Where(v => !v.Id.Equals(item.Id)));
        }

        var userData = _userDataManager.GetUserDataBatch(targets, user);
        var reset = 0;
        foreach (var target in targets)
        {
            if (!userData.TryGetValue(target.Id, out var data) || data.PlaybackPositionTicks == 0)
            {
                continue;
            }

            data.PlaybackPositionTicks = 0;
            _userDataManager.SaveUserData(user, target, data, UserDataSaveReason.UpdateUserData, CancellationToken.None);
            reset++;
        }

        // The resume query matches user data rows under any key, but the calls above only update the row
        // under the item's current key. Rows left under keys from older metadata (e.g. an old provider id)
        // can still hold a position and keep the item on Continue Watching, so zero those too.
        var staleReset = 0;
        var targetIds = targets.Select(t => t.Id).ToList();
        using (var db = _dbContextFactory.CreateDbContext())
        {
            var rows = db.UserData
                .Where(d => d.UserId.Equals(user.Id) && targetIds.Contains(d.ItemId) && d.PlaybackPositionTicks != 0)
                .ToList();
            foreach (var row in rows)
            {
                row.PlaybackPositionTicks = 0;
            }

            staleReset = rows.Count;
            if (staleReset > 0)
            {
                db.SaveChanges();

                // Refresh the user data cached on the item objects, as UserDataManager does after a save.
                foreach (var target in targets)
                {
                    target.UserData = db.UserData.Where(d => d.ItemId.Equals(target.Id)).AsNoTracking().ToArray();
                }
            }
        }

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
