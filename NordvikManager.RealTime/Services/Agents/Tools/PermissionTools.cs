using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NordvikManager.Application.Commands.Player.GetGamePlayers;
using NordvikManager.Application.Commands.Security.CheckPermissions;
using NordvikManager.Application.Commands.Security.GetPermissions;
using NordvikManager.Application.DataTransferObjects.Game;
using NordvikManager.Domain.Enums;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    // Who sees what: the permissions of a card, element, map or layout, as the Permissions tab of
    // its settings shows and sets them (everyone, and each player). E.g. reveal a handout or a
    // monster to the players, or hide it again. Only who runs the game, as that tab.

    internal static class AgentPermissions
    {
        /// <summary>The levels of the Permissions tab, by name.</summary>
        public static readonly (string Name, Permission Value)[] Levels =
        {
            ("none", Permission.None),
            ("see", Permission.Read),
            ("execute", Permission.Read | Permission.Execute),
            ("control", Permission.Read | Permission.Control),
            ("edit", Permission.Read | Permission.Execute | Permission.Control | Permission.Edit),
            ("all", Permission.All),
        };

        public const string LevelHelp =
            "none (can't see it), see, execute (see and run its actions), control (see and move/use it), edit (change it, " +
            "not remove), all (remove too), or unset (back to the default).";

        public static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
        {
            ["card"] = "CardModel",
            ["element"] = "ElementModel",
            ["map"] = "MapModel",
            ["layout"] = "LayoutModel",
        };

        public static string NameOf(Permission permission) =>
            Levels.FirstOrDefault(l => l.Value == permission).Name ?? $"custom ({(int)permission})";

        public static Permission Parse(string? level, string where)
        {
            var name = (level ?? "").Trim().ToLowerInvariant();
            if (name == "unset")
                return Permission.NotSet;
            foreach (var l in Levels)
                if (l.Name == name)
                    return l.Value;
            throw new AgentToolException($"{where}: \"{AgentJson.Clip(level, 50)}\" isn't a level. One of: {LevelHelp}");
        }

        public static string EntityType(JsonElement args)
        {
            var type = AgentArgs.String(args, "type")?.Trim();
            if (type == null || !Types.TryGetValue(type, out var entityType))
                throw new AgentToolException("\"type\" is one of: card, element, map, layout.");
            return entityType;
        }

        public static async Task RequireRunsGameAsync(AgentToolContext context)
        {
            var me = context.Call.Actor;
            var runs = me.IsOwner == true || await context.Mediator.Send(new CheckPermissionsCommand
            {
                Player = me,
                EntityId = context.GameId,
                RequiredPermission = Permission.Edit,
            });
            if (!runs)
                throw new AgentToolException("Only who runs the game (the GM, co-GMs) sees and sets who sees what.");
        }
    }

    public sealed class GetPermissionsTool : IAgentTool
    {
        public string Name => "get_permissions";
        public string Description =>
            "Who may see and use a card, element (token, shape...), map or layout, as its settings' Permissions tab shows: " +
            "the level for everyone, and each player's own where set. Levels: " + AgentPermissions.LevelHelp +
            " The GM always has every right. Only who runs the game.";
        public JsonObject InputSchema => AgentArgs.Schema(
            ("id", "string", "The card's, element's, map's or layout's id.", true),
            ("type", "string", "card, element, map or layout.", true));
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "id") ?? throw new AgentToolException("Give the \"id\".");
            AgentPermissions.EntityType(args);
            await AgentPermissions.RequireRunsGameAsync(context);

            var rows = await context.Mediator.Send(new GetPermissionsCommand { EntityId = id, Player = context.Call.Actor })
                ?? new Dictionary<Guid, Permission>();
            var players = await context.Mediator.Send(new GetGamePlayersCommand { GameId = context.GameId }) ?? new List<PlayerDTO>();

            return AgentToolResult.Json(new
            {
                everyone = rows.TryGetValue(Guid.Empty, out var all) ? AgentPermissions.NameOf(all) : "unset",
                players = rows.Where(r => r.Key != Guid.Empty)
                    .Select(r => (Row: r, Player: players.FirstOrDefault(p => p.Id == r.Key)))
                    .Where(x => x.Player != null && x.Player.System != true)
                    .Select(x => new { id = x.Row.Key, name = x.Player!.Name, level = AgentPermissions.NameOf(x.Row.Value) }),
            });
        }
    }

    public sealed class SetPermissionsTool : IAgentTool
    {
        public string Name => "set_permissions";
        public string Description =>
            "Sets who may see and use a card, element (token, shape...), map or layout, as its settings' Permissions tab " +
            "does: e.g. reveal a handout to everyone { everyone: \"see\" }, hide a monster again { everyone: \"none\" }, or " +
            "let one player move a token { players: { \"Ana\": \"control\" } }. Players by id or name. Levels: " +
            AgentPermissions.LevelHelp + " Only who runs the game; the game must be running.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(
                    ("id", "string", "The card's, element's, map's or layout's id.", true),
                    ("type", "string", "card, element, map or layout.", true),
                    ("everyone", "string", "The level for everyone (players without their own).", false));
                schema["properties"]!.AsObject()["players"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "Each player's own level, by id or name: { \"Ana\": \"see\" }.",
                    ["additionalProperties"] = new JsonObject { ["type"] = "string" },
                };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var id = AgentArgs.Guid(args, "id") ?? throw new AgentToolException("Give the \"id\".");
            var entityType = AgentPermissions.EntityType(args);
            await AgentPermissions.RequireRunsGameAsync(context);

            var permissions = new JObject();
            if (AgentArgs.String(args, "everyone") is { } everyone)
                permissions[Guid.Empty.ToString()] = (int)AgentPermissions.Parse(everyone, "everyone");

            if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("players", out var given) && given.ValueKind != JsonValueKind.Null)
            {
                if (given.ValueKind != JsonValueKind.Object)
                    throw new AgentToolException("\"players\" is an object: { \"<player id or name>\": \"<level>\" }.");
                var players = (await context.Mediator.Send(new GetGamePlayersCommand { GameId = context.GameId }) ?? new List<PlayerDTO>())
                    .Where(p => p.System != true).ToList();
                foreach (var entry in given.EnumerateObject())
                {
                    var who = Guid.TryParse(entry.Name, out var pid)
                        ? players.FirstOrDefault(p => p.Id == pid)
                        : players.FirstOrDefault(p => string.Equals(p.Name, entry.Name.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (who?.Id == null)
                        throw new AgentToolException($"There is no player \"{AgentJson.Clip(entry.Name, 60)}\". The players: " +
                            $"{string.Join(", ", players.Select(p => p.Name))}.");
                    permissions[who.Id.Value.ToString()] = (int)AgentPermissions.Parse(
                        entry.Value.ValueKind == JsonValueKind.String ? entry.Value.GetString() : entry.Value.ToString(), who.Name);
                }
            }

            if (!permissions.HasValues)
                throw new AgentToolException("Say what to set: \"everyone\", \"players\", or both.");

            await context.RunCommandAsync(WebSocketCommandNames.PermissionsUpdate, new JObject
            {
                ["id"] = id.ToString(),
                ["entityType"] = entityType,
                ["permissions"] = permissions,
            });

            var rows = await context.Mediator.Send(new GetPermissionsCommand { EntityId = id, Player = context.Call.Actor })
                ?? new Dictionary<Guid, Permission>();
            return AgentToolResult.Json(new
            {
                everyone = rows.TryGetValue(Guid.Empty, out var all) ? AgentPermissions.NameOf(all) : "unset",
                players = rows.Count(r => r.Key != Guid.Empty),
            });
        }
    }
}
