using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NordvikManager.Services.Agents.Layouts
{
    /// <summary>
    /// Turns a simple layout spec into the JSON the client's dock (react-dockable, loaded by the
    /// frontend's LayoutCloneHelper.LoadLayoutState) saves: binary split panels with a
    /// <c>_contents</c> list naming the panel in each tab. The spec, any node being one of:
    /// <code>
    /// { "split": "columns" | "rows", "items": [ node, ... ], "size": 30 }
    /// { "panels": [ "map" ], "size": 65 }     several panels: tabs
    /// "chat"                                   one panel
    /// </code>
    /// size is a percentage of the parent; items without one share what's left.
    /// </summary>
    public static class LayoutBuilder
    {
        public const int MaxPanels = 30;
        public const int MaxDepth = 6;

        /// <summary>
        /// The panels a layout may hold, as the frontend's src/helpers/PanelsList.js names them:
        /// keep the two in step. Not the ones that need props of their own (CardPanel and the
        /// settings of one card or layout).
        /// </summary>
        public static readonly IReadOnlyList<string> Panels = new[]
        {
            "Battlemap", "ChatPanel", "DiceRollerPanel", "TurnOrderPanel", "PlayersPanel", "CardsPanel", "ToolsPanel",
            "TemplatesPanel", "CustomViewsPanel", "ActionsPanel", "MaterialsPanel", "PlaylistsPanel", "SoundboardPanel",
            "MapSelector", "LayoutsManagerPanel", "PropertiesPanel", "LookupPanel", "EventLogPanel", "DebugConsolePanel",
            "AddonsManagePanel", "AdminPlayersPanel", "GameSettingsPanel", "PlayerSettingsPanel", "MapSettingsPanel",
        };

        private static readonly Dictionary<string, string> Aliases = BuildAliases();

        private static Dictionary<string, string> BuildAliases()
        {
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var panel in Panels)
                aliases[Normalize(panel)] = panel;
            void Alias(string panel, params string[] names)
            {
                foreach (var name in names)
                    aliases[Normalize(name)] = panel;
            }
            Alias("Battlemap", "map", "battle map", "board", "scene");
            Alias("ChatPanel", "messages");
            Alias("DiceRollerPanel", "dice", "roller", "dice roller", "rolls");
            Alias("TurnOrderPanel", "turn order", "initiative", "turns", "tracker", "combat tracker");
            Alias("PlayersPanel", "party");
            Alias("CardsPanel", "cards", "characters", "sheets", "character sheets");
            Alias("ToolsPanel", "tools", "toolbar");
            Alias("TemplatesPanel", "templates");
            Alias("CustomViewsPanel", "views", "custom views");
            Alias("MaterialsPanel", "materials", "resources", "files", "images");
            Alias("PlaylistsPanel", "playlists", "music");
            Alias("SoundboardPanel", "soundboard", "sounds");
            Alias("MapSelector", "maps", "map list", "map selector");
            Alias("LayoutsManagerPanel", "layouts");
            Alias("PropertiesPanel", "properties");
            Alias("EventLogPanel", "log", "event log", "events");
            Alias("DebugConsolePanel", "console", "debug console");
            Alias("AddonsManagePanel", "addons");
            Alias("AdminPlayersPanel", "admin", "admin players");
            Alias("GameSettingsPanel", "game settings");
            Alias("PlayerSettingsPanel", "player settings");
            Alias("MapSettingsPanel", "map settings");
            return aliases;
        }

        // "Turn order", "turn_order", "TurnOrderPanel" and "turnorder panel" are one panel.
        private static string Normalize(string name)
        {
            var key = Regex.Replace(name.ToLowerInvariant(), "[^a-z]", "");
            return key.Length > 5 && key.EndsWith("panel", StringComparison.Ordinal) ? key[..^5] : key;
        }

        public static readonly IReadOnlyDictionary<string, string> Presets = new Dictionary<string, string>
        {
            // The map big on the left; on the right the order, dice, and chat with the sheets as tabs.
            ["combat"] = """
                { "split": "columns", "items": [
                    { "panels": ["tools"], "size": 4 },
                    { "panels": ["map"], "size": 62 },
                    { "split": "rows", "items": [
                        { "panels": ["turn order"], "size": 35 },
                        { "panels": ["dice"], "size": 20 },
                        { "panels": ["chat", "cards"] } ] } ] }
                """,
            // The map with chat and the party at hand.
            ["exploration"] = """
                { "split": "columns", "items": [
                    { "panels": ["tools"], "size": 4 },
                    { "panels": ["map"], "size": 70 },
                    { "split": "rows", "items": [
                        { "panels": ["chat", "dice"], "size": 60 },
                        { "panels": ["cards", "players"] } ] } ] }
                """,
            // Talking: chat first, sheets and the map beside it.
            ["roleplay"] = """
                { "split": "columns", "items": [
                    { "panels": ["chat"], "size": 40 },
                    { "split": "rows", "items": [
                        { "panels": ["cards", "players"], "size": 55 },
                        { "panels": ["map", "dice", "soundboard"] } ] } ] }
                """,
        };

        public static string PanelName(string given)
        {
            if (Aliases.TryGetValue(Normalize(given), out var panel))
                return panel;
            throw new LayoutSpecException($"Unknown panel \"{given}\". Panels: {string.Join(", ", Panels)} (or plain names like map, chat, dice, turn order, cards, players).");
        }

        /// <summary>The layout's JSON (a layout's value). The battle map id fills every Battlemap panel.</summary>
        public static string Build(JToken spec, Guid? battleMapId, Guid? mapId = null) =>
            new Builder(battleMapId, mapId).Root(spec).ToString(Formatting.None);

        private sealed class Builder
        {
            private readonly Guid? battleMapId;
            private readonly Guid? mapId;
            private readonly JArray contents = new();
            private int nextId = 1;

            public Builder(Guid? battleMapId, Guid? mapId)
            {
                this.battleMapId = battleMapId;
                this.mapId = mapId;
            }

            public JObject Root(JToken spec)
            {
                var root = Node(spec, 0);
                if (contents.Count == 0)
                    throw new LayoutSpecException("The layout has no panels.");
                root["_contents"] = contents;
                return root;
            }

            private JObject Node(JToken node, int depth)
            {
                if (depth > MaxDepth)
                    throw new LayoutSpecException($"The layout nests too deep (at most {MaxDepth} levels).");
                switch (node)
                {
                    case JValue { Type: JTokenType.String } name:
                        return Leaf(new[] { name.ToString() });
                    case JArray tabs:
                        return Leaf(Names(tabs));
                    case JObject obj when obj["panels"] != null:
                        if (obj["split"] != null || obj["items"] != null)
                            throw new LayoutSpecException("A node has either \"panels\" or \"split\" with \"items\", not both.");
                        return obj["panels"] switch
                        {
                            JArray list => Leaf(Names(list)),
                            JValue { Type: JTokenType.String } one => Leaf(new[] { one.ToString() }),
                            _ => throw new LayoutSpecException("\"panels\" is a list of panel names."),
                        };
                    case JObject obj when obj["items"] is JArray items:
                        var mode = obj["split"]?.ToString().Trim().ToLowerInvariant() switch
                        {
                            "columns" or "column" or "horizontal" or "leftright" or null => 0,
                            "rows" or "row" or "vertical" or "topbottom" => 1,
                            var other => throw new LayoutSpecException($"\"split\" is \"columns\" or \"rows\", not \"{other}\"."),
                        };
                        return Split(items, mode, depth);
                    default:
                        throw new LayoutSpecException("Each node is a panel name, a list of panel names (tabs), {\"panels\": [...]} or {\"split\": \"columns\"|\"rows\", \"items\": [...]}.");
                }
            }

            private static IEnumerable<string> Names(JArray list) => list.Select(item =>
                item.Type == JTokenType.String ? item.ToString() : throw new LayoutSpecException("Panel names are text."));

            private JObject Split(JArray items, int mode, int depth)
            {
                if (items.Count == 0)
                    throw new LayoutSpecException("A split needs at least one item.");
                var shares = Shares(items);
                // The panel's id comes first, then its children's, as the dock numbers them.
                return Chain(items.ToList(), shares, 0, mode, depth);
            }

            /// <summary>items[from..] as nested binary splits: the first, then the rest.</summary>
            private JObject Chain(List<JToken> items, double[] shares, int from, int mode, int depth)
            {
                if (from == items.Count - 1)
                    return Node(items[from], depth + 1);
                var panel = Panel();
                var rest = shares.Skip(from).Sum();
                panel["splitMode"] = mode;
                panel["splitSize"] = Math.Round(shares[from] / rest, 4);
                var first = Node(items[from], depth + 1);
                var second = Chain(items, shares, from + 1, mode, depth);
                panel["splitPanels"] = new JArray(first, second);
                return panel;
            }

            /// <summary>Each item's share of its parent: the sizes given, the rest split evenly.</summary>
            private static double[] Shares(JArray items)
            {
                var sizes = items.Select(item => item is JObject obj && obj["size"] is { } size && size.Type != JTokenType.Null
                    ? (size.Type is JTokenType.Integer or JTokenType.Float && size.Value<double>() > 0 && size.Value<double>() < 100
                        ? size.Value<double>()
                        : throw new LayoutSpecException("\"size\" is a percentage above 0 and below 100."))
                    : (double?)null).ToArray();
                var given = sizes.Where(s => s != null).Sum(s => s!.Value);
                var unsized = sizes.Count(s => s == null);
                // All sized but short of 100: they keep their proportions.
                if (given > 100.001)
                    throw new LayoutSpecException("The sizes in one split add up to more than 100.");
                if (unsized > 0 && given >= 100)
                    throw new LayoutSpecException("The sizes leave no room for the items without one.");
                var each = unsized > 0 ? (100 - given) / unsized : 0;
                return sizes.Select(s => s ?? each).ToArray();
            }

            private JObject Leaf(IEnumerable<string> names)
            {
                var panel = Panel();
                var list = new JArray();
                foreach (var given in names)
                {
                    var type = PanelName(given);
                    var id = NextId();
                    list.Add(id);
                    contents.Add(Content(id, type));
                    if (type == "ToolsPanel")
                        panel["isHeaderHidden"] = true;
                }
                if (list.Count == 0)
                    throw new LayoutSpecException("\"panels\" can't be empty.");
                if (contents.Count > MaxPanels)
                    throw new LayoutSpecException($"At most {MaxPanels} panels in a layout.");
                panel["contentList"] = list;
                return panel;
            }

            private JObject Content(int id, string type)
            {
                if (type != "Battlemap")
                    return new JObject { ["contentId"] = id, ["type"] = type, ["props"] = new JObject() };
                if (battleMapId == null)
                    throw new LayoutSpecException("The game has no battle map view for the map panel: add one first (create_battle_map).");
                var content = new JObject
                {
                    ["contentId"] = id,
                    ["type"] = type,
                    ["syncId"] = battleMapId.Value.ToString(),
                    ["props"] = new JObject { ["syncId"] = battleMapId.Value.ToString(), ["withID"] = battleMapId.Value.ToString() },
                };
                if (mapId != null)
                    content["mapId"] = mapId.Value.ToString();
                return content;
            }

            // Every field the dock reads, with its defaults (as AddGameCommandHandler's default layout).
            private JObject Panel() => new()
            {
                ["id"] = NextId(),
                ["floating"] = false,
                ["rect"] = new JObject { ["x"] = 0, ["y"] = 0, ["w"] = 0, ["h"] = 0 },
                ["contentList"] = new JArray(),
                ["currentTabIndex"] = 0,
                ["splitPanels"] = new JArray(),
                ["splitMode"] = 0,
                ["splitSize"] = 0.5,
                ["preferredWidth"] = 300,
                ["preferredHeight"] = 250,
                ["ephemeral"] = false,
                ["isHeaderHidden"] = false,
                ["isLocked"] = false,
            };

            private int NextId() => nextId++;
        }
    }

    public sealed class LayoutSpecException : Exception
    {
        public LayoutSpecException(string message) : base(message) { }
    }
}
