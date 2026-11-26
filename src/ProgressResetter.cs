using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.EntityFrameworkCore;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Sets a user's playback position on an item (and all of its versions) to zero.
/// Played, play count, favorite and last played date are kept.
/// </summary>
public class ProgressResetter
{
    private readonly IUserDataManager _userDataManager;
    private readonly IDbContextFactory<JellyfinDbContext> _dbContextFactory;

    public ProgressResetter(IUserDataManager userDataManager, IDbContextFactory<JellyfinDbContext> dbContextFactory)
    {
        _userDataManager = userDataManager;
        _dbContextFactory = dbContextFactory;
    }

    /// <summary>
    /// Gets the item plus all of its versions. Jellyfin keeps a resume position per version
    /// and shows the most recent one, so every version has to be reset.
    /// </summary>
    public static List<BaseItem> GetTargets(BaseItem item)
    {
        var targets = new List<BaseItem> { item };
        if (item is Video video)
        {
            targets.AddRange(video.GetAllVersions().Where(v => !v.Id.Equals(item.Id)));
        }

        return targets;
    }

    /// <summary>
    /// Resets the position. Returns how many versions were reset through the user data manager and how
    /// many leftover rows (under keys from older metadata) were reset directly in the database.
    /// </summary>
    public (int Versions, int LeftoverRows) Reset(User user, IReadOnlyList<BaseItem> targets)
    {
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
        var targetIds = targets.Select(t => t.Id).ToList();
        using var db = _dbContextFactory.CreateDbContext();
        var rows = db.UserData
            .Where(d => d.UserId.Equals(user.Id) && targetIds.Contains(d.ItemId) && d.PlaybackPositionTicks != 0)
            .ToList();
        foreach (var row in rows)
        {
            row.PlaybackPositionTicks = 0;
        }

        if (rows.Count > 0)
        {
            db.SaveChanges();

            // Refresh the user data cached on the item objects, as UserDataManager does after a save.
            foreach (var target in targets)
            {
                target.UserData = db.UserData.Where(d => d.ItemId.Equals(target.Id)).AsNoTracking().ToArray();
            }
        }

        return (reset, rows.Count);
    }
}
