using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Services.Agents
{
    /// <summary>Where an AI's tool call came from.</summary>
    public enum AgentOrigin
    {
        /// <summary>The user's own AI client, over the GM server's MCP endpoint.</summary>
        Mcp,
        /// <summary>The in-game assistant, on the GM's API key.</summary>
        Assistant,
    }

    /// <summary>
    /// One AI tool call: in which game, as which player (the user's own, or an agent player
    /// they may drive) and on whose behalf. Tools do exactly what <see cref="Actor"/> may do.
    /// </summary>
    public sealed class AgentCall
    {
        public Guid GameId { get; init; }
        public PlayerDTO Actor { get; init; } = null!;
        public AgentOrigin Origin { get; init; }
        /// <summary>The person behind it, for the event log (a username).</summary>
        public string? InitiatedBy { get; init; }
    }

    /// <summary>What a tool gives back to the model: text (often JSON), or an error it can read.</summary>
    public sealed class AgentToolResult
    {
        public bool IsError { get; init; }
        public string Text { get; init; } = string.Empty;

        public static AgentToolResult Ok(string text) => new() { Text = text };
        public static AgentToolResult Json(object value) => new() { Text = AgentJson.Serialize(value) };
        public static AgentToolResult Error(string text) => new() { IsError = true, Text = text };
    }

    /// <summary>A tool can't run with these arguments, or in this state; the message is for the model.</summary>
    public sealed class AgentToolException : Exception
    {
        public AgentToolException(string message) : base(message) { }
    }
}
