using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.RomM.Accounts;

/// <summary>
/// Linked RomM accounts per Jellyfin user, in a JSON file of their own (mode 0600) rather than the plugin
/// settings, which Jellyfin's admin configuration API returns in full.
/// </summary>
public class RommAccountStore
{
    private static readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    private readonly string _path;
    private readonly ILogger<RommAccountStore> _logger;
    private readonly object _gate = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RommAccountStore"/> class.
    /// </summary>
    /// <param name="path">The JSON file.</param>
    /// <param name="logger">The logger.</param>
    public RommAccountStore(string path, ILogger<RommAccountStore> logger)
    {
        _path = path;
        _logger = logger;
    }

    /// <summary>The account linked to a Jellyfin user.</summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>The account, or null.</returns>
    public RommAccount? Get(Guid userId)
    {
        lock (_gate)
        {
            return Read().TryGetValue(Key(userId), out var account) ? account : null;
        }
    }

    /// <summary>Links (or re-links) a Jellyfin user's RomM account.</summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <param name="account">The account.</param>
    public void Set(Guid userId, RommAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        lock (_gate)
        {
            var all = Read();
            all[Key(userId)] = account;
            Write(all);
        }
    }

    /// <summary>Forgets a Jellyfin user's RomM account.</summary>
    /// <param name="userId">The Jellyfin user id.</param>
    /// <returns>The account that was linked, or null.</returns>
    public RommAccount? Remove(Guid userId)
    {
        lock (_gate)
        {
            var all = Read();
            if (!all.Remove(Key(userId), out var removed))
            {
                return null;
            }

            Write(all);
            return removed;
        }
    }

    /// <summary>All links.</summary>
    /// <returns>Jellyfin user id to account.</returns>
    public IReadOnlyDictionary<Guid, RommAccount> List()
    {
        lock (_gate)
        {
            return Read().ToDictionary(kv => Guid.Parse(kv.Key), kv => kv.Value);
        }
    }

    private static string Key(Guid userId) => userId.ToString("N");

    private Dictionary<string, RommAccount> Read()
    {
        if (!File.Exists(_path))
        {
            return new Dictionary<string, RommAccount>(StringComparer.Ordinal);
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, RommAccount>>(File.ReadAllText(_path), _json)
                ?? new Dictionary<string, RommAccount>(StringComparer.Ordinal);
        }
        catch (JsonException ex)
        {
            // Fail soft: an unreadable file means "nobody linked", not an error on every game request.
            _logger.LogError(ex, "RomM accounts file {Path} is not valid JSON; treating it as empty", _path);
            return new Dictionary<string, RommAccount>(StringComparer.Ordinal);
        }
    }

    private void Write(Dictionary<string, RommAccount> all)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Temp file then rename: a crash never leaves a half-written file of tokens. The temp file is
        // created owner-only (never readable by others, not even for a moment), and a leftover from a crash
        // is deleted first because an existing file would keep its old mode.
        var temp = _path + ".tmp";
        File.Delete(temp);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var writer = new StreamWriter(temp, options))
        {
            writer.Write(JsonSerializer.Serialize(all, _json));
        }

        File.Move(temp, _path, overwrite: true);
    }
}
