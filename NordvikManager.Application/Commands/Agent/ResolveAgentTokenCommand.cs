using NordvikManager.Application.DataTransferObjects.Agent;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>
    /// Who an MCP request with this token acts for, or null when it may not: unknown, revoked or
    /// expired token, a banned user, or a player the user may no longer drive (gone, or an agent
    /// player taken from them, or they left the game).
    /// </summary>
    public class ResolveAgentTokenCommand : CommandBase<AgentTokenIdentity?>
    {
        public string Token { get; set; } = string.Empty;
    }
}
