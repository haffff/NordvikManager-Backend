using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace NordvikManager.Services.Agents.Tools
{
    /// <summary>The game's battle-map layers. Making, moving, renaming and removing them is the GM's (the layer menu).</summary>
    public sealed class ListLayersTool : IAgentTool
    {
        public string Name => "list_layers";
        public string Description =>
            "The game's battle-map layers, bottom to top: the built-in map (background), grid and token layers, and the " +
            "GM's own layers. Each has a name and a number; an element's layer is that number (list_elements), and " +
            "update_element takes either. Visibility: visible; gmOnly (only who may edit the game sees it, faded); hidden " +
            "(nobody sees it until it's shown). That only changes what's drawn: players' browsers still get the elements, " +
            "so for a secret use the element's isPublic. Only the GM makes, renames, moves or removes layers, in the map's layer menu.";
        public JsonObject InputSchema => AgentArgs.Schema();
        public bool ReadOnly => true;

        public async Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args)
        {
            var layers = await AgentLayers.ReadAsync(context);
            return AgentToolResult.Json(layers.Select(l => new
            {
                name = l.Name,
                layer = l.Number,
                custom = l.Custom,
                visibility = l.Visibility,
            }));
        }
    }
}
