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
    public static JsonObject Map(GameEntry game)
    {
        var app = new JsonObject { ["name"] = game.Title };
        switch (game.Kind)
        {
            case GameKind.Executable:
                app["cmd"] = "\"" + game.Target + "\"";
                app["working-dir"] = Path.GetDirectoryName(game.Target) ?? "";
                break;
            case GameKind.Uri:
                // Launcher links run as detached commands: the launcher process hands off and exits.
                app["detached"] = new JsonArray(game.Target);
                break;
        }
        app["image-path"] = "";
        return app;
    }

    public static string ToAppsJson(IEnumerable<GameEntry> games) =>
        new JsonObject
        {
            ["env"] = new JsonObject(),
            ["apps"] = new JsonArray(games.Select(g => (JsonNode)Map(g)).ToArray()),
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
}
