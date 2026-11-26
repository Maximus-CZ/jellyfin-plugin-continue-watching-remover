using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ContinueWatchingRemover;

/// <summary>
/// Remembers which items each user removed from Continue Watching and has not played since.
/// Saved to a JSON file so it survives restarts; entries expire after <see cref="MaxAge"/>.
/// </summary>
public class ForgottenItemsStore
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    private readonly string _path;
    private readonly ILogger<ForgottenItemsStore> _logger;
    private readonly ConcurrentDictionary<string, DateTime> _entries;
    private readonly object _saveLock = new();

    public ForgottenItemsStore(IApplicationPaths applicationPaths, ILogger<ForgottenItemsStore> logger)
    {
        _path = Path.Combine(applicationPaths.DataPath, "ContinueWatchingRemover", "forgotten.json");
        _logger = logger;
        _entries = new ConcurrentDictionary<string, DateTime>(Load());
    }

    public void Add(Guid userId, IEnumerable<Guid> itemIds)
    {
        var now = DateTime.UtcNow;
        foreach (var itemId in itemIds)
        {
            _entries[Key(userId, itemId)] = now;
        }

        Save();
    }

    public bool Contains(Guid userId, Guid itemId)
    {
        return _entries.TryGetValue(Key(userId, itemId), out var added) && DateTime.UtcNow - added < MaxAge;
    }

    public void Remove(Guid userId, IEnumerable<Guid> itemIds)
    {
        var removed = false;
        foreach (var itemId in itemIds)
        {
            removed |= _entries.TryRemove(Key(userId, itemId), out _);
        }

        if (removed)
        {
            Save();
        }
    }

    private static string Key(Guid userId, Guid itemId) => userId.ToString("N") + ":" + itemId.ToString("N");

    private Dictionary<string, DateTime> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(_path));
                if (data is not null)
                {
                    return data.Where(e => DateTime.UtcNow - e.Value < MaxAge).ToDictionary(e => e.Key, e => e.Value);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[ContinueWatchingRemover] Could not read {Path}, starting empty", _path);
        }

        return new Dictionary<string, DateTime>();
    }

    private void Save()
    {
        lock (_saveLock)
        {
            try
            {
                foreach (var expired in _entries.Where(e => DateTime.UtcNow - e.Value >= MaxAge).ToList())
                {
                    _entries.TryRemove(expired.Key, out _);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(_entries.ToDictionary(e => e.Key, e => e.Value)));
                File.Move(tmp, _path, true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[ContinueWatchingRemover] Could not write {Path}", _path);
            }
        }
    }
}
