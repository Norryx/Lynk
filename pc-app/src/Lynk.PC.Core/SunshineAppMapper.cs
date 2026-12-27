using System.Text.Json;
using System.Text.Json.Nodes;

namespace Lynk.PC.Core;

/// <summary>
/// Maps a catalog entry to a Sunshine <c>apps.json</c> application entry (fields per Sunshine's
/// process.cpp: name, cmd, working-dir, detached, image-path). Pure: it writes nothing, because Lynk
/// does not edit a Sunshine configuration until a pinned Sunshine and the Phase 4 streaming path exist.
/// </summary>
public static class SunshineAppMapper
{
    /// <summary>Stable id for the Sunshine entry of a catalog game, so Lynk can find and update only its own entries.</summary>
    public static string UuidFor(string gameId)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("lynk-sunshine-app:" + gameId));
        return new Guid(hash.AsSpan(0, 16)).ToString("D").ToUpperInvariant();
    }

    /// <summary>
    /// Only name, uuid, cmd, working-dir and detached are ever emitted. In particular never
    /// <c>elevated</c> or <c>prep-cmd</c>: Sunshine runs as SYSTEM, so those would run with higher rights
    /// than the user who added the game.
    /// </summary>
    public static JsonObject Map(GameEntry game)
    {
        var app = new JsonObject { ["name"] = game.Title, ["uuid"] = UuidFor(game.Id) };
        switch (game.Kind)
        {
            // A Rockstar starter exits once the launcher takes over, which must not end the stream.
            case GameKind.Executable when game.Source == "rockstar":
                app["detached"] = new JsonArray("\"" + game.Target + "\"");
                app["working-dir"] = Path.GetDirectoryName(game.Target) ?? "";
                break;
            case GameKind.Executable:
                app["cmd"] = "\"" + game.Target + "\"";
                app["working-dir"] = Path.GetDirectoryName(game.Target) ?? "";
                break;
            case GameKind.Uri:
                // Launcher links run as detached commands: the launcher process hands off and exits.
                app["detached"] = new JsonArray(game.Target);
                break;
            case GameKind.Desktop:
                // No command at all: the host then shows the screen until the device ends the session.
                break;
        }
        return app;
    }

    public static string ToAppsJson(IEnumerable<GameEntry> games) =>
        new JsonObject
        {
            ["env"] = new JsonObject(),
            ["apps"] = new JsonArray(games.Select(g => (JsonNode)Map(g)).ToArray()),
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
}

/// <summary>What has to change in Sunshine's app list so it matches the Lynk catalog.</summary>
public sealed record AppSyncStep(AppSyncAction Action, int Index, JsonObject? App);

public enum AppSyncAction { Delete, Replace, Add }

/// <summary>
/// Pure planning of Sunshine app-list changes. Lynk only touches entries it owns, recognised by their
/// <c>uuid</c>; apps the user added in Sunshine are never changed or removed.
/// </summary>
public static class SunshineAppSync
{
    /// <summary>
    /// The next single change to apply, or null when Sunshine already matches. One step at a time
    /// because Sunshine re-sorts its list on every save, so indices are only valid until the next write.
    /// </summary>
    public static AppSyncStep? NextStep(IReadOnlyList<GameEntry> games, JsonArray existing, IReadOnlySet<string> managedUuids)
    {
        var desired = games.ToDictionary(g => SunshineAppMapper.UuidFor(g.Id), g => SunshineAppMapper.Map(g), StringComparer.OrdinalIgnoreCase);
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < existing.Count; i++)
        {
            if (existing[i] is not JsonObject app) continue;
            var uuid = (string?)app["uuid"];
            if (uuid is null) continue;
            var ours = managedUuids.Contains(uuid) || desired.ContainsKey(uuid);
            if (!ours) continue;

            if (!desired.TryGetValue(uuid, out var want))
            {
                return new AppSyncStep(AppSyncAction.Delete, i, null);
            }

            present.Add(uuid);
            if (!Matches(app, want))
            {
                return new AppSyncStep(AppSyncAction.Replace, i, want);
            }
        }

        foreach (var (uuid, app) in desired)
        {
            if (!present.Contains(uuid)) return new AppSyncStep(AppSyncAction.Add, -1, app);
        }
        return null;
    }

    /// <summary>True when every field Lynk sets has the wanted value; fields Sunshine adds on its own are ignored.</summary>
    private static bool Matches(JsonObject actual, JsonObject wanted)
    {
        foreach (var (key, value) in wanted)
        {
            var have = actual[key];
            if (value is null) continue;
            if (have is null || !JsonNode.DeepEquals(have, value)) return false;
        }
        // Fields that would raise privileges must not survive on an entry Lynk owns.
        return actual["elevated"] is null && actual["prep-cmd"] is null;
    }

    public static IReadOnlySet<string> DesiredUuids(IEnumerable<GameEntry> games)
        => games.Select(g => SunshineAppMapper.UuidFor(g.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
