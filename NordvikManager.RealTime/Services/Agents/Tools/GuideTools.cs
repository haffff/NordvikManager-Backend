using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using NordvikManager.Services.Agents.Layouts;
using NordvikManager.Services.Agents.TokenFiles;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>
    /// How-tos the model reads when it needs them, instead of carrying them in every tool's
    /// description (each description is sent with every request; a guide only when asked for).
    /// </summary>
    public sealed class GetGuideTool : IAgentTool
    {
        public const string Styling =
            "# Restyling the game (who runs the game)\n" +
            "1. Write a stylesheet: write_material { key: \"theme_<name>.css\", content: \"...\" }.\n" +
            "2. Add its id to the game's list: update_game_settings { customStylesheets: [...ids already there, \"<new id>\"] }. " +
            "The list applies in order, for every player; open games update at once (a replaced stylesheet too).\n\n" +
            "The quickest change is the colour variables; no !important needed:\n" +
            ":root {\n  --nordvik-background-color; /* page and panels */\n  --nordvik-surface; /* panel content, chat input */\n" +
            "  --nordvik-surface-raised; /* chat messages, cards */\n  --nordvik-surface-sunken; /* event log, console */\n" +
            "  --nordvik-border; --nordvik-divider;\n  --nordvik-text-color; --nordvik-text-strong; --nordvik-text-muted;\n" +
            "  --nordvik-accent; /* the one highlight colour: selection, current tab and turn, focus */\n" +
            "  --nordvik-toolbar; --nordvik-status-bar;\n  --nordvik-dock-void; --nordvik-dock-panel; --nordvik-dock-tab; --nordvik-dock-border;\n" +
            "  --nordvik-chat-own; --nordvik-list-item;\n}\n" +
            "Buttons, inputs, menus and dialogs use the UI library's variables, set on both:\n" +
            ":root, .dark { --chakra-colors-bg-panel; --chakra-colors-fg; --chakra-colors-border; }\n\n" +
            "Stable selectors: .nm_basePanel (every panel; [data-panel=\"ChatPanel\"] for one kind), .nm_toolbar, .nm_statusBar, " +
            ".nm_chatMessage, .nm_chatMessage_own, .nm_chatInput, .nm_list, .nm_dlistitem, .nm_label, .nm_container, .nm_dialog.\n\n" +
            "Limits: url() may point only at data: URIs or this game's materials (anything else is dropped), @import is ignored, " +
            "the battle map is a canvas (CSS can't reach it), and cards keep their own look unless their template opts in. " +
            "A theme that breaks the screen: open the game with ?nostyles. All variables: https://nordvikmanager.xyz/user-guide/custom-styling";

        public static readonly string Layouts =
            "# Layout specs (create_layout)\n" +
            "A layout is a tree. A split: {\"split\": \"columns\"|\"rows\", \"items\": [...]}. A leaf: {\"panels\": [\"map\"], \"size\": 65}: " +
            "size is the percent of its parent (the rest share what's left); several panels in one leaf become tabs. " +
            "At most " + LayoutBuilder.MaxPanels + " panels.\n\n" +
            "Panels, by plain name: map, chat, dice, turn order, players, cards, tools, templates, views, actions, materials, " +
            "playlists, soundboard, maps, layouts, properties, lookup, log, console, addons, game settings, player settings, map settings " +
            "(or by their own names: " + string.Join(", ", LayoutBuilder.Panels) + ").\n\n" +
            "Presets instead of a spec: " + string.Join(", ", LayoutBuilder.Presets.Keys) + ".\n\n" +
            "Example, the map big with the order and chat on the right:\n" +
            "{\"split\":\"columns\",\"items\":[{\"panels\":[\"map\"],\"size\":70},{\"split\":\"rows\",\"items\":" +
            "[{\"panels\":[\"turn order\"]},{\"panels\":[\"chat\",\"dice\"]}]}]}\n\n" +
            "Then: apply_layout shows it to everyone now; set_default_layout makes it what new players (or one player) get. " +
            "Players may save their own layouts unless the game forbids it.";

        public const string Drawing =
            "# Drawing on a map (draw_shape)\n" +
            "Positions and sizes are map pixels; one grid square is the map's gridSize (get_game_overview, list_elements). " +
            "x grows to the right, y downwards.\n" +
            "- rect: left, top (its top-left corner), width, height.\n" +
            "- circle: left, top is its CENTRE; radius.\n" +
            "- polygon: points, the corners in map pixels (3-100), e.g. a cone or a wall outline.\n" +
            "- text: left, top, text, fontSize (default 40); white with a thin black outline unless color says otherwise.\n" +
            "Areas are see-through with a dashed outline (style \"area\", opacity of the fill 0-1, default 0.25) or filled in " +
            "(style \"solid\", black outline). color: #rrggbb or rgb(r,g,b). angle turns it (degrees).\n" +
            "layer: \"token\" (default, above the map), \"map\" (the background), \"grid\", or the GM's own layers (list_layers). " +
            "gmOnly: hidden from players (who runs the game), e.g. traps; Permissions → Everyone shows it later.\n" +
            "Afterwards: update_element moves, turns, scales, rewords or hides it; delete_element removes it. " +
            "Grouping shapes is done in the map, by hand.";

        private static readonly Dictionary<string, (string About, Func<string> Text)> Topics = new(StringComparer.OrdinalIgnoreCase)
        {
            ["tokens"] = ("token files: their JSON (picture, bars, labels, status icons, quick-edit fields) and the schema save_token_file checks",
                () => TokenFileFormat.Guide + "\n## The JSON Schema\n" + TokenFileFormat.SchemaText),
            ["styling"] = ("restyling the game: stylesheets, the colour variables, what CSS may load", () => Styling),
            ["layouts"] = ("create_layout's spec: splits, sizes, the panel names, presets", () => Layouts),
            ["drawing"] = ("draw_shape: coordinates, each shape, styles, layers", () => Drawing),
        };

        public string Name => "get_guide";
        public bool ReadOnly => true;
        public string Description =>
            "A how-to, read before the work it explains: " + string.Join("; ", Topics.Select(t => $"\"{t.Key}\" ({t.Value.About})")) + ".";
        public JsonObject InputSchema => AgentArgs.Schema(("topic", "string", string.Join(", ", Topics.Keys) + ".", true));

        public Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var topic = AgentArgs.RequiredString(args, "topic").Trim();
            return Topics.TryGetValue(topic, out var guide)
                ? Task.FromResult(AgentToolResult.Ok(guide.Text()))
                : throw new AgentToolException("\"topic\" is one of: " + string.Join(", ", Topics.Keys) + ".");
        }
    }
}
