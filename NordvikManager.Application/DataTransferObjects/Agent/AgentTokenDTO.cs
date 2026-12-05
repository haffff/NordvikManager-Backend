using NordvikManager.Application.DataTransferObjects.Game;

namespace NordvikManager.Application.DataTransferObjects.Agent
{
    /// <summary>An agent token as its owner sees it in the list: never the token itself.</summary>
    public class AgentTokenDTO
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public Guid GameId { get; set; }
        public Guid ActAsPlayerId { get; set; }
        /// <summary>The player's name now; null when that player is gone (the token no longer works).</summary>
        public string? ActAsPlayerName { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? LastUsedAt { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    /// <summary>A token just made: <see cref="Token"/> is shown this once and never again.</summary>
    public class CreatedAgentTokenDTO
    {
        public string Token { get; set; } = string.Empty;
        public AgentTokenDTO Info { get; set; } = new();
    }

    /// <summary>Who an MCP request acts for, from its token.</summary>
    public class AgentTokenIdentity
    {
        public Guid TokenId { get; set; }
        public string TokenName { get; set; } = string.Empty;
        public Guid GameId { get; set; }
        public string CentralUserId { get; set; } = string.Empty;
        /// <summary>The player the AI acts as.</summary>
        public PlayerDTO Player { get; set; } = null!;
        /// <summary>The token owner's own player's name, for the event log.</summary>
        public string? OwnerName { get; set; }
    }
}
