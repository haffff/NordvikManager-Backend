using NordvikManager.Application.DataTransferObjects.Agent;
using NordvikManager.Domain.Entities.Auth;
using System.Text.Json.Serialization;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>The caller's working agent tokens in the game (not revoked, not expired).</summary>
    public class GetAgentTokensCommand : CommandBase<List<AgentTokenDTO>>
    {
        [JsonIgnore] public User? User { get; set; }
        public Guid GameId { get; set; }
    }
}
