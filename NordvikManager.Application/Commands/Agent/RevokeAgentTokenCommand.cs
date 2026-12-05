using NordvikManager.Domain.Entities.Auth;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace NordvikManager.Application.Commands.Agent
{
    /// <summary>Stops one of the caller's agent tokens from working. False: no such token of theirs.</summary>
    public class RevokeAgentTokenCommand : CommandBase<bool>
    {
        [JsonIgnore] public User? User { get; set; }
        [Required] public Guid Id { get; set; }
    }
}
