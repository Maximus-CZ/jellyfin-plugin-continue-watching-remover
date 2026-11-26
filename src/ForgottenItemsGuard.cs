using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Keeps removed items off Continue Watching. Clients can report a stale playback stop for an item long after
/// it was played (an old browser tab, a session that kept the item as "now playing"), which writes the old
/// position back. A position saved for a removed item that the user has not started again is reset to zero.
/// Starting playback of the item ends this, so resuming works normally after that.
/// </summary>
public class ForgottenItemsGuard : IHostedService
{
    private readonly IUserDataManager _userDataManager;
    private readonly ISessionManager _sessionManager;
    private readonly IUserManager _userManager;
    private readonly ForgottenItemsStore _store;
    private readonly ProgressResetter _resetter;
    private readonly ILogger<ForgottenItemsGuard> _logger;

    public ForgottenItemsGuard(
        IUserDataManager userDataManager,
        ISessionManager sessionManager,
        IUserManager userManager,
        ForgottenItemsStore store,
        ProgressResetter resetter,
        ILogger<ForgottenItemsGuard> logger)
    {
        _userDataManager = userDataManager;
        _sessionManager = sessionManager;
        _userManager = userManager;
        _store = store;
        _resetter = resetter;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStart += OnPlaybackStart;
        _userDataManager.UserDataSaved += OnUserDataSaved;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _sessionManager.PlaybackStart -= OnPlaybackStart;
        _userDataManager.UserDataSaved -= OnUserDataSaved;
        return Task.CompletedTask;
    }

    private void OnPlaybackStart(object? sender, PlaybackProgressEventArgs e)
    {
        if (e.Item is null || e.Users is null)
        {
            return;
        }

        var itemIds = ProgressResetter.GetTargets(e.Item).Select(i => i.Id).ToList();
        foreach (var user in e.Users)
        {
            _store.Remove(user.Id, itemIds);
        }
    }

    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e)
    {
        if (e.Item is null || e.UserData is null || e.UserData.PlaybackPositionTicks <= 0
            || !_store.Contains(e.UserId, e.Item.Id))
        {
            return;
        }

        if (e.SaveReason == UserDataSaveReason.PlaybackStart)
        {
            // A real start; PlaybackStart will clear the mark as well.
            _store.Remove(e.UserId, new[] { e.Item.Id });
            return;
        }

        var item = e.Item;
        var userId = e.UserId;
        var reason = e.SaveReason;
        var ticks = e.UserData.PlaybackPositionTicks;

        // Run outside the event so the save that raised it has finished.
        Task.Run(() =>
        {
            try
            {
                var user = _userManager.GetUserById(userId);
                if (user is null || !_store.Contains(userId, item.Id))
                {
                    return;
                }

                var (versions, leftovers) = _resetter.Reset(user, ProgressResetter.GetTargets(item));
                _logger.LogInformation(
                    "[ContinueWatchingRemover] Undid a {Reason} write of position {Position} for {User} on \"{Item}\" ({ItemId}), which was removed from Continue Watching; reset {Count} version(s), {Stale} leftover row(s)",
                    reason,
                    TimeSpan.FromTicks(ticks),
                    user.Username,
                    item.Name,
                    item.Id,
                    versions,
                    leftovers);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[ContinueWatchingRemover] Could not undo a position write for item {ItemId}", item.Id);
            }
        });
    }
}
