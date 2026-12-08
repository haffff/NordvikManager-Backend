using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NordvikManager.Services.Agents
{
    /// <summary>
    /// Something an AI may do in a game: the same tools back the MCP endpoint and the in-game
    /// assistant. Write tools go through the lobby's own command path (permissions, hooks,
    /// broadcast), so an AI can never do more than its player.
    /// </summary>
    public interface IAgentTool
    {
        /// <summary>snake_case, unique.</summary>
        string Name { get; }
        /// <summary>For the model: what it does and when to use it.</summary>
        string Description { get; }
        /// <summary>JSON Schema of the arguments (an object schema).</summary>
        JsonObject InputSchema { get; }
        /// <summary>Only reads: no change to the game.</summary>
        bool ReadOnly { get; }
        /// <summary>Deletes or wipes something: MCP clients ask the user before running it.</summary>
        bool Destructive => false;
        /// <summary>Builds or changes the game itself (not just playing in it): needs the game's "allow AI game changes" switch.</summary>
        bool ChangesGame => false;
        /// <summary>
        /// For who runs the game only (the owner, or Edit on the game): left out of everyone else's
        /// tool list, and refused before it runs (<see cref="IAgentToolCatalog.ToolsForAsync"/>).
        /// Only for tools whose commands need Edit on the game itself.
        /// </summary>
        bool RunsGameOnly => false;

        Task<AgentToolResult> RunAsync(AgentToolContext context, JsonElement args);
    }
}
