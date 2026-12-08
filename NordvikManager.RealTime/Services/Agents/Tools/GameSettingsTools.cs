using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using NordvikManager.WebSockets.Core;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// The game's settings as Settings > Game saves them: the name through settings_game, the rest
    /// as properties of the game. Only an allow-list: never the password.
    /// </summary>
    public sealed class UpdateGameSettingsTool : IAgentTool
    {
        private enum Kind { Text, Bool, Number, Color }

        private static readonly Dictionary<string, (Kind Kind, string Description)> Settings = new(StringComparer.Ordinal)
        {
            ["color"] = (Kind.Color, "The game's color, #rrggbb."),
            ["image"] = (Kind.Text, "The game's picture (resource key or id)."),
            ["shortDescription"] = (Kind.Text, "One line about the game, shown in the games list."),
            ["longDescription"] = (Kind.Text, "About the game."),
            ["useSquaredSystem"] = (Kind.Bool, "Measure distances in grid squares."),
            ["baseDistancePerSquare"] = (Kind.Number, "How far one grid square is, e.g. 5."),
            ["baseDistanceUnit"] = (Kind.Text, "The distance unit, e.g. ft or m."),
            ["useDefaultCharacterSheets"] = (Kind.Bool, "Give new players the default character sheet."),
            ["characterSheetTemplate"] = (Kind.Text, "The template (id, see list_templates) players' character sheets are made from."),
            ["disallowPlayerLayouts"] = (Kind.Bool, "Players may not save their own layouts."),
            ["saveLayoutOnExit"] = (Kind.Bool, "Remember each player's layout when they leave."),
        };

        /// <summary>A property of the game that is one of its settings (not a free value such as "weather").</summary>
        public static bool IsSetting(string name) => Settings.ContainsKey(name);

        public string Name => "update_game_settings";
        public bool ChangesGame => true;
        public string Description =>
            "GM only (Edit on the game). Changes the game's settings: its name, description, picture and color, distances " +
            "(grid squares, unit), character sheets and layout rules. Only what you give changes. The password and " +
            "script rights are not offered: the GM sets those in Settings > Game.";
        public JsonObject InputSchema
        {
            get
            {
                var schema = AgentArgs.Schema(("name", "string", "The game's name.", false));
                var properties = (JsonObject)schema["properties"]!;
                foreach (var (key, (kind, description)) in Settings)
                    properties[key] = new JsonObject
                    {
                        ["type"] = kind switch { Kind.Bool => "boolean", Kind.Number => "number", _ => "string" },
                        ["description"] = description,
                    };
                return schema;
            }
        }
        public bool ReadOnly => false;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var values = new List<(string Key, string Value)>();
            string? name = null;
            if (args.ValueKind == JsonValueKind.Object)
                foreach (var item in args.EnumerateObject())
                {
                    if (item.Value.ValueKind == JsonValueKind.Null)
                        continue;
                    if (item.Name == "name")
                        name = AgentArgs.RequiredString(args, "name").Trim();
                    else if (Settings.TryGetValue(item.Name, out var setting))
                        values.Add((item.Name, Value(args, item.Name, setting.Kind)));
                    else if (item.Name == "password")
                        throw new AgentToolException($"\"{item.Name}\" is not changed by AIs: the GM sets it in Settings > Game.");
                    else
                        throw new AgentToolException($"Unknown setting \"{item.Name}\". Known: name, {string.Join(", ", Settings.Keys)}.");
                }
            if (name == null && values.Count == 0)
                throw new AgentToolException("Nothing to change.");
            if (name?.Length > 100)
                throw new AgentToolException("\"name\" is at most 100 characters.");

            if (name != null)
                await context.RunCommandAsync(WebSocketCommandNames.SettingsGame, new JObject { ["name"] = name });
            foreach (var (key, value) in values)
                await AgentProperties.SetAsync(context, context.GameId, key, value);

            var changed = values.Select(v => v.Key).Prepend(name != null ? "name" : null).Where(k => k != null);
            return AgentToolResult.Ok($"Changed: {string.Join(", ", changed)}. Players see it after reopening the settings.");
        }

        // As GameSettingsPanel stores them: booleans as "true"/"false", numbers invariant.
        private static string Value(JsonElement args, string key, Kind kind)
        {
            switch (kind)
            {
                case Kind.Bool:
                    var raw = args.GetProperty(key);
                    if (raw.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                        && !(raw.ValueKind == JsonValueKind.String && bool.TryParse(raw.GetString(), out _)))
                        throw new AgentToolException($"\"{key}\" must be true or false.");
                    return AgentArgs.Bool(args, key) ? "true" : "false";
                case Kind.Number:
                    var number = AgentArgs.Number(args, key, required: true)!.Value;
                    if (number <= 0)
                        throw new AgentToolException($"\"{key}\" must be above 0.");
                    return number.ToString(CultureInfo.InvariantCulture);
                case Kind.Color:
                    var color = AgentArgs.RequiredString(args, key).Trim();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$"))
                        throw new AgentToolException($"\"{key}\" must be a color like #aa3344.");
                    return color;
                default:
                    var text = AgentArgs.String(args, key) ?? string.Empty;
                    if (text.Length > SetPropertyTool.MaxValueLength)
                        throw new AgentToolException($"\"{key}\" is too long.");
                    return text;
            }
        }
    }
}
